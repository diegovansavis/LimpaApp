using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace LimpaApp.Services;

public sealed record ManifestFile(string Name, long Size, string Sha256, string Url);

public sealed record UpdateInfo(Version Version, string Tag, string AssetName, IReadOnlyList<ManifestFile> Files, long TotalSize);

public static class UpdateService
{
    private const string Repo = "diegovansavis/LimpaApp";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{D0A0E2E3-64BE-4627-8BA3-4C876B476EE0}_is1";

    public static Version CurrentVersion { get; } = Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    public static string CurrentVersionText => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    private static Version Normalize(Version v)
        => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static bool TryParseTag(string tag, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        string t = (tag ?? "").Trim().TrimStart('v', 'V');
        int dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) t = t[..dash];
        if (!Version.TryParse(t, out var v)) return false;
        version = Normalize(v);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current)
        => Normalize(candidate).CompareTo(Normalize(current)) > 0;

    private static readonly string MarkerPath = Path.Combine(Logger.RootDir, "update-tried.txt");
    private static readonly TimeSpan RetryWindow = TimeSpan.FromHours(24);

    public static bool WasTriedRecently(string key)
    {
        try
        {
            string[] parts = File.ReadAllText(MarkerPath).Trim().Split('|');
            return parts.Length == 2 && parts[0] == key
                && DateTime.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var when)
                && DateTime.UtcNow - when.ToUniversalTime() < RetryWindow;
        }
        catch { return false; }
    }

    public static void MarkTried(string key)
    {
        try
        {
            Directory.CreateDirectory(Logger.RootDir);
            File.WriteAllText(MarkerPath, key + "|" + DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
        }
        catch { }
    }

    public static async Task<UpdateInfo?> CheckAsync(Version? currentOverride = null, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp-Updater");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json = await http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean()) return null;
            if (root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) return null;
            string tag = root.TryGetProperty("tag_name", out var tg) ? tg.GetString() ?? "" : "";
            if (!TryParseTag(tag, out var ver)) return null;
            if (!IsNewer(ver, currentOverride ?? CurrentVersion)) return null;
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

            string? manifestUrl = null;
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (string.Equals(name, "manifest.json", StringComparison.OrdinalIgnoreCase))
                {
                    manifestUrl = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(manifestUrl)) return null;

            string mJson = await http.GetStringAsync(manifestUrl, ct);
            using var mDoc = JsonDocument.Parse(mJson);
            var mRoot = mDoc.RootElement;
            string exeName = mRoot.TryGetProperty("exe", out var ex) && ex.ValueKind == JsonValueKind.String
                ? ex.GetString() ?? "LimpaApp.exe"
                : "LimpaApp.exe";
            if (!mRoot.TryGetProperty("files", out var filesEl) || filesEl.ValueKind != JsonValueKind.Array)
                return null;

            var list = new List<ManifestFile>();
            long totalSize = 0;
            foreach (var f in filesEl.EnumerateArray())
            {
                string name = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                long size = f.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s) ? s : 0;
                string sha = f.TryGetProperty("sha256", out var sh) ? sh.GetString() ?? "" : "";
                string url = f.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                if (name.Length == 0 || size <= 0 || sha.Length != 64 || url.Length == 0) continue;
                list.Add(new ManifestFile(name, size, sha, url));
                totalSize += size;
            }
            if (list.Count == 0) return null;
            return new UpdateInfo(ver, tag, exeName, list, totalSize);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Logger.Log("atualizacao: falha ao verificar: " + ex.Message);
            return null;
        }
    }

    private static async Task<bool> LocalFileMatchesAsync(string path, ManifestFile mf, CancellationToken ct)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length != mf.Size) return false;
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            string actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            return string.Equals(actual, mf.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<(long Done, long Total)>? progress = null, CancellationToken ct = default)
    {
        string appDir = Path.GetDirectoryName(ResolveInstalledExe()) ?? AppContext.BaseDirectory;
        var toDownload = new List<ManifestFile>();
        long bytesToDownload = 0;
        foreach (var f in info.Files)
        {
            string local = Path.Combine(appDir, f.Name);
            if (await LocalFileMatchesAsync(local, f, ct)) continue;
            toDownload.Add(f);
            bytesToDownload += f.Size;
        }

        string stagingDir = Path.Combine(Path.GetTempPath(), "LimpaAppUpdate", "staging");
        if (Directory.Exists(stagingDir)) { try { Directory.Delete(stagingDir, true); } catch { } }
        Directory.CreateDirectory(stagingDir);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp-Updater");

        long doneAll = 0;
        byte[] buf = new byte[65536];
        foreach (var f in toDownload)
        {
            string dest = Path.Combine(stagingDir, f.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using (var resp = await http.GetAsync(f.Url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
                int read;
                while ((read = await src.ReadAsync(buf, ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, read), ct);
                    doneAll += read;
                    progress?.Report((doneAll, bytesToDownload > 0 ? bytesToDownload : doneAll));
                }
            }
            var fi = new FileInfo(dest);
            string actual;
            await using (var fs = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (fi.Length != f.Size || !string.Equals(actual, f.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { Directory.Delete(stagingDir, true); } catch { }
                throw new InvalidDataException($"SHA256 de {f.Name} nao confere");
            }
        }
        return stagingDir;
    }

    public static string ResolveInstalledExe()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey);
            string loc = (key?.GetValue("InstallLocation") as string ?? "").Trim().Trim('"');
            if (loc.Length > 0)
            {
                string exe = Path.Combine(loc, "LimpaApp.exe");
                if (File.Exists(exe)) return exe;
            }
        }
        catch { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LimpaApp", "LimpaApp.exe");
    }

    public static string LaunchUpdater(string stagingDir)
    {
        string relaunch = ResolveInstalledExe();
        string appDir = Path.GetDirectoryName(relaunch) ?? AppContext.BaseDirectory;
        string workDir = Path.GetDirectoryName(stagingDir) ?? Path.GetTempPath();
        string batch = Path.Combine(workDir, "apply-update.cmd");
        string content =
            "@echo off\r\n" +
            "ping -n 3 127.0.0.1 >nul\r\n" +
            "xcopy /Y /I /E \"%LIMPAAPP_STAGE%\\*\" \"%LIMPAAPP_APP%\\\" >nul\r\n" +
            "rmdir /S /Q \"%LIMPAAPP_STAGE%\" >nul 2>&1\r\n" +
            "start \"\" \"%LIMPAAPP_RELAUNCH%\"\r\n" +
            "del /f /q \"%~f0\" >nul 2>&1\r\n";
        File.WriteAllText(batch, content, Encoding.ASCII);
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/c \"\"{batch}\"\"",
            WorkingDirectory = dirOrDefault(workDir),
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["LIMPAAPP_STAGE"] = stagingDir;
        psi.Environment["LIMPAAPP_APP"] = appDir;
        psi.Environment["LIMPAAPP_RELAUNCH"] = relaunch;
        _ = Process.Start(psi) ?? throw new InvalidOperationException("nao foi possivel iniciar o atualizador");
        return batch;

        static string dirOrDefault(string d) => string.IsNullOrEmpty(d) ? Path.GetTempPath() : d;
    }
}
