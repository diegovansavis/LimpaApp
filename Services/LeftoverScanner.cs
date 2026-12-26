using System.IO;
using System.Text.RegularExpressions;
using LimpaApp.Models;
using Microsoft.Win32;

namespace LimpaApp.Services;

public static class LeftoverScanner
{
    public const string CatFiles = "Arquivos e pastas";
    public const string CatTemp = "Temporários";
    public const string CatRegistry = "Registro";
    public const string CatServices = "Serviços";
    public const string CatTasks = "Tarefas agendadas";
    public const string CatStartup = "Inicialização";

    public static List<LeftoverItem> Scan(AppInfo app)
    {
        var items = new List<LeftoverItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nameTokens = TextUtil.NameTokens(app.Name);
        var pubTokens = TextUtil.PublisherTokens(app.Publisher);
        string installLoc = ProgramScanner.CleanPath(app.InstallLocation);

        Logger.Log($"[leftovers] app='{app.Name}' pub='{app.Publisher}' loc='{installLoc}' nameTokens=[{string.Join(",", nameTokens)}] pubTokens=[{string.Join(",", pubTokens)}]");

        try { ScanFiles(app, items, seen, nameTokens, pubTokens, installLoc); } catch (Exception ex) { Logger.Log("leftovers files: " + ex.Message); }
        try { ScanTemp(items, seen, nameTokens); } catch (Exception ex) { Logger.Log("leftovers temp: " + ex.Message); }
        try { ScanRegistry(app, items, seen, nameTokens, pubTokens, installLoc); } catch (Exception ex) { Logger.Log("leftovers reg: " + ex.Message); }
        try { ScanServices(items, seen, nameTokens, pubTokens, installLoc); } catch (Exception ex) { Logger.Log("leftovers services: " + ex.Message); }
        try { ScanTasks(items, seen, nameTokens, pubTokens, installLoc); } catch (Exception ex) { Logger.Log("leftovers tasks: " + ex.Message); }
        try { ScanStartup(items, seen, nameTokens, pubTokens); } catch (Exception ex) { Logger.Log("leftovers startup: " + ex.Message); }

        foreach (var it in items) Logger.Log($"[leftovers] {it.Category} | {it.Kind} | {it.Display} | {it.Detail} {(it.HasWarning ? "| AVISO: " + it.Warning : "")}");
        return items.OrderBy(i => i.Order).ThenBy(i => i.Display, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsProtectedDir(string full)
    {
        try
        {
            string p = Path.GetFullPath(full).TrimEnd('\\');
            string[] comps = p.Split('\\');
            if (comps.Length < 3) return true; // ex: C:\Foo
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\');
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
            string rd = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\');
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
            string lal = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
            var protectedList = new List<string> { win, pf, pf86, pd, lad, rd, up,
                Path.Combine(pf, "Common Files"), Path.Combine(pf86, "Common Files"),
                Path.Combine(lad, "Programs"), Path.Combine(lad, "Temp"),
                Path.Combine(lad, "Microsoft"), Path.Combine(rd, "Microsoft"),
                Path.Combine(pd, "Microsoft"), Path.Combine(pd, "Package Cache"),
                Path.Combine(up, "Desktop"), Path.Combine(up, "Documents"), Path.Combine(up, "Downloads") };
            foreach (var pr in protectedList)
                if (string.Equals(p, pr, StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith(Path.Combine(pd, "Microsoft") + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith(lad + "\\Temp\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch { return true; }
    }

    private static void AddItem(List<LeftoverItem> items, HashSet<string> seen, LeftoverItem item, string dedupeKey)
    {
        if (!seen.Add(dedupeKey)) return;
        items.Add(item);
    }

    private static string[] SplitWords(string s) => TextUtil.Norm(s).Split(new[] { ' ', '-', '_', '.', ',', '(', ')', '[', ']', '&', '+' }, StringSplitOptions.RemoveEmptyEntries);

    // ============ ARQUIVOS E PASTAS ============
    private static void ScanFiles(AppInfo app, List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens, List<string> pubTokens, string installLoc)
    {
        string normLoc = TextUtil.Norm(installLoc);

        void TryAddDir(string dir, bool strong, string extraDetail = "")
        {
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (!Directory.Exists(full)) return;
                if (IsProtectedDir(full)) return;
                if (!seen.Add("path:" + full.ToLowerInvariant())) return;
                long size = ProgramScanner.ComputeFolderSize(full);
                items.Add(new LeftoverItem
                {
                    Category = Loc.T(CatFiles), Order = 0, Kind = LeftoverKind.Folder,
                    Display = full,
                    Detail = Loc.T(strong ? "pasta" : "pasta do fabricante") + " · " + (size > 0 ? Fmt.Bytes(size) : Loc.T("tamanho n/d")) + extraDetail,
                    SizeBytes = size,
                    Warning = strong ? "" : Loc.T("Pode ser compartilhada com outros programas do mesmo fabricante"),
                    Payload = full
                });
            }
            catch { }
        }

        // 1. pasta de instalacao informada no registro
        if (installLoc.Length > 3 && Directory.Exists(installLoc)) TryAddDir(installLoc, true, "");

        // 2. varredura em pastas comuns
        // homeStrict: pasta do usuario (C:\Users\<nome>) — onde ficam pastas
        // ocultas tipo ".qoder". Ali o casamento e mais rigido para nao pegar
        // pasta pessoal do usuario que so contem o nome no meio.
        var roots = new List<(string Path, bool HomeStrict)>();
        void AddRoot(string? r, bool homeStrict = false) { if (!string.IsNullOrWhiteSpace(r)) roots.Add((r!, homeStrict)); }
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"));
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), homeStrict: true);
        AddRoot(Environment.GetEnvironmentVariable("PUBLIC")); // C:\Users\Public

        foreach (var (root, homeStrict) in roots.DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root); } catch { continue; }
            foreach (string d in dirs)
            {
                try
                {
                    string nm = Path.GetFileName(d);
                    string normDir = TextUtil.Norm(nm);
                    if (normDir.Length < 3) continue;
                    if (normDir is "microsoft" or "windows" or "common files" or "windowsapps" or "modifiablewindowsapps" or "temp" or "limpaapp") continue;
                    if (homeStrict && normDir.TrimStart('.') is "appdata" or "desktop" or "documents" or "downloads" or "pictures" or "music" or "videos" or "onedrive" or "saved games" or "searches" or "links" or "favorites" or "contacts" or "3d objects") continue;
                    // ".qoder" -> "qoder" para casar com o token do programa
                    string bareDir = normDir.TrimStart('.');
                    var words = SplitWords(nm);
                    List<string> matched;
                    bool pubMatch;
                    if (homeStrict)
                    {
                        matched = nameTokens.Where(t => bareDir == t || words.Contains(t) ||
                            bareDir.StartsWith(t + "-") || bareDir.StartsWith(t + "_") || bareDir.StartsWith(t + ".")).ToList();
                        pubMatch = pubTokens.Any(t => bareDir == t || words.Contains(t));
                    }
                    else
                    {
                        matched = nameTokens.Where(t => normDir.Contains(t)).ToList();
                        pubMatch = pubTokens.Any(t => words.Contains(t));
                    }
                    bool strongMatch = matched.Any(t => !pubTokens.Contains(t));
                    if (!strongMatch && matched.Count == 0 && !pubMatch) continue;
                    // pasta pai/mao da pasta de instalacao ja adicionada?
                    string full = Path.GetFullPath(d).TrimEnd('\\');
                    if (normLoc.Length > 5 && (normLoc.StartsWith(TextUtil.Norm(full) + "\\") || TextUtil.Norm(full).StartsWith(normLoc + "\\"))) continue;
                    TryAddDir(full, strongMatch, homeStrict ? " · " + Loc.T("na pasta do usuário") : "");
                }
                catch { }
            }
        }

        // 3. arquivos soltos na pasta do usuario (ex.: .qoder.json, qoder.log)
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string f in Directory.EnumerateFiles(home))
            {
                try
                {
                    string nm = Path.GetFileName(f);
                    string bare = TextUtil.Norm(Path.GetFileNameWithoutExtension(nm)).TrimStart('.');
                    if (bare.Length < 4) continue;
                    var words = SplitWords(nm);
                    var matched = nameTokens.Where(t => bare == t || words.Contains(t) ||
                        bare.StartsWith(t + "-") || bare.StartsWith(t + "_") || bare.StartsWith(t + ".")).ToList();
                    if (matched.Count == 0) continue;
                    bool strong = matched.Any(t => !pubTokens.Contains(t));
                    string full = Path.GetFullPath(f);
                    if (!seen.Add("path:" + full.ToLowerInvariant())) continue;
                    long size = 0; try { size = new FileInfo(full).Length; } catch { }
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatFiles), Order = 0, Kind = LeftoverKind.File, Display = full,
                        Detail = Loc.T("arquivo na pasta do usuário") + " · " + Fmt.Bytes(size), SizeBytes = size,
                        Warning = strong ? "" : Loc.T("Pode ser compartilhada com outros programas do mesmo fabricante"),
                        Payload = full
                    });
                }
                catch { }
            }
        }
        catch { }
    }

    // ============ TEMPORARIOS ============
    private static void ScanTemp(List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens)
    {
        if (nameTokens.Count == 0) return;
        var temps = new List<string> { Path.GetTempPath() };
        string winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
        if (!temps[0].TrimEnd('\\').Equals(winTemp, StringComparison.OrdinalIgnoreCase)) temps.Add(winTemp);

        foreach (string t in temps)
        {
            if (!Directory.Exists(t)) continue;
            string[] dirs; string[] files;
            try { dirs = Directory.GetDirectories(t); } catch { continue; }
            try { files = Directory.GetFiles(t); } catch { files = Array.Empty<string>(); }
            foreach (string d in dirs)
            {
                try
                {
                    string nm = Path.GetFileName(d);
                    if (!TextUtil.MatchesAny(nm, nameTokens)) continue;
                    string full = Path.GetFullPath(d).TrimEnd('\\');
                    if (!seen.Add("path:" + full.ToLowerInvariant())) continue;
                    long size = ProgramScanner.ComputeFolderSize(full);
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatTemp), Order = 1, Kind = LeftoverKind.Folder, Display = full,
                        Detail = Loc.T("pasta temporária") + " · " + (size > 0 ? Fmt.Bytes(size) : Loc.T("tamanho n/d")), SizeBytes = size, Payload = full
                    });
                }
                catch { }
            }
            foreach (string f in files)
            {
                try
                {
                    string nm = Path.GetFileName(f);
                    if (!TextUtil.MatchesAny(nm, nameTokens)) continue;
                    string full = Path.GetFullPath(f);
                    if (!seen.Add("path:" + full.ToLowerInvariant())) continue;
                    long size = 0; try { size = new FileInfo(full).Length; } catch { }
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatTemp), Order = 1, Kind = LeftoverKind.File, Display = full,
                        Detail = Loc.T("arquivo temporário") + " · " + Fmt.Bytes(size), SizeBytes = size, Payload = full
                    });
                }
                catch { }
            }
        }
    }

    // ============ REGISTRO ============
    private static readonly HashSet<string> ProtectedSoftwareKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "microsoft", "windows", "policies", "classes", "wow6432node", "registeredapplications", "clients", "schemes",
        "trace", "license", "limpaapp", "intel", "realtek", "nvidia", "amd"
    };

    private static void ScanRegistry(AppInfo app, List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens, List<string> pubTokens, string installLoc)
    {
        // --- uninstall ghosts ---
        var hiveViews = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
        };

        foreach (var (hive, view) in hiveViews)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var un = bk.OpenSubKey(AppInfo.UninstallSubKey.TrimEnd('\\'));
                if (un == null) continue;
                foreach (string sub in un.GetSubKeyNames())
                {
                    try
                    {
                        using var k = un.OpenSubKey(sub);
                        if (k == null) continue;
                        string? dn = k.GetValue("DisplayName") as string;
                        bool sameKey = hive == app.Hive && view == app.View && string.Equals(sub, app.KeyName, StringComparison.OrdinalIgnoreCase);
                        bool sameName = !string.IsNullOrWhiteSpace(dn) && string.Equals(dn!.Trim(), app.Name.Trim(), StringComparison.OrdinalIgnoreCase);
                        if (!sameKey && !sameName) continue;
                        string disp = (hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\") +
                                      (view == RegistryView.Registry32 ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" : AppInfo.UninstallSubKey) + sub;
                        if (!seen.Add("reg:" + disp.ToLowerInvariant())) continue;
                        items.Add(new LeftoverItem
                        {
                            Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryKey, Display = disp,
                            Detail = Loc.T("entrada de desinstalação restante"),
                            Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = AppInfo.UninstallSubKey + sub }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- chaves SOFTWARE\<App> ---
        var swRoots = new (RegistryHive hive, RegistryView view, string display)[] {
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKLM\SOFTWARE\"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKLM\SOFTWARE\WOW6432Node\"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKCU\SOFTWARE\"),
            (RegistryHive.CurrentUser, RegistryView.Registry32, @"HKCU\SOFTWARE\WOW6432Node\"),
        };
        foreach (var (hive, view, dispRoot) in swRoots)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var sw = bk.OpenSubKey("SOFTWARE");
                if (sw == null) continue;
                foreach (string sub in sw.GetSubKeyNames())
                {
                    try
                    {
                        string normSub = TextUtil.Norm(sub);
                        if (ProtectedSoftwareKeys.Contains(normSub)) continue;
                        var words = SplitWords(sub);
                        var matched = nameTokens.Where(t => normSub == t || words.Contains(t)).ToList();
                        bool strong = matched.Any(t => !pubTokens.Contains(t));
                        bool pubMatch = pubTokens.Any(t => words.Contains(t) || normSub == t);
                        if (!strong && matched.Count == 0 && !pubMatch) continue;
                        string disp = dispRoot + sub;
                        if (!seen.Add("reg:" + disp.ToLowerInvariant())) continue;
                        bool shared = !strong;
                        items.Add(new LeftoverItem
                        {
                            Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryKey, Display = disp,
                            Detail = shared ? Loc.T("chave do fabricante") : Loc.T("chave do programa"),
                            Warning = shared ? Loc.T("Pode conter configurações de outros programas do mesmo fabricante") : "",
                            Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = "SOFTWARE\\" + sub }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- chaves aninhadas SOFTWARE\<Fabricante>\<Programa> ---
        foreach (var (hive, view, dispRoot) in swRoots)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var sw = bk.OpenSubKey("SOFTWARE");
                if (sw == null) continue;
                foreach (string pub in sw.GetSubKeyNames())
                {
                    try
                    {
                        if (ProtectedSoftwareKeys.Contains(TextUtil.Norm(pub))) continue;
                        using var pk = sw.OpenSubKey(pub);
                        if (pk == null) continue;
                        foreach (string sub in pk.GetSubKeyNames())
                        {
                            try
                            {
                                string normSub = TextUtil.Norm(sub);
                                var words = SplitWords(sub);
                                var matched = nameTokens.Where(t => normSub == t || words.Contains(t)).ToList();
                                bool strong = matched.Any(t => !pubTokens.Contains(t));
                                if (!strong) continue; // aninhado so entra com casamento forte do programa
                                string disp = dispRoot + pub + "\\" + sub;
                                if (!seen.Add("reg:" + disp.ToLowerInvariant())) continue;
                                items.Add(new LeftoverItem
                                {
                                    Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryKey, Display = disp,
                                    Detail = Loc.T("chave do programa"),
                                    Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = "SOFTWARE\\" + pub + "\\" + sub }
                                });
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- App Paths (caminho do executavel registrado no Windows) ---
        var appPathsRoots = new (RegistryHive hive, RegistryView view, string disp)[] {
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"),
        };
        string normLoc2 = TextUtil.Norm(installLoc);
        foreach (var (hive, view, dispRoot) in appPathsRoots)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var ap = bk.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths");
                if (ap == null) continue;
                foreach (string sub in ap.GetSubKeyNames())
                {
                    try
                    {
                        using var k = ap.OpenSubKey(sub);
                        string data = k?.GetValue("") as string ?? "";
                        string nd = TextUtil.Norm(data);
                        bool inLoc = normLoc2.Length > 5 && nd.Contains(normLoc2);
                        string bareExe = TextUtil.Norm(Path.GetFileNameWithoutExtension(sub));
                        bool nameMatch = nameTokens.Any(t => bareExe == t || SplitWords(sub).Contains(t));
                        if (!inLoc && !nameMatch) continue;
                        string disp = dispRoot + sub;
                        if (!seen.Add("reg:" + disp.ToLowerInvariant())) continue;
                        items.Add(new LeftoverItem
                        {
                            Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryKey, Display = disp,
                            Detail = Loc.T("chave do programa") + (data.Length > 0 ? " · " + data : ""),
                            Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + sub }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- Run / RunOnce ---
        var runKeys = new (RegistryHive hive, RegistryView view, string sub, string disp)[] {
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\Software\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKLM\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        };
        string normLoc = TextUtil.Norm(installLoc);
        foreach (var (hive, view, sub, disp) in runKeys)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var rk = bk.OpenSubKey(sub);
                if (rk == null) continue;
                foreach (string vn in rk.GetValueNames())
                {
                    try
                    {
                        string data = rk.GetValue(vn) as string ?? "";
                        if (data.Length == 0) continue;
                        string nd = TextUtil.Norm(data);
                        bool inLoc = normLoc.Length > 5 && nd.Contains(normLoc);
                        var wordsData = SplitWords(data);
                        var fileTokens = SplitWords(Path.GetFileName(data.Replace("\"", "").Split(' ')[0]));
                        bool nameMatch = nameTokens.Any(t => fileTokens.Contains(t) || wordsData.Contains(t)) && (nd.Contains(".exe") || nd.Contains(".cmd") || nd.Contains(".bat") || nd.Contains(".vbs") || nd.Contains(".ps1") || nd.Contains("\\"));
                        if (nd.Contains("\\windows\\system32\\") && !inLoc) continue;
                        if (!inLoc && !nameMatch) continue;
                        string dkey = disp + "\\" + vn;
                        if (!seen.Add("reg:" + dkey.ToLowerInvariant())) continue;
                        items.Add(new LeftoverItem
                        {
                            Category = Loc.T(CatStartup), Order = 5, Kind = LeftoverKind.RegistryValue, Display = disp + " → " + vn,
                            Detail = Loc.T("valor de inicialização:") + " " + data,
                            Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = sub, ValueName = vn }
                        });
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    // ============ SERVICOS ============
    private static void ScanServices(List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens, List<string> pubTokens, string installLoc)
    {
        string normLoc = TextUtil.Norm(installLoc);
        try
        {
            using var bk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var svcs = bk.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (svcs == null) return;
            foreach (string sub in svcs.GetSubKeyNames())
            {
                try
                {
                    using var k = svcs.OpenSubKey(sub);
                    if (k == null) continue;
                    object? typeObj = k.GetValue("Type");
                    int type = typeObj is int ti ? ti : 0;
                    if ((type & 0x30) == 0) continue; // ignora drivers
                    string img = k.GetValue("ImagePath") as string ?? "";
                    if (img.Length == 0) continue;
                    string imgExp = Environment.ExpandEnvironmentVariables(img).Trim('"');
                    string nImg = TextUtil.Norm(imgExp);
                    if (nImg.Contains("\\windows\\")) continue;
                    bool inLoc = normLoc.Length > 5 && (nImg.StartsWith(normLoc + "\\") || nImg == normLoc);
                    var svcWords = SplitWords(sub);
                    var matched = nameTokens.Where(t => svcWords.Contains(t) || TextUtil.Norm(sub).Contains(t)).ToList();
                    bool strong = inLoc || matched.Any(t => !pubTokens.Contains(t));
                    var imgFile = "";
                    try { imgFile = Path.GetFileName(imgExp.Split(' ')[0].Trim('"')); } catch { }
                    bool pubMatch = pubTokens.Any(t => svcWords.Contains(t) || SplitWords(imgFile).Contains(t));
                    if (!strong && matched.Count == 0 && !pubMatch) continue;
                    bool shared = !strong;
                    string disp = sub + "  —  " + img;
                    if (!seen.Add("svc:" + sub.ToLowerInvariant())) continue;
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatServices), Order = 3, Kind = LeftoverKind.Service, Display = disp,
                        Detail = Loc.T("serviço") + (shared ? " " + Loc.T("(fabricante)") : ""),
                        Warning = shared ? Loc.T("Serviço pode ser compartilhado com outros programas do fabricante") : "",
                        Payload = sub
                    });
                }
                catch { }
            }
        }
        catch (Exception ex) { Logger.Log("services scan: " + ex.Message); }
    }

    // ============ TAREFAS AGENDADAS ============
    private static void ScanTasks(List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens, List<string> pubTokens, string installLoc)
    {
        string tasksDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "Tasks");
        if (!Directory.Exists(tasksDir)) return;
        string normLoc = TextUtil.Norm(installLoc);
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(tasksDir, "*", SearchOption.AllDirectories); } catch { return; }
        foreach (string f in files)
        {
            try
            {
                string rel = Path.GetRelativePath(tasksDir, f);
                if (rel.StartsWith("Microsoft\\", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("Microsoft" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                var fi = new FileInfo(f);
                if (fi.Length > 2 * 1024 * 1024) continue;
                string txt;
                try { txt = File.ReadAllText(f); } catch { continue; }
                string nTxt = TextUtil.Norm(txt);
                bool inLoc = normLoc.Length > 5 && nTxt.Contains(normLoc);
                // comando/executavel
                string cmds = "";
                foreach (Match m in Regex.Matches(txt, @"<(Command|Arguments)>(.*?)</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)) cmds += " " + m.Groups[2].Value;
                string nCmd = TextUtil.Norm(cmds);
                var tokensIn = nameTokens.Where(t => nCmd.Contains(t)).ToList();
                bool strong = inLoc || tokensIn.Any(t => !pubTokens.Contains(t));
                bool pubMatch = pubTokens.Any(t => SplitWords(nCmd.Replace(".exe", " ")).Contains(t));
                if (!strong && tokensIn.Count == 0 && !pubMatch) continue;
                string taskName = "\\" + rel.Replace(Path.DirectorySeparatorChar, '\\');
                if (!seen.Add("task:" + taskName.ToLowerInvariant())) continue;
                bool shared = !strong;
                items.Add(new LeftoverItem
                {
                    Category = Loc.T(CatTasks), Order = 4, Kind = LeftoverKind.ScheduledTask, Display = taskName,
                    Detail = Loc.T("tarefa agendada") + (shared ? " " + Loc.T("(fabricante)") : ""),
                    Warning = shared ? Loc.T("Tarefa pode pertencer a outro programa do mesmo fabricante") : "",
                    Payload = taskName
                });
            }
            catch { }
        }
    }

    // ============ ATALHOS (inicializacao, area de trabalho e menu iniciar) ============
    private static void ScanStartup(List<LeftoverItem> items, HashSet<string> seen, List<string> nameTokens, List<string> pubTokens)
    {
        var dirs = new List<(string Path, bool Recursive, string Detail)>();
        void AddDir(Environment.SpecialFolder folder, bool recursive, string detail)
        {
            try { var s = Environment.GetFolderPath(folder); if (!string.IsNullOrWhiteSpace(s)) dirs.Add((s, recursive, detail)); } catch { }
        }
        AddDir(Environment.SpecialFolder.Startup, false, "atalho de inicialização");
        AddDir(Environment.SpecialFolder.CommonStartup, false, "atalho de inicialização");
        AddDir(Environment.SpecialFolder.DesktopDirectory, false, "atalho na Área de Trabalho");
        AddDir(Environment.SpecialFolder.CommonDesktopDirectory, false, "atalho na Área de Trabalho");
        AddDir(Environment.SpecialFolder.Programs, true, "atalho no Menu Iniciar");
        AddDir(Environment.SpecialFolder.CommonPrograms, true, "atalho no Menu Iniciar");

        foreach (var (d, recursive, detail) in dirs.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(d)) continue;
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(d, "*.lnk", option).Concat(Directory.EnumerateFiles(d, "*.url", option)).ToList(); } catch { continue; }
            foreach (string f in files)
            {
                try
                {
                    string nm = Path.GetFileNameWithoutExtension(f);
                    string norm = TextUtil.Norm(nm);
                    var matched = nameTokens.Where(t => norm.Contains(t)).ToList();
                    bool strong = matched.Any(t => !pubTokens.Contains(t));
                    bool pubMatch = pubTokens.Any(t => SplitWords(nm).Contains(t));
                    if (!strong && matched.Count == 0 && !pubMatch) continue;
                    string full = Path.GetFullPath(f);
                    if (!seen.Add("path:" + full.ToLowerInvariant())) continue;
                    long size = 0; try { size = new FileInfo(full).Length; } catch { }
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatStartup), Order = 5, Kind = LeftoverKind.Shortcut, Display = full,
                        Detail = Loc.T(detail), SizeBytes = size,
                        Warning = strong ? "" : Loc.T("Atalho pode ser de outro programa do mesmo fabricante"),
                        Payload = full
                    });
                }
                catch { }
            }
        }
    }

    private static string GetShortcutTarget(string lnkPath)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return "";
            dynamic shell = Activator.CreateInstance(t);
            dynamic sc = shell.CreateShortcut(lnkPath);
            string target = sc.TargetPath as string ?? "";
            System.Runtime.InteropServices.Marshal.ReleaseComObject(sc);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            return target;
        }
        catch { return ""; }
    }}
