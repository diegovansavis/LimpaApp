using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LimpaApp.Models;

namespace LimpaApp.Services;

public class DeviceScanInfo
{
    public int TotalDevices { get; set; }
    public List<ProblemDevice> Problems { get; set; } = new();
    public string Error { get; set; } = "";
}

public class DriverScanResult
{
    public List<DriverUpdateItem> Items { get; set; } = new();
    public int Devices { get; set; }
    public int Hwids { get; set; }
    public string Error { get; set; } = "";
}

public class DriverInstallResult
{
    public int Installed { get; set; }
    public int Failed { get; set; }
    public List<string> Failures { get; set; } = new();
    public List<string> InstalledPacks { get; set; } = new();
}

public class DriverCleanupResult
{
    public int PacksRemoved { get; set; }
    public long PacksBytes { get; set; }
    public int PacksKept { get; set; }
    public long PacksKeptBytes { get; set; }
    public string PacksError { get; set; } = "";
    public string Folder { get; set; } = "";
    public int FolderFiles { get; set; }
    public long FolderBytes { get; set; }
    public bool FolderRemoved { get; set; }
    public string FolderError { get; set; } = "";
    public int TempLeftovers { get; set; }
    public long ProgramDataBytes { get; set; }
    public long DownloadCacheBytes { get; set; }
}

public class OnlineDriverInfo
{
    public string Title { get; set; } = "";
    public string DriverClass { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Provider { get; set; } = "";
    public long SizeBytes { get; set; }
}

public class OnlineDriverScanResult
{
    public List<OnlineDriverInfo> Items { get; set; } = new();
    public string Error { get; set; } = "";
}

public class OnlineDriverInstallResult
{
    public int Found { get; set; }
    public int Installed { get; set; }
    public int Failed { get; set; }
    public bool RebootRequired { get; set; }
    public List<string> Titles { get; set; } = new();
    public List<string> Failures { get; set; } = new();
    public string Error { get; set; } = "";
}

public class DriverDownloadProgress
{
    public string Status { get; set; } = "";
    public long DownloadedBytes { get; set; }
    public long SpeedBytesPerSec { get; set; }
}

public class DriverDownloadResult
{
    public bool Ok { get; set; }
    public bool Canceled { get; set; }
    public bool NothingToDo { get; set; }
    public string Error { get; set; } = "";
    public string Folder { get; set; } = "";
    public int PacksAdded { get; set; }
    public int PacksRemoved { get; set; }
    public long PacksAddedBytes { get; set; }
    public long DownloadedBytes { get; set; }
    public long PartialBytes { get; set; }
    public int LibraryPacks { get; set; }
    public long LibraryBytes { get; set; }
}

public static class DriverService
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static string IndexDir => Path.Combine(Logger.RootDir, "sdi-index");
    public static string LogDir => Path.Combine(Logger.RootDir, "sdi-logs");
    public static string TxtDir => Path.Combine(Logger.RootDir, "sdi-txt");
    public static string CfgPath => Path.Combine(Logger.RootDir, "sdi-lib.cfg");
    public static string DlLogDir => Path.Combine(Logger.RootDir, "sdi-dl-logs");
    public static string DlCfgPath => Path.Combine(Logger.RootDir, "sdi-dl.cfg");
    public static string TempRoot => Path.Combine(Logger.RootDir, "drivers-tmp");
    private static string LibFile => Path.Combine(Logger.RootDir, "drivers-library.txt");

    private const long FullLibraryBytes = 50L * 1024 * 1024 * 1024;
    private const int StartGraceSeconds = 90;
    private const int StallSeconds = 300;

