using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace LimpaApp.Services;

public sealed record ManifestFile(string Name, long Size, string Sha256, string Url);

public sealed record UpdateInfo(
    Version Version,
    string Tag,
    string AssetName,
    IReadOnlyList<ManifestFile> Files,
    long TotalSize,
    IReadOnlyList<string> Notes);

public static class UpdateService
{
    // Link direto da release mais nova, sem a API do GitHub: a API tem limite
    // de requisições por IP e, quando ele estoura, a atualização some em
    // silêncio (foi o que aconteceu no PC do Diego em 2026-12-31).
    private const string ManifestUrl =
        "https://github.com/diegovansavis/LimpaApp/releases/latest/download/manifest.json";
    private const string DownloadPrefix =
        "https://github.com/diegovansavis/LimpaApp/releases/download/";
    private const string UninstallKey =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{D0A0E2E3-64BE-4627-8BA3-4C876B476EE0}_is1";

    public static Version CurrentVersion { get; } =
        Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));

    public static string CurrentVersionText =>
        $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    private static Version Normalize(Version v)
        => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    private static bool TryParseVersion(string text, out Version version)
    {
        version = new Version(0, 0, 0, 0);
        string t = (text ?? "").Trim().TrimStart('v', 'V');
        int dash = t.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) t = t[..dash];
        if (!Version.TryParse(t, out var v)) return false;
        version = Normalize(v);
        return true;
    }

    public static bool IsNewer(Version candidate, Version current)
        => Normalize(candidate).CompareTo(Normalize(current)) > 0;

    public static string VersionText(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

    // Marca de tentativa de aplicar que falhou (gravada pelo atualizador).
    // Serve para avisar na tela, nunca para segurar a atualização por horas.
    private static string FailedMarkerPath => Path.Combine(Logger.RootDir, "update-failed.txt");

    public static bool LastApplyFailed(string versionText)
    {
        try
        {
            return string.Equals(
                File.ReadAllText(FailedMarkerPath).Trim(),
                versionText,
                StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static string? _lastCheckError;

    private static void LogCheckErrorOnce(string message)
    {
        // Log só de erros e sem repetir a mesma falha a cada verificação.
        if (string.Equals(_lastCheckError, message, StringComparison.Ordinal)) return;
        _lastCheckError = message;
        Logger.Log("atualizacao: falha ao verificar: " + message);
    }

    private static HttpClient NewHttp(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp-Updater");
        http.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        http.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
        return http;
    }

    private static bool IsSafeRelativeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name)) return false;
        foreach (string part in name.Split('/', '\\'))
        {
            if (part.Length == 0 || part == "." || part == "..") return false;
        }
        return true;
    }

    public static async Task<UpdateInfo?> CheckAsync(
        Version? currentOverride = null, CancellationToken ct = default)
    {
        Exception? lastError = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var http = NewHttp(TimeSpan.FromSeconds(12));
                string json = await http.GetStringAsync(ManifestUrl, ct);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string versionText = root.TryGetProperty("version", out var ve)
                    && ve.ValueKind == JsonValueKind.String
                    ? ve.GetString() ?? ""
                    : "";
                if (!TryParseVersion(versionText, out var ver))
                    throw new InvalidDataException("manifesto sem versão válida");
                if (!IsNewer(ver, currentOverride ?? CurrentVersion))
                {
                    _lastCheckError = null;
                    return null;
                }

                string exeName = root.TryGetProperty("exe", out var ex)
                    && ex.ValueKind == JsonValueKind.String
                    ? ex.GetString() ?? "LimpaApp.exe"
                    : "LimpaApp.exe";
                if (!root.TryGetProperty("files", out var filesEl)
                    || filesEl.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("manifesto sem lista de arquivos");

                var list = new List<ManifestFile>();
                long totalSize = 0;
                foreach (var f in filesEl.EnumerateArray())
                {
                    string name = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    long size = f.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var s) ? s : 0;
                    string sha = f.TryGetProperty("sha256", out var sh) ? sh.GetString() ?? "" : "";
                    string url = f.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                    if (!IsSafeRelativeName(name) || size <= 0 || sha.Length != 64
                        || !url.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("manifesto com arquivo inválido: " + name);
                    list.Add(new ManifestFile(name, size, sha, url));
                    totalSize += size;
                }
                if (list.Count == 0)
                    throw new InvalidDataException("manifesto sem arquivos");

                var notes = new List<string>();
                if (root.TryGetProperty("notes", out var notesEl))
                {
                    if (notesEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in notesEl.EnumerateArray())
                        {
                            string note = item.ValueKind == JsonValueKind.String
                                ? (item.GetString() ?? "").Trim()
                                : "";
                            if (note.Length > 0) notes.Add(note);
                        }
                    }
                    else if (notesEl.ValueKind == JsonValueKind.String)
                    {
                        string note = (notesEl.GetString() ?? "").Trim();
                        if (note.Length > 0) notes.Add(note);
                    }
                }

                if (notes.Count == 0)
                {
                    // Notas numeradas da própria etiqueta da release, pelo
                    // link direto. Se falhar, a atualização não trava:
                    // a tela mostra as notas gerais.
                    try
                    {
                        string notesUrl =
                            "https://raw.githubusercontent.com/diegovansavis/LimpaApp/v"
                            + VersionText(ver) + "/Installer/release-notes.md";
                        string notesText = await http.GetStringAsync(notesUrl, ct);
                        foreach (string line in notesText.Split('\n'))
                        {
                            string note = line.Trim();
                            if (note.Length > 0) notes.Add(note);
                        }
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { }
                }

                _lastCheckError = null;
                return new UpdateInfo(ver, "v" + VersionText(ver), exeName, list, totalSize, notes);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                if (attempt < 2)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct); }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                }
            }
        }

        if (lastError != null) LogCheckErrorOnce(lastError.Message);
        return null;
    }

    private static async Task<bool> LocalFileMatchesAsync(
        string path, ManifestFile mf, CancellationToken ct)
    {
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length != mf.Size) return false;
            await using var fs = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
            string actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            return string.Equals(actual, mf.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static async Task<string> DownloadAsync(
        UpdateInfo info,
        IProgress<(long Done, long Total)>? progress = null,
        CancellationToken ct = default)
    {
        string appDir = Path.GetDirectoryName(ResolveInstalledExe()) ?? AppContext.BaseDirectory;
        string stagingDir = Path.Combine(Path.GetTempPath(), "LimpaAppUpdate", "staging");
        Directory.CreateDirectory(stagingDir);

        // Baixa só o que mudou: arquivo já igual no programa instalado ou já
        // baixado e conferido na área de preparo não baixa de novo.
        var toDownload = new List<ManifestFile>();
        long bytesToDownload = 0;
        foreach (var f in info.Files)
        {
            string installed = Path.Combine(appDir, f.Name);
            string staged = Path.Combine(stagingDir, f.Name);
            if (await LocalFileMatchesAsync(installed, f, ct))
            {
                if (await LocalFileMatchesAsync(staged, f, ct)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                File.Copy(installed, staged, overwrite: true);
                continue;
            }
            if (await LocalFileMatchesAsync(staged, f, ct)) continue;
            toDownload.Add(f);
            bytesToDownload += f.Size;
        }
        progress?.Report((0, bytesToDownload));

        using var http = NewHttp(TimeSpan.FromMinutes(30));
        long doneAll = 0;
        byte[] buf = new byte[65536];
        foreach (var f in toDownload)
        {
            string dest = Path.Combine(stagingDir, f.Name);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Exception? lastError = null;
            bool ok = false;
            for (int attempt = 0; attempt < 3 && !ok; attempt++)
            {
                long doneBeforeFile = doneAll;
                try
                {
                    using var resp = await http.GetAsync(
                        f.Url, HttpCompletionOption.ResponseHeadersRead, ct);
                    resp.EnsureSuccessStatusCode();
                    await using (var src = await resp.Content.ReadAsStreamAsync(ct))
                    await using (var dst = new FileStream(
                        dest, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        int read;
                        while ((read = await src.ReadAsync(buf, ct)) > 0)
                        {
                            await dst.WriteAsync(buf.AsMemory(0, read), ct);
                            doneAll += read;
                            progress?.Report((doneAll, bytesToDownload));
                        }
                    }
                    var fi = new FileInfo(dest);
                    string actual;
                    await using (var fs = new FileStream(
                        dest, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                        actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
                    if (fi.Length != f.Size
                        || !string.Equals(actual, f.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(
                            $"tamanho ou SHA-256 de {f.Name} não confere");
                    ok = true;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    doneAll = doneBeforeFile;
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                    if (attempt < 2) await Task.Delay(TimeSpan.FromSeconds(attempt + 1), ct);
                }
            }
            if (!ok) throw lastError ?? new InvalidOperationException("download falhou: " + f.Name);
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
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "LimpaApp", "LimpaApp.exe");
    }

    public static string LaunchUpdater(string stagingDir, string versionText)
    {
        string relaunch = ResolveInstalledExe();
        string appDir = Path.GetDirectoryName(relaunch) ?? AppContext.BaseDirectory;
        string workDir = Path.GetDirectoryName(stagingDir) ?? Path.GetTempPath();
        Directory.CreateDirectory(workDir);
        Directory.CreateDirectory(Logger.LogDir);
        string batch = Path.Combine(workDir, "apply-update.cmd");
        // Robocopy espera o executável liberar e o código de saída é
        // conferido: se a cópia falhar, registra o erro, mantém o preparo
        // para tentar de novo sem baixar tudo e reabre a versão atual.
        // Se der certo, limpa os logs antigos (log só de erros, limpo ao
        // atualizar) e reabre já atualizado. A quarentena não é tocada.
        string content =
            "@echo off\r\n" +
            "setlocal\r\n" +
            "ping -n 3 127.0.0.1 >nul\r\n" +
            "robocopy \"%LIMPAAPP_STAGE%\" \"%LIMPAAPP_APP%\" /E /R:15 /W:1 /NFL /NDL /NJH /NJS >nul\r\n" +
            "set RC=%ERRORLEVEL%\r\n" +
            "if %RC% GEQ 8 goto fail\r\n" +
            "rmdir /S /Q \"%LIMPAAPP_STAGE%\" >nul 2>&1\r\n" +
            "rmdir /S /Q \"%LIMPAAPP_LOGDIR%\" >nul 2>&1\r\n" +
            "if exist \"%LIMPAAPP_MARKER%\" del /f /q \"%LIMPAAPP_MARKER%\" >nul 2>&1\r\n" +
            "start \"\" \"%LIMPAAPP_RELAUNCH%\"\r\n" +
            "del /f /q \"%~f0\" >nul 2>&1\r\n" +
            "exit /b 0\r\n" +
            ":fail\r\n" +
            "if not exist \"%LIMPAAPP_LOGDIR%\" mkdir \"%LIMPAAPP_LOGDIR%\" >nul 2>&1\r\n" +
            "echo %DATE% %TIME% atualizacao %LIMPAAPP_VERSION% falhou ao copiar arquivos ^(robocopy %RC%^) >> \"%LIMPAAPP_LOGDIR%\\update-error.log\"\r\n" +
            "echo %LIMPAAPP_VERSION%>\"%LIMPAAPP_MARKER%\"\r\n" +
            "start \"\" \"%LIMPAAPP_RELAUNCH%\"\r\n" +
            "del /f /q \"%~f0\" >nul 2>&1\r\n" +
            "exit /b 1\r\n";
        File.WriteAllText(batch, content, Encoding.ASCII);
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            Arguments = $"/c \"\"{batch}\"\"",
            WorkingDirectory = workDir,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.Environment["LIMPAAPP_STAGE"] = stagingDir;
        psi.Environment["LIMPAAPP_APP"] = appDir;
        psi.Environment["LIMPAAPP_RELAUNCH"] = relaunch;
        psi.Environment["LIMPAAPP_VERSION"] = versionText;
        psi.Environment["LIMPAAPP_LOGDIR"] = Logger.LogDir;
        psi.Environment["LIMPAAPP_MARKER"] = FailedMarkerPath;
        _ = Process.Start(psi)
            ?? throw new InvalidOperationException("não foi possível iniciar o atualizador");
        return batch;
    }
}
