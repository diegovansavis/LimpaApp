using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace LimpaApp.Services;

public sealed record UpdateInfo(Version Version, string Tag, string AssetName, string DownloadUrl, long Size, string? Sha256);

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

            string wantName = $"LimpaApp-Setup-{ver.Major}.{ver.Minor}.{ver.Build}.exe";
            JsonElement? best = null;
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!name.StartsWith("LimpaApp-Setup-", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, wantName, StringComparison.OrdinalIgnoreCase)) { best = a; break; }
                best ??= a;
            }
            if (best == null) return null;
            var asset = best.Value;
            string url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() ?? "" : "";
            string name2 = asset.TryGetProperty("name", out var n2) ? n2.GetString() ?? "" : "";
            if (url.Length == 0 || name2.Length == 0) return null;
            long size = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s) ? s : 0;
            string? digest = asset.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() : null;
            string? sha = digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest["sha256:".Length..] : null;
            return new UpdateInfo(ver, tag, name2, url, size, sha);
        }
        catch (Exception ex)
        {
            Logger.Log("atualizacao: falha ao verificar: " + ex.Message);
            return null;
        }
    }

    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<(long Done, long Total)>? progress = null, CancellationToken ct = default)
    {
        string dir = Path.Combine(Path.GetTempPath(), "LimpaAppUpdate");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir)) { try { File.Delete(old); } catch { } }
        string dest = Path.Combine(dir, info.AssetName);

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp-Updater");
        using (var resp = await http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? info.Size;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
            byte[] buf = new byte[65536];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, read), ct);
                done += read;
                progress?.Report((done, total > 0 ? total : done));
            }
            if (info.Size > 0 && done != info.Size)
                throw new IOException($"tamanho recebido {done} diferente do esperado {info.Size}");
        }

        if (!string.IsNullOrWhiteSpace(info.Sha256))
        {
            string actual;
            await using (var fs = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!string.Equals(actual, info.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(dest); } catch { }
                throw new InvalidDataException("SHA256 da atualizacao nao confere");
            }
        }
        return dest;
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

    public static string LaunchUpdater(string setupPath)
    {
        string dir = Path.GetDirectoryName(setupPath) ?? Path.GetTempPath();
        string batch = Path.Combine(dir, "apply-update.cmd");
        string relaunch = ResolveInstalledExe();
        string content =
            "@echo off\r\n" +
            "ping -n 3 127.0.0.1 >nul\r\n" +
            "start \"\" /wait \"%LIMPAAPP_SETUP%\" /SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS\r\n" +
            "start \"\" \"%LIMPAAPP_RELAUNCH%\"\r\n" +
            "del /f /q \"%LIMPAAPP_SETUP%\" >nul 2>&1\r\n" +
            "del /f /q \"%~f0\" >nul 2>&1\r\n";
        File.WriteAllText(batch, content, Encoding.ASCII);
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/c \"\"{batch}\"\"",
            WorkingDirectory = dir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["LIMPAAPP_SETUP"] = setupPath;
        psi.Environment["LIMPAAPP_RELAUNCH"] = relaunch;
        var p = Process.Start(psi) ?? throw new InvalidOperationException("nao foi possivel iniciar o atualizador");
        return batch;
    }
}