    private static readonly Dictionary<string, string> CategoryMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Chipset"] = "Chipset", ["Video"] = "Vídeo", ["Videos"] = "Vídeo",
        ["Sound"] = "Som", ["Sounds"] = "Som", ["LAN"] = "Rede",
        ["WLAN-WiFi"] = "Wi-Fi", ["WWAN-4G"] = "4G / WWAN", ["wBluetooth"] = "Bluetooth",
        ["Camera"] = "Câmera", ["CardReader"] = "Leitor de cartões", ["Touchpad"] = "Touchpad",
        ["MassStorage"] = "Armazenamento", ["Monitor"] = "Monitor", ["Modem"] = "Modem",
        ["Telephone"] = "Telefonia", ["Printer"] = "Impressora", ["ThermoPrinter"] = "Impressora",
        ["TV"] = "TV / Captura", ["Biometric"] = "Biometria", ["Vendor"] = "Fabricante",
        ["xUSB"] = "USB", ["zUSB3"] = "USB", ["xVirtual"] = "Virtualização", ["zAndroid"] = "Android",
        ["Misc"] = "Outros", ["zLegal"] = "Outros"
    };

    private static readonly string[] CategoryOrder =
    {
        "Chipset", "Vídeo", "Som", "Rede", "Wi-Fi", "4G / WWAN", "Bluetooth", "Câmera", "Leitor de cartões",
        "Touchpad", "Armazenamento", "Monitor", "Modem", "Telefonia", "Impressora", "TV / Captura",
        "Biometria", "Fabricante", "USB", "Virtualização", "Android", "Outros"
    };

    // ================= Biblioteca =================

    public static DriverLibrary? InspectLibrary(string root)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
            string engine = FindEngine(root) ?? "";
            if (engine.Length == 0) return null;
            string drv = Path.Combine(root, "drivers");
            if (!Directory.Exists(drv)) return null;
            var lib = new DriverLibrary { Root = root.TrimEnd('\\'), EnginePath = engine, DriversDir = drv };
            foreach (var f in Directory.GetFiles(drv, "DP_*.7z"))
            {
                var fi = new FileInfo(f);
                lib.Packs.Add(new DriverPack { FileName = fi.Name, Category = CategoryOf(fi.Name), SizeBytes = fi.Length });
            }
            if (lib.Packs.Count == 0) return null;
            lib.Packs = lib.Packs.OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            return lib;
        }
        catch { return null; }
    }

    private static string? FindEngine(string root)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return null;
            var x64 = Directory.GetFiles(root, "SDI_x64_R*.exe");
            if (x64.Length > 0) return x64.OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).First();
            var any = Directory.GetFiles(root, "SDI_R*.exe");
            if (any.Length > 0) return any.OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).First();
        }
        catch { }
        return null;
    }

    public static DriverLibrary? InspectOrFind(string folder)
    {
        var lib = InspectLibrary(folder);
        if (lib != null) return lib;
        try
        {
            foreach (var sub in SafeSubDirs(folder))
            {
                lib = InspectLibrary(sub);
                if (lib != null) return lib;
            }
        }
        catch { }
        return null;
    }

    public static DriverLibrary? LoadSavedLibrary()
    {
        try
        {
            if (!File.Exists(LibFile)) return null;
            string p = File.ReadAllText(LibFile).Trim();
            return InspectLibrary(p);
        }
        catch { return null; }
    }

    public static void SaveLibrary(string root)
    {
        try
        {
            Directory.CreateDirectory(Logger.RootDir);
            File.WriteAllText(LibFile, root);
        }
        catch { }
    }

    public static DriverLibrary? DetectLibrary()
    {
        var saved = LoadSavedLibrary();
        if (saved != null) return saved;
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    string r = d.RootDirectory.FullName;
                    var lib = InspectLibrary(r);
                    if (lib != null) return lib;
                    foreach (var sub in SafeSubDirs(r))
                    {
                        lib = InspectLibrary(sub);
                        if (lib != null) return lib;
                    }
                }
                catch { }
            }
        }
        catch { }
        return null;
    }

    private static IEnumerable<string> SafeSubDirs(string dir)
    {
        string[] list;
        try { list = Directory.GetDirectories(dir); } catch { yield break; }
        foreach (var s in list)
        {
            string n = Path.GetFileName(s);
            if (n.Length == 0 || n.StartsWith("$")) continue;
            if (n.Equals("Windows", StringComparison.OrdinalIgnoreCase) || n.Equals("Program Files", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Program Files (x86)", StringComparison.OrdinalIgnoreCase) || n.Equals("ProgramData", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("Users", StringComparison.OrdinalIgnoreCase) || n.Equals("Recovery", StringComparison.OrdinalIgnoreCase) ||
                n.Equals("PerfLogs", StringComparison.OrdinalIgnoreCase) || n.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;
            yield return s;
        }
    }

    private static string CategoryOf(string fileName)
    {
        string n = Path.GetFileNameWithoutExtension(fileName);
        if (n.StartsWith("DP_", StringComparison.OrdinalIgnoreCase)) n = n[3..];
        int us = n.IndexOf('_');
        string key = us > 0 ? n[..us] : n;
        return CategoryMap.TryGetValue(key, out var label) ? label : "Outros";
    }

    public static List<DriverCategoryInfo> SummarizeCategories(DriverLibrary lib)
    {
        return lib.Packs
            .GroupBy(p => p.Category)
            .Select(g => new DriverCategoryInfo { Label = Loc.T(g.Key), Count = g.Count(), SizeBytes = g.Sum(p => p.SizeBytes) })
            .OrderBy(g => CatIndex(g.Label)).ThenBy(g => g.Label)
            .ToList();
    }

    private static int CatIndex(string label)
    {
        int i = Array.IndexOf(CategoryOrder, label);
        if (i < 0)
        {
            int j = Array.IndexOf(CategoryOrder, Loc.T(label));
            if (j >= 0) return j;
        }
        return i < 0 ? int.MaxValue : i;
    }

    // ================= Processos =================

    private static (int exit, string output) Run(string exe, string args, int timeoutMs, string? workDir = null)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = workDir ?? "",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Utf8NoBom,
                StandardErrorEncoding = Utf8NoBom
            };
            using var p = Process.Start(psi);
            if (p == null) return (-1, Loc.T("não foi possível iniciar o processo"));
            var so = p.StandardOutput.ReadToEndAsync();
            var se = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                return (-2, Loc.T("Tempo esgotado."));
            }
            string all = (so.Result + "\n" + se.Result).Trim();
            return (p.ExitCode, all);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    private static (int exit, string output) RunPnpUtil(string pnpArgs, int timeoutMs)
    {
        string cmd = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe";
        string args = "/d /s /c \"chcp 65001>nul & pnputil " + pnpArgs + "\"";
        return Run(cmd, args, timeoutMs);
    }

    private static string OneLine(string s, int max)
    {
        s = (s ?? "").Replace("\r", " ").Replace("\n", " ");
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Length <= max ? s.Trim() : s[..max].Trim() + "…";
    }

    private static string FirstErrorLine(string outp, int exit)
    {
        foreach (var l in (outp ?? "").Replace("\r", "").Split('\n'))
        {
            string t = l.Trim();
            if (t.Length == 0) continue;
            if (t.Contains("falha", StringComparison.OrdinalIgnoreCase) || t.Contains("erro", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("error", StringComparison.OrdinalIgnoreCase) || t.Contains("inválid", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("não foi possível", StringComparison.OrdinalIgnoreCase) || t.Contains("não pôde", StringComparison.OrdinalIgnoreCase))
                return OneLine(t, 160);
        }
        return Loc.T("código") + " " + exit;
    }

    // ================= Dispositivos =================

    public static DeviceScanInfo GetDevices()
    {
        var info = new DeviceScanInfo();
        try
        {
            string script =
                "$ErrorActionPreference='SilentlyContinue'; $WarningPreference='SilentlyContinue'; " +
                "[Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
                "$all=@(Get-CimInstance Win32_PnPEntity); " +
                "$p=@($all | Where-Object { $_.ConfigManagerErrorCode -ne 0 -and $_.ConfigManagerErrorCode -ne $null } | Select-Object Name,PNPClass,ConfigManagerErrorCode,DeviceID,Manufacturer); " +
                "'LBJSON:' + (@{ total=$all.Count; problems=$p } | ConvertTo-Json -Depth 4 -Compress) + ':LBEND'";
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var (ex, outp) = Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, 90000);
            int ja = outp.IndexOf("LBJSON:", StringComparison.Ordinal);
            int jb = outp.IndexOf(":LBEND", StringComparison.Ordinal);
            if (ex != 0 || ja < 0 || jb <= ja)
            {
                info.Error = Loc.T("código") + " " + ex;
                return info;
            }
            string json = outp.Substring(ja + 7, jb - ja - 7);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number) info.TotalDevices = t.GetInt32();
            if (root.TryGetProperty("problems", out var pr))
            {
                if (pr.ValueKind == JsonValueKind.Array)
                    foreach (var e in pr.EnumerateArray()) info.Problems.Add(ParseProblem(e));
                else if (pr.ValueKind == JsonValueKind.Object)
                    info.Problems.Add(ParseProblem(pr));
            }
            info.Problems = info.Problems.OrderBy(p => p.ErrorCode).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex)
        {
            info.Error = ex.Message;
            Logger.Log("drivers devices: " + ex.Message);
        }
        return info;
    }

    private static ProblemDevice ParseProblem(JsonElement e)
    {
        int code = 0;
        if (e.TryGetProperty("ConfigManagerErrorCode", out var c) && c.ValueKind == JsonValueKind.Number) code = c.GetInt32();
        return new ProblemDevice
        {
            Name = JsonStr(e, "Name"),
            PnpClass = JsonStr(e, "PNPClass"),
            ErrorCode = code,
            DeviceId = JsonStr(e, "DeviceID"),
            Manufacturer = JsonStr(e, "Manufacturer")
        };
    }

    private static string JsonStr(JsonElement e, string name)
    {
        if (e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String) return v.GetString() ?? "";
        return "";
    }

    // ================= Analise (SDI -nogui) =================

    private static void WriteCfg()
    {
        try
        {
            string content =
                "\"-drp_dir:drivers\"\r\n" +
                "\"-index_dir:indexes\\SDI\"\r\n" +
                "\"-output_dir:indexes\\SDI\\txt\"\r\n" +
                "\"-data_dir:tools\\SDI\"\r\n" +
                "\"-log_dir:logs\"\r\n" +
                "-lang:Brazilian\r\n" +
                "-filters:134\r\n" +
                "-license:1\r\n";
            if (File.Exists(CfgPath) && File.ReadAllText(CfgPath) == content) return;
            Directory.CreateDirectory(Logger.RootDir);
            File.WriteAllText(CfgPath, content);
        }
        catch (Exception ex) { Logger.Log("drivers cfg: " + ex.Message); }
    }

    private static void SyncIndex(DriverLibrary lib)
    {
        try
        {
            string src = Path.Combine(lib.Root, "indexes", "SDI");
            var wanted = new HashSet<string>(lib.Packs.Select(p => Path.GetFileNameWithoutExtension(p.FileName) + ".bin"), StringComparer.OrdinalIgnoreCase);
            foreach (var f in Directory.GetFiles(IndexDir, "*.bin"))
            {
                if (!wanted.Contains(Path.GetFileName(f))) { try { File.Delete(f); } catch { } }
            }
            int copied = 0, missing = 0;
            foreach (var p in lib.Packs)
            {
                string bin = Path.GetFileNameWithoutExtension(p.FileName) + ".bin";
                string s = Path.Combine(src, bin);
                if (!File.Exists(s) && bin.Length > 1)
                {
                    // índices baixados pelo SDI ficam com o 1º caractere trocado por "_" (DP_X.bin -> _P_X.bin)
                    string alt = Path.Combine(src, "_" + bin[1..]);
                    if (File.Exists(alt)) s = alt;
                }
                string d = Path.Combine(IndexDir, bin);
                if (!File.Exists(s)) { missing++; continue; }
                var si = new FileInfo(s);
                if (File.Exists(d))
                {
                    var di = new FileInfo(d);
                    if (di.Length == si.Length && di.LastWriteTimeUtc >= si.LastWriteTimeUtc) continue;
                }
                try { File.Copy(s, d, true); copied++; } catch { }
            }
            Logger.Log($"indice de drivers: {wanted.Count} pacotes, {copied} copiados, {missing} sem indice");
        }
        catch (Exception ex) { Logger.Log("indice de drivers: " + ex.Message); }
    }

    public static Task<DriverScanResult> ScanUpdatesAsync(DriverLibrary lib, IProgress<string>? progress)
        => Task.Run(() => ScanUpdates(lib, progress));

    private static DriverScanResult ScanUpdates(DriverLibrary lib, IProgress<string>? progress)
    {
        var res = new DriverScanResult();
        try
        {
            Logger.StartSession("drivers-scan");
            Logger.Log($"biblioteca: {lib.Root} | engine: {lib.EnginePath} | pacotes: {lib.PackCount}");
            progress?.Report(Loc.T("Preparando o índice de drivers..."));
            Directory.CreateDirectory(IndexDir);
            Directory.CreateDirectory(LogDir);
            Directory.CreateDirectory(TxtDir);
            SyncIndex(lib);
            WriteCfg();

            var before = new HashSet<string>(Directory.GetFiles(LogDir, "*_log.txt").Select(f => Path.GetFileName(f) ?? ""), StringComparer.OrdinalIgnoreCase);
            string args = $"-cfg:\"{CfgPath}\" -preservecfg -log_dir:{LogDir} -index_dir:{IndexDir} -output_dir:{TxtDir} -nogui";
            progress?.Report(Loc.T("Analisando dispositivos e drivers disponíveis..."));
            var (ex, outp) = Run(lib.EnginePath, args, 180000, lib.Root);
            Logger.Log($"sdi scan exit={ex} {OneLine(outp, 300)}");
            if (ex != 0)
            {
                res.Error = Loc.F("o mecanismo de análise retornou código {0}{1}", ex, outp.Length > 0 ? $" ({OneLine(outp, 120)})" : "");
                return res;
            }
            string? log = Directory.GetFiles(LogDir, "*_log.txt")
                .Select(f => new FileInfo(f))
                .Where(fi => !before.Contains(fi.Name))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .Select(fi => fi.FullName)
                .FirstOrDefault();
            if (log == null) { res.Error = Loc.T("o mecanismo de análise não gerou o arquivo de log"); return res; }
            Logger.Log("log de analise: " + log);
            ParseManagerLog(log, res);
            Logger.Log($"drivers scan: itens={res.Items.Count} devices={res.Devices} hwids={res.Hwids} erro='{res.Error}'");
        }
        catch (Exception ex)
        {
            Logger.Log("drivers scan: " + ex);
            res.Error = ex.Message;
        }
        return res;
    }

    private static void ParseManagerLog(string path, DriverScanResult res)
    {
        string text;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var sr = new StreamReader(fs, Encoding.Latin1))
            text = sr.ReadToEnd();

        var m = Regex.Match(text, @"\{matcher_print\[devices=(\d+),hwids=(\d+)\]");
        if (m.Success)
        {
            res.Devices = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            res.Hwids = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }

        int start = text.IndexOf("{manager_print", StringComparison.Ordinal);
        int end = text.IndexOf("}manager_print", StringComparison.Ordinal);
        if (start < 0 || end < 0 || end <= start)
        {
            res.Error = Loc.T("a análise não foi concluída pelo mecanismo (log incompleto)");
            return;
        }

        string body = text[start..end];
        DriverUpdateItem? item = null;
        string section = "";
        foreach (string raw in body.Replace("\r", "").Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.StartsWith('$') && line.Length > 6 && line[5] == ',')
            {
                item = new DriverUpdateItem { ReasonText = TranslateReason(line[6..].Trim()) };
                res.Items.Add(item);
                section = "";
                continue;
            }
            if (item == null) continue;
            string t = line.Trim();
            if (t.Length == 0) continue;
            if (t == "DeviceInfo") { section = "dev"; continue; }
            if (t == "Installed driver") { section = "inst"; continue; }
            if (t == "Available driver") { section = "avail"; continue; }
            if (t.StartsWith("HWID_reg", StringComparison.Ordinal)) continue;
            int c = t.IndexOf(':');
            if (c <= 0) continue;
            string key = t[..c].Trim();
            string val = t[(c + 1)..].Trim();
            switch (section)
            {
                case "dev":
                    if (key == "Name") item.DeviceName = val;
                    else if (key == "Status") item.DeviceStatus = TranslateStatus(val);
                    else if (key == "Class") item.DeviceClass = val;
                    break;
                case "inst":
                    if (key == "Name") item.InstalledName = val;
                    else if (key == "Provider") item.InstalledProvider = val;
                    else if (key == "Date") item.InstalledDate = val;
                    else if (key == "Version") item.InstalledVersion = val;
                    else if (key == "inf") item.InstalledInf = InfPath(val);
                    break;
                case "avail":
                    if (key == "Pack") item.AvailablePack = val;
                    else if (key == "Name") item.AvailableName = val;
                    else if (key == "Provider") item.AvailableProvider = val;
                    else if (key == "Date") item.AvailableDate = NormalizeUsDate(val);
                    else if (key == "Version") item.AvailableVersion = val;
                    else if (key == "HWID") item.AvailableHwid = val;
                    else if (key == "inf")
                    {
                        item.AvailableInfPath = InfPath(val);
                        int k = val.IndexOf(',');
                        item.AvailableInfSection = k >= 0 ? val[(k + 1)..].Trim() : "";
                    }
                    break;
            }
        }

        foreach (var it in res.Items)
        {
            if (string.IsNullOrWhiteSpace(it.InstalledVersion) || string.IsNullOrWhiteSpace(it.InstalledInf)) it.InstalledInf = "—";
            if (it.DeviceName.Length == 0) it.DeviceName = it.AvailableName.Length > 0 ? it.AvailableName : it.InstalledName;
            it.Selected = true;
        }
        res.Items = res.Items.Where(i => i.AvailableInfPath.Length > 0 && i.AvailablePack.Length > 0).ToList();
    }

    private static string InfPath(string val)
    {
        int k = val.IndexOf(',');
        return (k >= 0 ? val[..k] : val).Trim();
    }

    private static string NormalizeUsDate(string val)
    {
        string[] fmts = { "M/d/yyyy", "MM/dd/yyyy" };
        if (DateTime.TryParseExact(val, fmts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.ToString("dd/MM/yyyy");
        return val;
    }

    private static string TranslateStatus(string s)
    {
        if (s.StartsWith("The device has the following problem:", StringComparison.OrdinalIgnoreCase))
        {
            int k = s.LastIndexOf(':');
            string code = k >= 0 ? s[(k + 1)..].Trim() : "";
            return Loc.F("Problema no dispositivo (código {0})", code);
        }
        if (s.Equals("Driver is running", StringComparison.OrdinalIgnoreCase)) return Loc.T("Funcionando");
        return s;
    }

    private static string TranslateReason(string s)
    {
        if (s.StartsWith("Updated driver available", StringComparison.OrdinalIgnoreCase)) return Loc.T("Atualização disponível");
        if (s.Contains("not installed", StringComparison.OrdinalIgnoreCase)) return Loc.T("Driver ausente");
        if (s.StartsWith("Driver available", StringComparison.OrdinalIgnoreCase)) return Loc.T("Driver disponível");
        return s;
    }

    // ================= Instalacao =================

    public static Task<DriverInstallResult> InstallAsync(DriverLibrary lib, List<DriverUpdateItem> items, IProgress<string>? progress)
        => Task.Run(() => Install(lib, items, progress));

    private static DriverInstallResult Install(DriverLibrary lib, List<DriverUpdateItem> items, IProgress<string>? progress)
    {
        Logger.StartSession("drivers-install");
        Logger.Log($"instalar: {items.Count} itens | biblioteca: {lib.Root}");
        var res = new DriverInstallResult();
        int n = 0;
        foreach (var it in items)
        {
            n++;
            string label = string.IsNullOrWhiteSpace(it.DeviceName) ? it.PackName : it.DeviceName;
            try
            {
                string packName = Path.GetFileName(it.AvailablePack.Replace('/', '\\'));
                string pack = Path.Combine(lib.DriversDir, packName);
                string infRel = it.AvailableInfPath.Replace('/', '\\').TrimStart('\\');
                if (infRel.Length == 0 || !File.Exists(pack))
                {
                    res.Failed++;
                    res.Failures.Add(Loc.F("{0}: pacote {1} não encontrado na biblioteca", label, packName));
                    Logger.Log($"[drv FALHA] {label}: pacote/INF ausente ({pack})");
                    continue;
                }
                string dir = Path.GetDirectoryName(infRel) ?? "";
                string mask = dir.Length == 0 ? Path.GetFileName(infRel) : dir + "\\*";
                string tmp = Path.Combine(TempRoot, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
                try
                {
                    progress?.Report(Loc.F("Extraindo {0} de {1}: {2}...", n, items.Count, packName));
                    string args = $"-7z x \"drivers\\{packName}\" -y -r -o\"{tmp}\" \"{mask}\"";
                    var (ex, outp) = Run(lib.EnginePath, args, 300000, lib.Root);
                    string infFull = Path.Combine(tmp, infRel);
                    if (ex != 0 || !File.Exists(infFull))
                    {
                        res.Failed++;
                        res.Failures.Add(Loc.F("{0}: falha ao extrair o driver do pacote (código {1})", label, ex));
                        Logger.Log($"[drv FALHA] {label}: extracao exit={ex} mask='{mask}' {OneLine(outp, 200)}");
                        continue;
                    }
                    progress?.Report(Loc.F("Instalando {0} de {1}: {2}...", n, items.Count, label));
                    var (pex, pout) = RunPnpUtil($"/add-driver \"{infFull}\" /install", 300000);
                    bool ok = pex == 0;
                    Logger.Log($"[drv {(ok ? "OK" : "FALHA")}] {label} | {packName} | {infRel} | exit={pex} | {OneLine(pout, 300)}");
                    if (ok)
                    {
                        res.Installed++;
                        if (!res.InstalledPacks.Contains(packName, StringComparer.OrdinalIgnoreCase)) res.InstalledPacks.Add(packName);
                    }
                    else
                    {
                        res.Failed++;
                        res.Failures.Add($"{label}: {FirstErrorLine(pout, pex)}");
                    }
                }
                finally { TryDeleteDir(tmp); }
            }
            catch (Exception ex)
            {
                res.Failed++;
                res.Failures.Add($"{label}: {ex.Message}");
                Logger.Log($"[drv FALHA] {label}: {ex}");
            }
        }
        if (res.Installed > 0)
        {
            progress?.Report(Loc.T("Procurando alterações de hardware..."));
            try { RunPnpUtil("/scan-devices", 60000); } catch { }
        }
        Logger.Log($"drivers install: instalados={res.Installed} falhas={res.Failed}");
        return res;
    }

    private static void TryDeleteDir(string dir)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
            Directory.Delete(dir, true);
        }
        catch (Exception ex) { Logger.Log("limpar pasta temporaria: " + ex.Message); }
    }

    public static Task<(bool ok, string message, int infCount)> InstallFolderAsync(string folder, IProgress<string>? progress)
        => Task.Run(() =>
        {
            Logger.StartSession("drivers-folder");
            Logger.Log("instalar de pasta: " + folder);
            int infs = 0;
            try { infs = Directory.GetFiles(folder, "*.inf", SearchOption.AllDirectories).Length; } catch { }
            progress?.Report(Loc.T("Instalando drivers da pasta (pode demorar)..."));
            var (ex, outp) = RunPnpUtil($"/add-driver \"{folder.TrimEnd('\\')}\\*.inf\" /subdirs /install", 600000);
            if (ex == 0) RunPnpUtil("/scan-devices", 60000);
            int okCount = Regex.Matches(outp, "com êxito|successfully", RegexOptions.IgnoreCase).Count;
            Logger.Log($"install folder exit={ex} infs={infs} ok={okCount} {OneLine(outp, 500)}");
            bool ok = ex == 0;
            string infPart = infs == 1 ? Loc.F("1 arquivo INF processado", infs) : Loc.F("{0} arquivos INF processados", infs);
            string drvPart = okCount == 1 ? Loc.F("1 driver instalado", okCount) : Loc.F("{0} drivers instalados", okCount);
            string msg = ok
                ? infPart + "  ·  " + drvPart + "."
                : Loc.F("pnputil retornou {0}: {1}", ex, FirstErrorLine(outp, ex));
            return (ok, msg, infs);
        });

    public static Task<(bool ok, int count, string message)> ExportDriversAsync(string folder, IProgress<string>? progress)
        => Task.Run(() =>
        {
            Logger.StartSession("drivers-export");
            Logger.Log("exportar drivers para: " + folder);
            int before = 0, after = 0;
            try { Directory.CreateDirectory(folder); before = Directory.GetDirectories(folder).Length; } catch { }
            progress?.Report(Loc.T("Exportando drivers do Windows..."));
            var (ex, outp) = RunPnpUtil($"/export-driver * \"{folder.TrimEnd('\\')}\"", 300000);
            try { after = Directory.GetDirectories(folder).Length; } catch { }
            int added = Math.Max(0, after - before);
            bool ok = ex == 0;
            Logger.Log($"export exit={ex} pastas antes={before} depois={after} {OneLine(outp, 300)}");
            string msg = ok
                ? (added == 1 ? Loc.F("1 pacote de driver exportado", added) : Loc.F("{0} pacotes de driver exportados", added)) + "."
                : Loc.F("pnputil retornou {0}: {1}", ex, FirstErrorLine(outp, ex));
            return (ok, added, msg);
        });

    // ================= Limpeza pos-instalacao =================

    public static int CleanTempLeftovers()
    {
        int n = 0;
        try
        {
            if (!Directory.Exists(TempRoot)) return 0;
            foreach (var d in Directory.GetDirectories(TempRoot))
            {
                TryDeleteDir(d);
                if (!Directory.Exists(d)) n++;
            }
            foreach (var f in Directory.GetFiles(TempRoot))
            {
                try { File.Delete(f); n++; } catch { }
            }
        }
        catch (Exception ex) { Logger.Log("limpeza temporarios: " + ex.Message); }
        return n;
    }

    private static long DirSize(string dir)
    {
        long total = 0;
        try
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    private static void ClearDirContents(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir))
            {
                try
                {
                    var a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                    File.Delete(f);
                }
                catch { }
            }
            foreach (var d in Directory.GetDirectories(dir))
            {
                TryDeleteDir(d);
                if (Directory.Exists(d))
                {
                    try
                    {
                        foreach (var f in Directory.GetFiles(d, "*", SearchOption.AllDirectories))
                        {
                            var a = File.GetAttributes(f);
                            if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                        }
                        Directory.Delete(d, true);
                    }
                    catch { }
                }
            }
        }
        catch { }
    }

    // Remove copias de indice, logs do SDI, textos, config e logs do proprio LimpaApp.
    // Nunca toca na quarentena nem no caminho salvo da biblioteca.
    private static long CleanProgramDataArtifacts()
    {
        long freed = 0;
        foreach (var d in new[] { IndexDir, LogDir, TxtDir, TempRoot, Logger.LogDir })
        {
            freed += DirSize(d);
            ClearDirContents(d);
        }
        try
        {
            if (File.Exists(CfgPath))
            {
                freed += new FileInfo(CfgPath).Length;
                File.Delete(CfgPath);
            }
        }
        catch { }
        return freed;
    }

    public const string DownloadedLibraryMarker = ".limpaapp-baixado";

    public static bool IsLimpaDownloadedLibrary(string root)
    {
        try { return !string.IsNullOrWhiteSpace(root) && File.Exists(Path.Combine(root, DownloadedLibraryMarker)); }
        catch { return false; }
    }

    private static void MarkDownloadedLibrary(string dest)
    {
        try { File.WriteAllText(Path.Combine(dest, DownloadedLibraryMarker), "Biblioteca baixada pelo LimpaApp. Os pacotes .7z usados na instalacao podem ser apagados apos instalar."); }
        catch { }
    }

    public static DriverCleanupResult CleanupAfterLibraryInstall(DriverLibrary lib, DriverInstallResult res)
    {
        Logger.StartSession("drivers-cleanup");
        var c = new DriverCleanupResult();
        c.TempLeftovers = CleanTempLeftovers();
        if (!IsLimpaDownloadedLibrary(lib.Root))
        {
            // Biblioteca própria do usuário: guarda os pacotes usados para instalação offline.
            foreach (var packName in res.InstalledPacks)
            {
                string p = Path.Combine(lib.DriversDir, Path.GetFileName(packName));
                try
                {
                    if (!File.Exists(p)) continue;
                    c.PacksKept++;
                    c.PacksKeptBytes += new FileInfo(p).Length;
                }
                catch { }
            }
            Logger.Log($"limpeza pos-instalacao: biblioteca do usuario, {c.PacksKept} pacote(s) .7z mantido(s) ({c.PacksKeptBytes} bytes) temp={c.TempLeftovers}");
        }
        else
        {
            foreach (var packName in res.InstalledPacks)
            {
                string p = Path.Combine(lib.DriversDir, Path.GetFileName(packName));
                try
                {
                    if (!File.Exists(p)) continue;
                    long len = new FileInfo(p).Length;
                    var a = File.GetAttributes(p);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(p, a & ~FileAttributes.ReadOnly);
                    File.Delete(p);
                    if (!File.Exists(p)) { c.PacksRemoved++; c.PacksBytes += len; }
                }
                catch (Exception ex)
                {
                    c.PacksError = ex.Message;
                    Logger.Log($"limpeza pacote {packName}: {ex.Message}");
                }
            }
            Logger.Log($"limpeza pos-instalacao: pacotes={c.PacksRemoved} ({c.PacksBytes} bytes) temp={c.TempLeftovers} erro='{c.PacksError}'");
        }
        c.ProgramDataBytes = CleanProgramDataArtifacts();
        return c;
    }

    public static bool IsUnsafeToDeleteFolder(string folder, string? libraryRoot = null)
    {
        try
        {
            string full = Path.GetFullPath(folder).TrimEnd('\\');
            string root = (Path.GetPathRoot(full) ?? "").TrimEnd('\\');
            if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return true;
            var guarded = new List<string>();
            foreach (var sf in new[]
            {
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
                Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData
            })
            {
                string p = Environment.GetFolderPath(sf);
                if (!string.IsNullOrEmpty(p)) guarded.Add(p);
            }
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(profile)) guarded.Add(Path.Combine(profile, "Downloads"));
            if (!string.IsNullOrWhiteSpace(libraryRoot)) guarded.Add(libraryRoot);
            guarded.Add(Logger.RootDir);
            guarded.Add(AppContext.BaseDirectory);
            foreach (var p in guarded)
            {
                string g = Path.GetFullPath(p).TrimEnd('\\');
                if (g.Length == 0) continue;
                if (string.Equals(full, g, StringComparison.OrdinalIgnoreCase)) return true;
                if (g.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
        catch { return true; }
    }

    private static IEnumerable<string> SafeFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string d = stack.Pop();
            string[] files;
            try { files = Directory.GetFiles(d); } catch { files = Array.Empty<string>(); }
            foreach (var f in files) yield return f;
            string[] subs;
            try { subs = Directory.GetDirectories(d); } catch { subs = Array.Empty<string>(); }
            foreach (var s in subs)
            {
                bool reparse = false;
                try { reparse = (File.GetAttributes(s) & FileAttributes.ReparsePoint) != 0; } catch { reparse = true; }
                if (!reparse) stack.Push(s);
            }
        }
    }

    public static Task<DriverCleanupResult> CleanupAfterFolderInstallAsync(string folder, string? libraryRoot)
        => Task.Run(() => CleanupAfterFolderInstall(folder, libraryRoot));

    private static DriverCleanupResult CleanupAfterFolderInstall(string folder, string? libraryRoot)
    {
        Logger.StartSession("drivers-cleanup");
        var c = new DriverCleanupResult { Folder = folder };
        c.TempLeftovers = CleanTempLeftovers();
        try
        {
            string full = Path.GetFullPath(folder).TrimEnd('\\');
            if (IsUnsafeToDeleteFolder(full, libraryRoot))
            {
                c.FolderError = Loc.T("a pasta fica em um local protegido e não pode ser apagada por segurança");
            }
            else if (!Directory.Exists(full))
            {
                c.FolderRemoved = true;
            }
            else
            {
                foreach (var f in SafeFiles(full))
                {
                    try
                    {
                        long len = new FileInfo(f).Length;
                        var a = File.GetAttributes(f);
                        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                        File.Delete(f);
                        c.FolderFiles++;
                        c.FolderBytes += len;
                    }
                    catch (Exception ex)
                    {
                        c.FolderError = ex.Message;
                        Logger.Log("limpeza pasta item: " + ex.Message);
                    }
                }
                try { Directory.Delete(full, true); }
                catch (Exception ex) { if (c.FolderError.Length == 0) c.FolderError = ex.Message; }
                c.FolderRemoved = !Directory.Exists(full);
                if (!c.FolderRemoved && c.FolderError.Length == 0) c.FolderError = Loc.T("alguns arquivos continuam na pasta (em uso?)");
            }
        }
        catch (Exception ex)
        {
            c.FolderError = ex.Message;
        }
        Logger.Log($"limpeza pos-instalacao (pasta): arquivos={c.FolderFiles} ({c.FolderBytes} bytes) removida={c.FolderRemoved} temp={c.TempLeftovers} erro='{c.FolderError}'");
        c.ProgramDataBytes = CleanProgramDataArtifacts();
        return c;
    }

    // ================= Drivers online (Windows Update) =================

    private static string? ExtractMarkerJson(string outp)
    {
        int a = outp.IndexOf("LBJSON:", StringComparison.Ordinal);
        int b = outp.IndexOf(":LBEND", StringComparison.Ordinal);
        if (a < 0 || b <= a) return null;
        return outp.Substring(a + 7, b - a - 7);
    }

    private static int JsonInt(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    private static bool JsonBool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static List<string> JsonStrList(JsonElement e, string name)
    {
        var list = new List<string>();
        if (!e.TryGetProperty(name, out var v)) return list;
        if (v.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in v.EnumerateArray())
                if (it.ValueKind == JsonValueKind.String) list.Add(it.GetString() ?? "");
        }
        else if (v.ValueKind == JsonValueKind.String) list.Add(v.GetString() ?? "");
        return list;
    }

    private static string NormalizeWuError(string msg)
    {
        if (string.IsNullOrWhiteSpace(msg)) return "";
        string m = msg.Trim();
        if (m.Contains("0x8024402C", StringComparison.OrdinalIgnoreCase) || m.Contains("0x80072EE2", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("0x80072EE7", StringComparison.OrdinalIgnoreCase) || m.Contains("0x80072EFD", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("0x80072EFF", StringComparison.OrdinalIgnoreCase) || m.Contains("0x8024402F", StringComparison.OrdinalIgnoreCase) ||
            m.Contains("0x80072F8F", StringComparison.OrdinalIgnoreCase) || m.Contains("0x80072EFE", StringComparison.OrdinalIgnoreCase))
            return Loc.F("sem conexão com o Windows Update — verifique a internet e tente novamente ({0})", OneLine(m, 120));
        return OneLine(m, 200);
    }

    private static OnlineDriverInfo ParseOnlineItem(JsonElement e)
    {
        long size = 0;
        if (e.TryGetProperty("size", out var sv) && sv.ValueKind == JsonValueKind.Number) long.TryParse(sv.ToString(), out size);
        return new OnlineDriverInfo
        {
            Title = JsonStr(e, "title"),
            DriverClass = JsonStr(e, "cls"),
            Manufacturer = JsonStr(e, "manufacturer"),
            Provider = JsonStr(e, "provider"),
            SizeBytes = size
        };
    }

    public static Task<OnlineDriverScanResult> SearchOnlineDriversAsync()
        => Task.Run(() => SearchOnlineDrivers());

    private static OnlineDriverScanResult SearchOnlineDrivers()
    {
        var res = new OnlineDriverScanResult();
        try
        {
            Logger.StartSession("drivers-online");
            string script =
                "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
                "try { " +
                "$s=New-Object -ComObject Microsoft.Update.Session; $q=$s.CreateUpdateSearcher(); " +
                "$r=$q.Search(\"IsInstalled=0 and Type='Driver' and IsHidden=0\"); " +
                "$items=@(); foreach ($u in $r.Updates) { $items += @{ title=[string]$u.Title; cls=[string]$u.DriverClass; manufacturer=[string]$u.DriverManufacturer; provider=[string]$u.DriverProvider; size=[long]$u.MaxDownloadSize } }; " +
                "'LBJSON:' + (@{ error=''; items=$items } | ConvertTo-Json -Depth 5 -Compress) + ':LBEND'; " +
                "} catch { 'LBJSON:' + (@{ error=$_.Exception.Message; items=@() } | ConvertTo-Json -Depth 5 -Compress) + ':LBEND' }";
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var (ex, outp) = Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, 240000);
            string? json = ExtractMarkerJson(outp);
            if (json == null)
            {
                res.Error = ex == -2 ? Loc.T("Tempo esgotado ao consultar o Windows Update.") : Loc.F("não foi possível consultar o Windows Update (código {0})", ex);
                Logger.Log("online scan: sem resposta ex=" + ex);
                return res;
            }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            res.Error = NormalizeWuError(JsonStr(root, "error"));
            if (res.Error.Length == 0 && root.TryGetProperty("items", out var arr))
            {
                if (arr.ValueKind == JsonValueKind.Array)
                    foreach (var e in arr.EnumerateArray()) res.Items.Add(ParseOnlineItem(e));
                else if (arr.ValueKind == JsonValueKind.Object) res.Items.Add(ParseOnlineItem(arr));
            }
            Logger.Log($"online scan: itens={res.Items.Count} erro='{res.Error}'");
        }
        catch (Exception ex)
        {
            res.Error = ex.Message;
            Logger.Log("online scan: " + ex.Message);
        }
        return res;
    }

    public static Task<OnlineDriverInstallResult> InstallOnlineDriversAsync(IProgress<string>? progress)
        => Task.Run(() => InstallOnlineDrivers(progress));

    private static OnlineDriverInstallResult InstallOnlineDrivers(IProgress<string>? progress)
    {
        var res = new OnlineDriverInstallResult();
        try
        {
            Logger.StartSession("drivers-online");
            progress?.Report(Loc.T("Baixando drivers do Windows Update..."));
            string script =
                "$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
                "try { " +
                "$s=New-Object -ComObject Microsoft.Update.Session; $q=$s.CreateUpdateSearcher(); $crit=\"IsInstalled=0 and Type='Driver' and IsHidden=0\"; " +
                "$r=$q.Search($crit); $titles=@(); foreach ($u in $r.Updates) { $titles += [string]$u.Title }; $n=$titles.Count; " +
                "$dl=0; $err=''; $inst=0; $fail=0; $reb=$false; $ok=@(); $fails=@(); " +
                "if ($n -gt 0) { " +
                "$c=New-Object -ComObject Microsoft.Update.UpdateColl; " +
                "foreach ($u in $r.Updates) { try { if (-not $u.EulaAccepted) { $u.AcceptEula() } } catch {}; [void]$c.Add($u) }; " +
                "$d=$s.CreateUpdateDownloader(); $d.Updates=$c; $dr=$d.Download(); $dl=[int]$dr.ResultCode; " +
                "if ($dl -eq 2 -or $dl -eq 3) { " +
                "$i=$s.CreateUpdateInstaller(); $i.Updates=$c; $ir=$i.Install(); try { $reb=[bool]$ir.RebootRequired } catch {}; " +
                "$left=@(); try { $a=$q.Search($crit); foreach ($u in $a.Updates) { $left += [string]$u.Title } } catch {}; " +
                "foreach ($t in $titles) { if ($left -contains $t) { $fail++; $fails += ($t + ' (continua pendente)') } else { $inst++; $ok += $t } } " +
                "} else { $err='falha ao baixar os drivers (código ' + $dl + ')' } " +
                "}; " +
                "'LBJSON:' + (@{ found=$n; installed=$inst; failed=$fail; reboot=$reb; titles=$ok; fails=$fails; error=$err } | ConvertTo-Json -Depth 5 -Compress) + ':LBEND'; " +
                "} catch { 'LBJSON:' + (@{ found=0; installed=0; failed=0; reboot=$false; titles=@(); fails=@(); error=$_.Exception.Message } | ConvertTo-Json -Depth 5 -Compress) + ':LBEND' }";
            string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var (ex, outp) = Run("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + b64, 1800000);
            string? json = ExtractMarkerJson(outp);
            if (json == null)
            {
                res.Error = ex == -2 ? Loc.T("Tempo esgotado durante o download/instalação dos drivers.") : Loc.F("não foi possível concluir a instalação online (código {0})", ex);
                Logger.Log("online install: sem resposta ex=" + ex);
                return res;
            }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            res.Found = JsonInt(root, "found");
            res.Installed = JsonInt(root, "installed");
            res.Failed = JsonInt(root, "failed");
            res.RebootRequired = JsonBool(root, "reboot");
            res.Titles = JsonStrList(root, "titles");
            res.Failures = JsonStrList(root, "fails");
            res.Error = NormalizeWuError(JsonStr(root, "error"));
            Logger.Log($"online install: found={res.Found} installed={res.Installed} failed={res.Failed} reboot={res.RebootRequired} error='{res.Error}'");
        }
        catch (Exception ex)
        {
            res.Error = ex.Message;
            Logger.Log("online install: " + ex.Message);
        }
        return res;
    }

    public static DriverCleanupResult CleanupAfterOnlineInstall()
    {
        Logger.StartSession("drivers-cleanup");
        var c = new DriverCleanupResult();
        c.TempLeftovers = CleanTempLeftovers();
        try
        {
            string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SoftwareDistribution", "Download");
            long before = DirSize(dl);
            ClearDirContents(dl);
            long after = DirSize(dl);
            c.DownloadCacheBytes = Math.Max(0, before - after);
        }
        catch (Exception ex) { Logger.Log("limpeza cache WU: " + ex.Message); }
        Logger.Log($"limpeza pos-online: cache_wu={c.DownloadCacheBytes} bytes temp={c.TempLeftovers}");
        c.ProgramDataBytes = CleanProgramDataArtifacts();
        return c;
    }

    // ================= Biblioteca completa (download pelo SDI) =================

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

    private static long AllocatedSize(string path)
    {
        try
        {
            uint lo = GetCompressedFileSizeW(path, out uint hi);
            if (lo == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return 0;
            return ((long)hi << 32) + lo;
        }
        catch { return 0; }
    }

    private static (int files, long bytes) DirAllocated(string dir, string pattern)
    {
        int files = 0;
        long bytes = 0;
        try
        {
            if (!Directory.Exists(dir)) return (0, 0);
            foreach (var f in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories))
            {
                files++;
                bytes += AllocatedSize(f);
            }
        }
        catch { }
        return (files, bytes);
    }

    private static Dictionary<string, long> SnapshotPacks(string driversDir)
    {
        var d = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(driversDir)) return d;
            foreach (var f in Directory.GetFiles(driversDir, "DP_*.7z"))
            {
                try { var fi = new FileInfo(f); d[fi.Name] = fi.Length; } catch { }
            }
        }
        catch { }
        return d;
    }

    private static long NewPacksBytes(string driversDir, Dictionary<string, long> before)
    {
        long total = 0;
        try
        {
            foreach (var f in Directory.GetFiles(driversDir, "DP_*.7z"))
            {
                var fi = new FileInfo(f);
                if (!before.TryGetValue(fi.Name, out long old) || old != fi.Length) total += fi.Length;
            }
        }
        catch { }
        return total;
    }

    private static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    private static bool HasInternet()
    {
        foreach (var url in new[] { "https://sdi-tool.org/", "http://sdi.com.ru/", "https://driveroff.net/" })
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp/1.0");
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var resp = http.Send(req);
                if ((int)resp.StatusCode < 500) return true;
            }
            catch { }
        }
        return false;
    }

    // Pacotes do SDI só são baixados pelo próprio SDI em modo janela (mesmo oculto): -nogui não bombeia os alertas do torrent.
    // O download é feito em update\*.7z (arquivos esparsos) e, ao terminar, o SDI move tudo para drivers\ e índices.
    private static string? BootstrapSdiFromWeb(string dest)
    {
        string tmp = Path.Combine(TempRoot, "sdi-boot");
        string lastErr = Loc.T("tempo esgotado");
        try
        {
            TryDeleteDir(tmp);
            Directory.CreateDirectory(tmp);
            var sources = new (string url, bool zip)[]
            {
                ("https://DriverOff.net/sdi/SDI_R2601.7z", false),
                ("https://sdi-tool.org/releases/SDI_R2305.zip", true)
            };
            Logger.Log("download: baixando SDI (pacote minimo) da internet");
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LimpaApp/1.0");
            foreach (var (url, zip) in sources)
            {
                string file = Path.Combine(tmp, zip ? "sdi.zip" : "sdi.7z");
                try
                {
                    using (var resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                    {
                        resp.EnsureSuccessStatusCode();
                        using var fs = File.Create(file);
                        resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult().CopyTo(fs);
                    }
                    if (new FileInfo(file).Length < 100000) { lastErr = Loc.T("arquivo recebido inválido"); continue; }
                    if (zip) ZipFile.ExtractToDirectory(file, dest, true);
                    else
                    {
                        string tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                        var (ex, outp) = Run(tar, $"-xf \"{file}\" -C \"{dest}\"", 300000);
                        if (ex != 0)
                        {
                            lastErr = Loc.T("falha ao extrair o pacote");
                            Logger.Log($"bootstrap sdi: tar exit={ex} {OneLine(outp, 200)}");
                            continue;
                        }
                    }
                    Logger.Log("download: SDI obtido de " + url);
                    return null;
                }
                catch (Exception ex)
                {
                    lastErr = ex.Message;
                    Logger.Log($"bootstrap sdi ({url}): {ex.Message}");
                }
            }
            return Loc.F("Não foi possível baixar o SDI da internet: {0}.", OneLine(lastErr, 160));
        }
        finally { TryDeleteDir(tmp); }
    }

    private static void CleanDownloadStaging(string updateDir, bool hadUpdateDir, HashSet<string> preFiles)
    {
        try
        {
            if (!Directory.Exists(updateDir)) return;
            foreach (var f in Directory.GetFiles(updateDir, "*", SearchOption.AllDirectories))
            {
                if (preFiles.Contains(f)) continue;
                for (int i = 0; i < 4; i++)
                {
                    try
                    {
                        var a = File.GetAttributes(f);
                        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                        File.Delete(f);
                        break;
                    }
                    catch { Thread.Sleep(250); }
                }
            }
            if (!hadUpdateDir) TryDeleteDir(updateDir);
            else
            {
                foreach (var d in Directory.GetDirectories(updateDir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                {
                    try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
                }
            }
        }
        catch (Exception ex) { Logger.Log("limpeza download: " + ex.Message); }
    }

    private static string FmtEta(long seconds)
    {
        if (seconds < 60) return $"{Math.Max(1, seconds)} s";
        long m = (seconds + 30) / 60;
        if (m < 60) return $"{m} min";
        long h = m / 60, mm = m % 60;
        return mm > 0 ? $"{h} h {mm} min" : $"{h} h";
    }

    public static long PartialDownloadBytes(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return 0;
            var (_, bytes) = DirAllocated(Path.Combine(folder, "update"), "*.7z");
            return bytes;
        }
        catch { return 0; }
    }

    public static bool DeleteDownloadFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return true;
            for (int i = 0; i < 6; i++)
            {
                try { Directory.Delete(folder, true); return true; }
                catch { Thread.Sleep(500); }
            }
            return !Directory.Exists(folder);
        }
        catch { return false; }
    }

    public static Task<DriverDownloadResult> DownloadLibraryAsync(string folder, string? sourceLibraryRoot, IProgress<DriverDownloadProgress>? progress, CancellationToken ct)
        => Task.Run(() => DownloadLibrary(folder, sourceLibraryRoot, progress, ct));

    private static DriverDownloadResult DownloadLibrary(string folder, string? sourceLibraryRoot, IProgress<DriverDownloadProgress>? progress, CancellationToken ct)
    {
        Logger.StartSession("drivers-download");
        var res = new DriverDownloadResult();
        Process? p = null;
        bool cfgWritten = false;
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) { res.Error = Loc.T("Nenhuma pasta escolhida."); return res; }
            string dest = Path.GetFullPath(folder).TrimEnd('\\');
            res.Folder = dest;
            string root = (Path.GetPathRoot(dest) ?? "").TrimEnd('\\');
            if (dest.Length == 0 || string.Equals(dest, root, StringComparison.OrdinalIgnoreCase))
            {
                res.Error = Loc.T("Escolha uma pasta comum no disco (não a raiz).");
                return res;
            }
            foreach (var sf in new[]
            {
                Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.CommonApplicationData
            })
            {
                string g = Environment.GetFolderPath(sf).TrimEnd('\\');
                if (g.Length > 0 && string.Equals(dest, g, StringComparison.OrdinalIgnoreCase))
                {
                    res.Error = Loc.T("Essa pasta é protegida do Windows. Escolha uma pasta comum, como C:\\Drivers.");
                    return res;
                }
            }
            Logger.Log($"biblioteca download: destino={dest} | origem={sourceLibraryRoot ?? "(nenhuma)"}");

            var existing = InspectLibrary(dest);
            string? engine = FindEngine(dest);
            bool destExists = Directory.Exists(dest);
            bool empty = true;
            if (destExists)
            {
                try { empty = !Directory.EnumerateFileSystemEntries(dest).Any(); } catch { empty = false; }
            }
            if (destExists && !empty && existing == null && engine == null)
            {
                res.Error = Loc.T("A pasta escolhida não está vazia e não é uma biblioteca do SDI. Escolha uma pasta vazia ou uma biblioteca existente.");
                return res;
            }

            long partialBefore = PartialDownloadBytes(dest);
            long need = Math.Max(1L << 30, FullLibraryBytes - (existing?.TotalBytes ?? 0) - partialBefore);
            try
            {
                string drvRoot = Path.GetPathRoot(dest) ?? "";
                long free = new DriveInfo(drvRoot).AvailableFreeSpace;
                if (free < need)
                {
                    res.Error = Loc.F("Espaço insuficiente em {0}: são necessários cerca de {1} livres para guardar os drivers e há apenas {2}.", drvRoot, Fmt.Bytes(need), Fmt.Bytes(free));
                    return res;
                }
            }
            catch { }

            progress?.Report(new DriverDownloadProgress { Status = Loc.T("Verificando a conexão com a internet...") });
            if (!HasInternet())
            {
                res.Error = Loc.T("Sem conexão com a internet. Conecte-se e tente novamente.");
                return res;
            }
            if (partialBefore > 0)
            {
                Logger.Log($"download: retomando parcial existente ({partialBefore} bytes) em {dest}");
                progress?.Report(new DriverDownloadProgress { Status = Loc.F("Retomando download anterior… {0} já baixados", Fmt.Bytes(partialBefore)), DownloadedBytes = partialBefore });
            }
            if (ct.IsCancellationRequested) { res.Canceled = true; return res; }

            try { Directory.CreateDirectory(dest); }
            catch (Exception ex) { res.Error = Loc.F("Não foi possível criar a pasta: {0}", ex.Message); return res; }

            if (engine == null)
            {
                progress?.Report(new DriverDownloadProgress { Status = Loc.T("Preparando o SDI na pasta escolhida...") });
                string? srcEngine = !string.IsNullOrWhiteSpace(sourceLibraryRoot) ? FindEngine(sourceLibraryRoot!) : null;
                if (srcEngine != null)
                {
                    try
                    {
                        string dst = Path.Combine(dest, Path.GetFileName(srcEngine));
                        File.Copy(srcEngine, dst, true);
                        string srcTools = Path.Combine(sourceLibraryRoot!, "tools", "SDI");
                        if (Directory.Exists(srcTools)) CopyDir(srcTools, Path.Combine(dest, "tools", "SDI"));
                        engine = dst;
                        Logger.Log("download: motor copiado de " + srcEngine);
                    }
                    catch (Exception ex) { Logger.Log("download: copiar motor: " + ex.Message); engine = null; }
                }
                if (engine == null)
                {
                    progress?.Report(new DriverDownloadProgress { Status = Loc.T("Baixando o SDI (pacote mínimo) da internet...") });
                    string? err = BootstrapSdiFromWeb(dest);
                    if (err != null) { res.Error = err; return res; }
                    engine = FindEngine(dest);
                    if (engine == null) { res.Error = Loc.T("O SDI não foi encontrado depois de baixado."); return res; }
                }
            }
            if (ct.IsCancellationRequested) { res.Canceled = true; return res; }

            string driversDir = Path.Combine(dest, "drivers");
            string updateDir = Path.Combine(dest, "update");
            string cfg =
                "\"-drp_dir:drivers\"\r\n" +
                "\"-index_dir:indexes\\SDI\"\r\n" +
                "\"-output_dir:indexes\\SDI\\txt\"\r\n" +
                "\"-data_dir:tools\\SDI\"\r\n" +
                "\"-log_dir:" + DlLogDir + "\"\r\n" +
                "-lang:Brazilian\r\n" +
                "-license:1\r\n" +
                "-port:50171\r\n" +
                "-downlimit:0\r\n" +
                "-uplimit:0\r\n";
            try
            {
                Directory.CreateDirectory(driversDir);
                Directory.CreateDirectory(Path.Combine(dest, "indexes", "SDI"));
                ClearDirContents(DlLogDir);
                Directory.CreateDirectory(DlLogDir);
                File.WriteAllText(DlCfgPath, cfg);
                cfgWritten = true;
            }
            catch (Exception ex) { res.Error = Loc.F("Não foi possível preparar a pasta: {0}", ex.Message); return res; }

            bool hadUpdateDir = Directory.Exists(updateDir);
            var preFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (hadUpdateDir)
            {
                try { foreach (var f in Directory.GetFiles(updateDir, "*", SearchOption.AllDirectories)) preFiles.Add(f); } catch { }
            }
            var beforePacks = SnapshotPacks(driversDir);

            var psi = new ProcessStartInfo
            {
                FileName = engine,
                Arguments = $"-cfg:\"{DlCfgPath}\" -preservecfg -checkupdates -autoupdate -autoclose -wndsc:0 -license:1",
                WorkingDirectory = dest,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            p = Process.Start(psi);
            if (p == null) { res.Error = Loc.T("Não foi possível iniciar o SDI."); return res; }
            Logger.Log($"download: SDI iniciado pid={p.Id} engine={Path.GetFileName(engine)}");

            DateTime start = DateTime.UtcNow, lastChange = start, lastReport = DateTime.MinValue;
            long lastBytes = -1;
            double speed = 0;
            long sampleBytes = -1;
            long initialBytes = -1;
            DateTime sampleTime = start;
            string stop = "";
            string lastStatus = "";
            while (true)
            {
                bool exited = p.WaitForExit(1000);
                if (ct.IsCancellationRequested) { stop = "cancel"; break; }
                if (exited) break;

                var (updFiles, updBytes) = DirAllocated(updateDir, "*.7z");
                long downloaded = updBytes + NewPacksBytes(driversDir, beforePacks);
                DateTime now = DateTime.UtcNow;
                if (initialBytes < 0) initialBytes = downloaded;
                if (downloaded != lastBytes) { lastBytes = downloaded; lastChange = now; }

                double dt = (now - sampleTime).TotalSeconds;
                if (sampleBytes < 0)
                {
                    sampleBytes = downloaded;
                    sampleTime = now;
                }
                else if (dt >= 0.5)
                {
                    double inst = Math.Max(0, (downloaded - sampleBytes) / dt);
                    speed = speed <= 0 ? inst : speed * 0.6 + inst * 0.4;
                    sampleBytes = downloaded;
                    sampleTime = now;
                }
                long speedNow = downloaded > 0 ? (long)Math.Round(speed) : 0;
                if (speedNow < 1024) speedNow = 0;
                long remaining = Math.Max(0, FullLibraryBytes - downloaded);
                string eta = remaining > 0 && speedNow > 0 ? FmtEta(remaining / speedNow) : "";

                string status = downloaded <= 0 && updFiles == 0
                    ? Loc.T("Consultando a lista de pacotes de drivers no servidor do SDI...")
                    : downloaded <= 0
                        ? Loc.T("Aguardando dados dos pacotes de drivers...")
                        : speedNow > 0
                            ? remaining > 0
                                ? Loc.F("Baixando pacotes de drivers… {0} de ~{2} · {1}/s · faltam ~{3}", Fmt.Bytes(downloaded), Fmt.Bytes(speedNow), Fmt.Bytes(FullLibraryBytes), eta)
                                : Loc.F("Baixando pacotes de drivers… {0} baixados · {1}/s · finalizando", Fmt.Bytes(downloaded), Fmt.Bytes(speedNow))
                            : downloaded <= initialBytes && initialBytes > 0
                                ? Loc.F("Retomando download… {0} já baixados · conectando ao torrent do SDI (pode levar até 1 minuto)", Fmt.Bytes(downloaded))
                                : downloaded <= initialBytes
                                    ? Loc.T("Conectando ao torrent do SDI… aguardando os primeiros dados (pode levar até 1 minuto)")
                                    : Loc.F("Baixando pacotes de drivers… {0} baixados", Fmt.Bytes(downloaded));
                if (status != lastStatus || (now - lastReport).TotalSeconds >= 1)
                {
                    lastStatus = status;
                    lastReport = now;
                    progress?.Report(new DriverDownloadProgress { Status = status, DownloadedBytes = Math.Max(0, downloaded), SpeedBytesPerSec = speedNow });
                }

                double idle = (now - lastChange).TotalSeconds;
                if (downloaded <= 0 && updFiles == 0 && (now - start).TotalSeconds > StartGraceSeconds) { stop = "none"; break; }
                if ((downloaded > 0 || updFiles > 0) && idle > StallSeconds) { stop = "stall"; break; }
            }

            if (stop.Length > 0)
            {
                try { if (!p.HasExited) p.Kill(true); } catch { }
                try { p.WaitForExit(8000); } catch { }
                Logger.Log($"download: interrompido motivo={stop}");
                var cur = SnapshotPacks(driversDir);
                var (updLeftFiles, updLeftBytes) = DirAllocated(updateDir, "*.7z");
                res.LibraryPacks = cur.Count;
                res.LibraryBytes = cur.Values.Sum();
                res.DownloadedBytes = Math.Max(0, lastBytes);
                if (stop == "cancel")
                {
                    res.Canceled = true;
                    res.PartialBytes = updLeftBytes;
                    Logger.Log($"download: cancelado; parciais mantidos update={updLeftFiles} arquivo(s) ({updLeftBytes} bytes) biblioteca={cur.Count} pacote(s)");
                    return res;
                }
                if (stop == "none")
                {
                    CleanDownloadStaging(updateDir, hadUpdateDir, preFiles);
                    res.Ok = true;
                    res.NothingToDo = true;
                    return res;
                }
                res.PartialBytes = updLeftBytes;
                res.Error = Loc.T("O download ficou sem progresso e foi interrompido. Os pacotes parciais foram mantidos na pasta; verifique a conexão com a internet e o espaço livre no disco e tente novamente para retomar de onde parou.");
                return res;
            }

            int exit = p.ExitCode;
            var after = SnapshotPacks(driversDir);
            var added = after.Where(kv => !beforePacks.ContainsKey(kv.Key)).ToList();
            long addedBytes = added.Sum(kv => kv.Value);
            int removed = beforePacks.Keys.Count(k => !after.ContainsKey(k));
            var (finalUpdFiles, finalUpdBytes) = DirAllocated(updateDir, "*.7z");
            CleanDownloadStaging(updateDir, hadUpdateDir, preFiles);

            res.LibraryPacks = after.Count;
            res.LibraryBytes = after.Values.Sum();
            res.PacksAdded = added.Count;
            res.PacksRemoved = removed;
            res.PacksAddedBytes = addedBytes;
            res.DownloadedBytes = addedBytes + finalUpdBytes;
            Logger.Log($"download: SDI encerrou exit={exit} novos={added.Count} ({addedBytes} bytes) substituidos={removed} update_restante={finalUpdFiles} biblioteca={after.Count} pacotes ({res.LibraryBytes} bytes)");

            if (added.Count == 0)
            {
                if (res.DownloadedBytes > 0 || exit != 0)
                {
                    res.Error = Loc.F("O SDI foi encerrado sem concluir o download (código {0}). Verifique a conexão com a internet e o espaço livre no disco.", exit);
                    return res;
                }
                res.Ok = true;
                res.NothingToDo = true;
                return res;
            }
            res.Ok = true;
            MarkDownloadedLibrary(dest);
        }
        catch (Exception ex)
        {
            Logger.Log("download: " + ex);
            res.Ok = false;
            res.Error = ex.Message;
            if (!string.IsNullOrWhiteSpace(res.Folder)) res.PartialBytes = PartialDownloadBytes(res.Folder);
            try { if (p != null && !p.HasExited) { p.Kill(true); p.WaitForExit(5000); } } catch { }
        }
        finally
        {
            try { p?.Dispose(); } catch { }
            if (cfgWritten) { try { File.Delete(DlCfgPath); } catch { } }
            TryDeleteDir(DlLogDir);
        }
        return res;
    }
}
