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

    // Identidade do programa desinstalado. A causa do erro do VelozBrowser
    // era tratar todo token igual ao fabricante como "de outro programa":
    // quando fabricante e programa têm o mesmo nome (VelozBrowser /
    // VelozBrowser, Discord / Discord Inc.), a pasta de dados do próprio
    // programa era ignorada e as abas/sessão voltavam ao reinstalar.
    // Agora o casamento exato com nome/executável/pasta de instalação vale
    // mesmo com fabricante igual, e pasta só do fabricante (ex.: Google,
    // Mozilla, .anaconda) continua nunca sendo removida inteira: dentro
    // dela só entra a subpasta do próprio programa (Google\Chrome).
    private sealed class Identity
    {
        public List<string> NameTokens = new();
        public List<string> PubTokens = new();
        public HashSet<string> Exact = new(StringComparer.OrdinalIgnoreCase);
        public string CompactPublisher = "";
    }

    private static string Compact(string? s)
    {
        string n = TextUtil.Norm(s);
        var chars = n.Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static bool IsGuidCompact(string c) =>
        c.Length == 32 && c.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static readonly HashSet<string> GenericExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "unins000", "unins001", "uninstall", "uninstaller", "setup", "install", "installer",
        "update", "updater", "launcher", "helper", "service", "crashpad_handler", "notification_helper"
    };

    private static void AddExact(Identity id, string? value)
    {
        string c = Compact(value);
        if (c.Length >= 4 && !IsGuidCompact(c) && !GenericExeNames.Contains(c)) id.Exact.Add(c);
    }

    private static string ExeBaseName(string? command)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(command)) return "";
            string s = Environment.ExpandEnvironmentVariables(command.Trim());
            int exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exe >= 0) s = s[..(exe + 4)];
            else s = s.Split(',')[0];
            s = s.Trim().Trim('"');
            return Path.GetFileNameWithoutExtension(s);
        }
        catch { return ""; }
    }

    private static Identity BuildIdentity(AppInfo app, string installLoc)
    {
        var id = new Identity
        {
            NameTokens = TextUtil.NameTokens(app.Name),
            PubTokens = TextUtil.PublisherTokens(app.Publisher),
            CompactPublisher = Compact(app.Publisher)
        };
        AddExact(id, app.Name);
        AddExact(id, string.Join("", id.NameTokens));
        AddExact(id, string.Join("", TextUtil.FolderTokens(app.Name)));
        if (!string.IsNullOrWhiteSpace(installLoc))
            AddExact(id, Path.GetFileName(installLoc.TrimEnd('\\')));
        string key = Regex.Replace(app.KeyName ?? "", @"_is\d+$", "", RegexOptions.IgnoreCase);
        AddExact(id, key);
        AddExact(id, ExeBaseName(app.DisplayIcon));
        AddExact(id, ExeBaseName(app.UninstallString));
        AddExact(id, ExeBaseName(app.QuietUninstallString));
        return id;
    }

    private static string[] SplitWords(string s) =>
        TextUtil.Norm(s).Split(new[] { ' ', '-', '_', '.', ',', '(', ')', '[', ']', '&', '+' },
            StringSplitOptions.RemoveEmptyEntries);

    private static readonly HashSet<string> AllowedSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "data", "cache", "config", "settings", "profile", "userdata", "browser",
        "desktop", "app", "application", "stable", "html", "htm", "url", "protocol"
    };

    /// <summary>
    /// True somente se o nome da pasta/chave/atalho é do próprio programa:
    /// casamento exato com nome, executável, pasta de instalação ou chave
    /// de desinstalação (vale mesmo se o fabricante tiver o mesmo nome),
    /// sufixo conhecido de dados (VelozBrowser-data) ou token do nome que
    /// não seja só do fabricante. Dentro da pasta do fabricante
    /// (nestedUnderPublisher), token compartilhado também vale, porque o
    /// contexto fabricante+programa identifica a subpasta certa.
    /// </summary>
    private static bool IsAppCandidate(string? candidate, Identity id, bool nestedUnderPublisher = false)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        string bare = TextUtil.Norm(candidate).Trim().TrimStart('.');
        string compact = Compact(candidate);
        if (compact.Length < 3) return false;
        if (compact is "microsoft" or "windows" or "limpaapp") return false;
        if (id.Exact.Contains(compact)) return true;
        foreach (string e in id.Exact)
        {
            if (compact.Length <= e.Length || !compact.StartsWith(e, StringComparison.OrdinalIgnoreCase)) continue;
            string suffix = compact[e.Length..];
            if (AllowedSuffixes.Contains(suffix) || suffix.All(char.IsDigit)) return true;
        }
        var words = SplitWords(candidate);
        var matched = id.NameTokens
            .Where(t => words.Contains(t) || (t.Length >= 5 && compact.Contains(t)))
            .ToList();
        if (matched.Any(t => !id.PubTokens.Contains(t))) return true;
        if (nestedUnderPublisher && matched.Count > 0) return true;
        return false;
    }

    private static bool IsPublisherContainer(string? candidate, Identity id)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        string compact = Compact(candidate);
        if (compact == "microsoft") return true;
        if (id.CompactPublisher.Length >= 4 &&
            (compact == id.CompactPublisher ||
             compact.StartsWith(id.CompactPublisher, StringComparison.OrdinalIgnoreCase)))
            return true;
        var words = SplitWords(candidate);
        if (id.PubTokens.Any(t => words.Contains(t))) return true;
        if (id.PubTokens.Any(t => t.Length >= 5 && compact.Contains(t))) return true;
        return false;
    }

    public static List<LeftoverItem> Scan(AppInfo app)
    {
        var items = new List<LeftoverItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string installLoc = ProgramScanner.CleanPath(app.InstallLocation);
        var id = BuildIdentity(app, installLoc);

        try { ScanFiles(app, items, seen, id, installLoc); } catch (Exception ex) { Logger.Log("leftovers files: " + ex.Message); }
        try { ScanTemp(items, seen, id); } catch (Exception ex) { Logger.Log("leftovers temp: " + ex.Message); }
        try { ScanRegistry(app, items, seen, id, installLoc); } catch (Exception ex) { Logger.Log("leftovers reg: " + ex.Message); }
        try { ScanServices(items, seen, id, installLoc); } catch (Exception ex) { Logger.Log("leftovers services: " + ex.Message); }
        try { ScanTasks(items, seen, id, installLoc); } catch (Exception ex) { Logger.Log("leftovers tasks: " + ex.Message); }
        try { ScanStartup(items, seen, id, installLoc); } catch (Exception ex) { Logger.Log("leftovers startup: " + ex.Message); }

        return items.OrderBy(i => i.Order).ThenBy(i => i.Display, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        string p = Path.GetFullPath(path).TrimEnd('\\');
        string r = Path.GetFullPath(root).TrimEnd('\\');
        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase) ||
               p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> UserDocumentTrees()
    {
        var list = new List<string>();
        void Add(string? p) { if (!string.IsNullOrWhiteSpace(p)) list.Add(p!); }
        string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(Path.Combine(up, "Downloads"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add(Path.Combine(up, "Documents"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        string pub = Environment.GetEnvironmentVariable("PUBLIC") ?? "";
        if (pub.Length > 0)
        {
            Add(Path.Combine(pub, "Downloads"));
            Add(Path.Combine(pub, "Documents"));
            Add(Path.Combine(pub, "Desktop"));
            Add(Path.Combine(pub, "Pictures"));
            Add(Path.Combine(pub, "Music"));
            Add(Path.Combine(pub, "Videos"));
        }
        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static bool IsProtectedDir(string full)
    {
        try
        {
            string p = Path.GetFullPath(full).TrimEnd('\\');
            string[] comps = p.Split('\\');
            if (comps.Length < 3) return true; // ex: C:\Foo
            // Quarentena e dados do próprio LimpaApp: nunca tocar.
            if (IsUnder(p, Logger.RootDir)) return true;
            if (string.Equals(Path.GetFileName(p), "LimpaApp", StringComparison.OrdinalIgnoreCase) &&
                IsUnder(p, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)))
                return true;
            // Downloads, Documentos e pastas pessoais: nunca apagar.
            foreach (string tree in UserDocumentTrees())
                if (IsUnder(p, tree)) return true;

            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\');
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\');
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\');
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
            string rd = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\');
            string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
            var protectedList = new List<string> { win, pf, pf86, pd, lad, rd, up,
                Path.Combine(pf, "Common Files"), Path.Combine(pf86, "Common Files"),
                Path.Combine(lad, "Programs"), Path.Combine(lad, "Temp"), Path.Combine(lad, "Packages"),
                Path.Combine(lad, "Microsoft"), Path.Combine(rd, "Microsoft"),
                Path.Combine(pd, "Microsoft"), Path.Combine(pd, "Package Cache") };
            foreach (var pr in protectedList)
                if (string.Equals(p, pr, StringComparison.OrdinalIgnoreCase)) return true;
            if (p.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            // Dados de programa dentro de Microsoft\<Programa> podem sair
            // (ex.: Microsoft\Teams), mas as pastas do próprio Windows e
            // de segurança/atualização compartilhada nunca.
            foreach (string msRoot in new[] { Path.Combine(pd, "Microsoft"), Path.Combine(lad, "Microsoft"), Path.Combine(rd, "Microsoft") })
            {
                if (!p.StartsWith(msRoot + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                string first = p[(msRoot.Length + 1)..].Split('\\')[0];
                if (TextUtil.Norm(first) is "windows" or "windows defender" or "edgeupdate" or "crypto" or
                    "protect" or "credentials" or "vault" or "network" or "diagnosis" or "search" or
                    "speech" or "input" or "fontcache" or "systemcertificates" or "dfrg")
                    return true;
            }
            if (p.StartsWith(lad + "\\Temp\\", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        catch { return true; }
    }

    /// <summary>Última trava antes de mover para a quarentena.</summary>
    public static bool IsSafeToMove(string fullPath, LeftoverKind kind)
    {
        try
        {
            string full = Path.GetFullPath(fullPath).TrimEnd('\\');
            if (full.Length <= 3) return false;
            if (IsUnder(full, Logger.RootDir)) return false; // quarentena intacta
            if (kind == LeftoverKind.Shortcut)
            {
                string ext = Path.GetExtension(full);
                if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".url", StringComparison.OrdinalIgnoreCase)) return false;
                // Atalho na Área de Trabalho pode sair; arquivo em
                // Downloads/Documentos nunca.
                if (IsUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)) ||
                    IsUnder(full, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)))
                    return true;
                foreach (string tree in UserDocumentTrees())
                {
                    if (tree.EndsWith("Desktop", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IsUnder(full, tree)) return false;
                }
                return true;
            }
            foreach (string tree in UserDocumentTrees())
                if (IsUnder(full, tree)) return false;
            // Temporários e pasta do Menu Iniciar são sobras legítimas,
            // mesmo ficando sob pastas protegidas mais amplas.
            string temp = Path.GetTempPath().TrimEnd('\\');
            string winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
            if ((IsUnder(full, temp) && !string.Equals(full, temp, StringComparison.OrdinalIgnoreCase)) ||
                (IsUnder(full, winTemp) && !string.Equals(full, winTemp, StringComparison.OrdinalIgnoreCase)))
                return true;
            foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                string root = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(root) && IsUnder(full, root) &&
                    !string.Equals(full, root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return !IsProtectedDir(full);
        }
        catch { return false; }
    }

    // ============ ARQUIVOS E PASTAS ============
    private static void ScanFiles(AppInfo app, List<LeftoverItem> items, HashSet<string> seen, Identity id, string installLoc)
    {
        bool AlreadyCovered(string full) =>
            items.Any(i => i.Kind == LeftoverKind.Folder && i.Payload is string p &&
                (string.Equals(p, full, StringComparison.OrdinalIgnoreCase) ||
                 full.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)));

        void TryAddDir(string dir, string detailKind)
        {
            try
            {
                string full = Path.GetFullPath(dir).TrimEnd('\\');
                if (!Directory.Exists(full)) return;
                if (IsProtectedDir(full)) return;
                if (AlreadyCovered(full)) return;
                if (!seen.Add("path:" + full.ToLowerInvariant())) return;
                // Pasta-mãe do programa (ex.: Google\Chrome) substitui a
                // pasta de instalação já listada dentro dela.
                items.RemoveAll(i => i.Kind == LeftoverKind.Folder && i.Payload is string p &&
                    p.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase));
                long size = ProgramScanner.ComputeFolderSize(full);
                items.Add(new LeftoverItem
                {
                    Category = Loc.T(CatFiles), Order = 0, Kind = LeftoverKind.Folder,
                    Display = full,
                    Detail = Loc.T(detailKind) + " · " + (size > 0 ? Fmt.Bytes(size) : Loc.T("tamanho n/d")),
                    SizeBytes = size,
                    Payload = full
                });
            }
            catch { }
        }

        void TryAddFile(string file, string detailKind)
        {
            try
            {
                string full = Path.GetFullPath(file);
                if (!File.Exists(full)) return;
                if (!IsSafeToMove(full, LeftoverKind.File)) return;
                if (AlreadyCovered(full)) return;
                if (!seen.Add("path:" + full.ToLowerInvariant())) return;
                long size = 0; try { size = new FileInfo(full).Length; } catch { }
                items.Add(new LeftoverItem
                {
                    Category = Loc.T(CatFiles), Order = 0, Kind = LeftoverKind.File, Display = full,
                    Detail = Loc.T(detailKind) + " · " + Fmt.Bytes(size), SizeBytes = size,
                    Payload = full
                });
            }
            catch { }
        }

        // 1. pasta de instalação informada no registro
        if (installLoc.Length > 3 && Directory.Exists(installLoc)) TryAddDir(installLoc, "pasta");

        // 2. dados e instalação nas pastas comuns do Windows:
        // LocalAppData, Roaming, LocalLow e ProgramData guardam sessão,
        // abas, cache e configurações que fazem o programa "lembrar" tudo
        // ao reinstalar; Programs/Program Files guardam a instalação.
        string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new List<(string Path, bool HomeStrict, string Detail)>();
        void AddRoot(string? r, string detail, bool homeStrict = false)
        {
            if (!string.IsNullOrWhiteSpace(r)) roots.Add((r!, homeStrict, detail));
        }
        AddRoot(lad, "dados do programa");
        AddRoot(Path.Combine(lad, "Programs"), "pasta");
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dados do programa");
        AddRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"), "dados do programa");
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "dados do programa");
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "pasta");
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "pasta");
        AddRoot(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "na pasta do usuário", homeStrict: true);
        AddRoot(Environment.GetEnvironmentVariable("PUBLIC"), "dados do programa");

        foreach (var (root, homeStrict, detail) in roots.DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            List<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root).ToList(); } catch { continue; }
            foreach (string d in dirs)
            {
                try
                {
                    string nm = Path.GetFileName(d);
                    string normDir = TextUtil.Norm(nm).TrimStart('.');
                    if (normDir.Length < 3) continue;
                    if (normDir is "windows" or "windowsapps" or "modifiablewindowsapps" or "temp" or "limpaapp") continue;
                    if (homeStrict && normDir is "appdata" or "desktop" or "documents" or "downloads" or "pictures" or "music" or "videos" or "onedrive" or "saved games" or "searches" or "links" or "favorites" or "contacts" or "3d objects") continue;

                    bool candidate = homeStrict
                        ? IsHomeCandidate(nm, id)
                        : IsAppCandidate(nm, id);
                    if (candidate)
                    {
                        TryAddDir(d, detail);
                        continue;
                    }
                    // Pasta só do fabricante nunca sai inteira (pode guardar
                    // outros programas): procura dentro dela apenas a
                    // subpasta do programa desinstalado.
                    if (homeStrict) continue;
                    if (!IsPublisherContainer(nm, id) && normDir is not ("microsoft" or "common files")) continue;
                    List<string> children;
                    try { children = Directory.EnumerateDirectories(d).ToList(); } catch { continue; }
                    foreach (string child in children)
                    {
                        try
                        {
                            string childName = Path.GetFileName(child);
                            if (TextUtil.Norm(childName) is "windows" or "limpaapp") continue;
                            if (IsAppCandidate(childName, id, nestedUnderPublisher: true))
                                TryAddDir(child, detail);
                        }
                        catch { }
                    }
                }
                catch { }
            }

            // Arquivos de dados soltos na raiz de dados (ex.: programa.json).
            if (!homeStrict && detail == "dados do programa")
            {
                try
                {
                    foreach (string f in Directory.EnumerateFiles(root))
                    {
                        try
                        {
                            string baseName = Path.GetFileNameWithoutExtension(f);
                            if (IsAppCandidate(baseName, id)) TryAddFile(f, "arquivo de dados do programa");
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        // 3. dados de aplicativo empacotado: LocalAppData\Packages\<Nome>_hash
        try
        {
            string packages = Path.Combine(lad, "Packages");
            if (Directory.Exists(packages))
            {
                foreach (string d in Directory.EnumerateDirectories(packages))
                {
                    try
                    {
                        string nm = Path.GetFileName(d);
                        bool hit = nm.Split('_').Any(seg => IsAppCandidate(seg, id));
                        if (hit) TryAddDir(d, "dados do programa");
                    }
                    catch { }
                }
            }
        }
        catch { }

        // 4. arquivos soltos na pasta do usuário (ex.: .qoder.json)
        try
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string f in Directory.EnumerateFiles(home))
            {
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(f);
                    if (IsHomeCandidate(baseName, id)) TryAddFile(f, "arquivo na pasta do usuário");
                }
                catch { }
            }
        }
        catch { }
    }

    private static bool IsHomeCandidate(string candidate, Identity id)
    {
        // Na pasta do usuário o casamento é mais rígido para não pegar
        // pasta/arquivo pessoal que só contém o nome no meio.
        string bare = TextUtil.Norm(candidate).Trim().TrimStart('.');
        if (id.Exact.Contains(Compact(candidate))) return true;
        if (!IsAppCandidate(candidate, id)) return false;
        return id.NameTokens.Any(t => bare == t || bare.StartsWith(t + "-") ||
                                      bare.StartsWith(t + "_") || bare.StartsWith(t + ".") ||
                                      bare.StartsWith(t + " "));
    }

    // ============ TEMPORARIOS ============
    private static void ScanTemp(List<LeftoverItem> items, HashSet<string> seen, Identity id)
    {
        if (id.NameTokens.Count == 0 && id.Exact.Count == 0) return;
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
                    if (!IsAppCandidate(nm, id) && !TextUtil.MatchesAny(nm, id.NameTokens)) continue;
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
                    if (!IsAppCandidate(Path.GetFileNameWithoutExtension(nm), id) && !TextUtil.MatchesAny(nm, id.NameTokens)) continue;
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

    private static void AddRegistryKey(List<LeftoverItem> items, HashSet<string> seen,
        RegistryHive hive, RegistryView view, string subKeyPath, string display, string detail = "chave do programa")
    {
        if (!seen.Add("reg:" + display.ToLowerInvariant())) return;
        items.Add(new LeftoverItem
        {
            Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryKey, Display = display,
            Detail = Loc.T(detail),
            Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = subKeyPath }
        });
    }

    private static void ScanRegistry(AppInfo app, List<LeftoverItem> items, HashSet<string> seen, Identity id, string installLoc)
    {
        var hiveViews = new (RegistryHive hive, RegistryView view)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
            (RegistryHive.CurrentUser, RegistryView.Registry32),
        };

        // --- entrada de desinstalação restante ---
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
                        AddRegistryKey(items, seen, hive, view, AppInfo.UninstallSubKey + sub, disp, "entrada de desinstalação restante");
                    }
                    catch { }
                }
            }
            catch { }
        }

        var swRoots = new (RegistryHive hive, RegistryView view, string display)[] {
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKLM\SOFTWARE\"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKLM\SOFTWARE\WOW6432Node\"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKCU\SOFTWARE\"),
            (RegistryHive.CurrentUser, RegistryView.Registry32, @"HKCU\SOFTWARE\WOW6432Node\"),
        };

        // --- chaves SOFTWARE\<Programa> e SOFTWARE\<Fabricante>\<Programa> ---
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
                        if (normSub == "limpaapp") continue;
                        if (!ProtectedSoftwareKeys.Contains(normSub) && IsAppCandidate(sub, id))
                        {
                            AddRegistryKey(items, seen, hive, view, "SOFTWARE\\" + sub, dispRoot + sub);
                            continue;
                        }
                        // Chave só do fabricante nunca sai inteira: dentro
                        // dela só a subchave do próprio programa.
                        bool publisherContainer = IsPublisherContainer(sub, id) || normSub == "microsoft";
                        if (!publisherContainer && ProtectedSoftwareKeys.Contains(normSub)) continue;
                        using var pk = sw.OpenSubKey(sub);
                        if (pk == null) continue;
                        foreach (string child in pk.GetSubKeyNames())
                        {
                            try
                            {
                                if (TextUtil.Norm(child) is "windows" or "limpaapp") continue;
                                if (IsAppCandidate(child, id, nestedUnderPublisher: publisherContainer))
                                    AddRegistryKey(items, seen, hive, view,
                                        "SOFTWARE\\" + sub + "\\" + child, dispRoot + sub + "\\" + child);
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- Classes\<ProgID> (associação de arquivo/protocolo do programa) ---
        foreach (var (hive, view, dispRoot) in swRoots)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var classes = bk.OpenSubKey(@"SOFTWARE\Classes");
                if (classes == null) continue;
                foreach (string sub in classes.GetSubKeyNames())
                {
                    try
                    {
                        if (!IsAppCandidate(sub, id)) continue;
                        AddRegistryKey(items, seen, hive, view, @"SOFTWARE\Classes\" + sub, dispRoot + "Classes\\" + sub);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- Clients\StartMenuInternet\<Programa> e RegisteredApplications ---
        foreach (var (hive, view, dispRoot) in swRoots)
        {
            try
            {
                using var bk = RegistryKey.OpenBaseKey(hive, view);
                using var clients = bk.OpenSubKey(@"SOFTWARE\Clients\StartMenuInternet");
                if (clients != null)
                {
                    foreach (string sub in clients.GetSubKeyNames())
                    {
                        try
                        {
                            if (!IsAppCandidate(sub, id)) continue;
                            AddRegistryKey(items, seen, hive, view,
                                @"SOFTWARE\Clients\StartMenuInternet\" + sub,
                                dispRoot + @"Clients\StartMenuInternet\" + sub);
                        }
                        catch { }
                    }
                }
                using var regApps = bk.OpenSubKey(@"SOFTWARE\RegisteredApplications");
                if (regApps != null)
                {
                    foreach (string vn in regApps.GetValueNames())
                    {
                        try
                        {
                            if (!IsAppCandidate(vn, id)) continue;
                            string disp = dispRoot + @"RegisteredApplications → " + vn;
                            if (!seen.Add("reg:" + disp.ToLowerInvariant())) continue;
                            items.Add(new LeftoverItem
                            {
                                Category = Loc.T(CatRegistry), Order = 2, Kind = LeftoverKind.RegistryValue,
                                Display = disp, Detail = Loc.T("chave do programa"),
                                Payload = new RegTarget { Hive = hive, View = view, SubKeyPath = @"SOFTWARE\RegisteredApplications", ValueName = vn }
                            });
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        // --- App Paths (caminho do executável registrado no Windows) ---
        var appPathsRoots = new (RegistryHive hive, RegistryView view, string disp)[] {
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\"),
        };
        string normLoc = TextUtil.Norm(installLoc);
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
                        bool inLoc = normLoc.Length > 5 && TextUtil.Norm(data).Contains(normLoc);
                        bool nameMatch = id.Exact.Contains(Compact(Path.GetFileNameWithoutExtension(sub)));
                        if (!inLoc && !nameMatch) continue;
                        AddRegistryKey(items, seen, hive, view,
                            @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + sub, dispRoot + sub);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // --- Run / RunOnce (inicialização) ---
        var runKeys = new (RegistryHive hive, RegistryView view, string sub, string disp)[] {
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\Software\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKLM\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKLM\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        };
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
                        bool exeMatch = id.Exact.Contains(Compact(ExeBaseName(data)));
                        bool nameMatch = IsAppCandidate(vn, id);
                        if (nd.Contains("\\windows\\system32\\") && !inLoc) continue;
                        if (!inLoc && !exeMatch && !nameMatch) continue;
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
    private static void ScanServices(List<LeftoverItem> items, HashSet<string> seen, Identity id, string installLoc)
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
                    if (TextUtil.Norm(sub) == "limpaapp") continue;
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
                    bool strong = inLoc || IsAppCandidate(sub, id) ||
                                  id.Exact.Contains(Compact(ExeBaseName(imgExp)));
                    if (!strong) continue;
                    string disp = sub + "  —  " + img;
                    if (!seen.Add("svc:" + sub.ToLowerInvariant())) continue;
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatServices), Order = 3, Kind = LeftoverKind.Service, Display = disp,
                        Detail = Loc.T("serviço"),
                        Payload = sub
                    });
                }
                catch { }
            }
        }
        catch (Exception ex) { Logger.Log("services scan: " + ex.Message); }
    }

    // ============ TAREFAS AGENDADAS ============
    private static void ScanTasks(List<LeftoverItem> items, HashSet<string> seen, Identity id, string installLoc)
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
                if (rel.StartsWith("Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;
                var fi = new FileInfo(f);
                if (fi.Length > 2 * 1024 * 1024) continue;
                string txt;
                try { txt = File.ReadAllText(f); } catch { continue; }
                string nTxt = TextUtil.Norm(txt);
                bool inLoc = normLoc.Length > 5 && nTxt.Contains(normLoc);
                string cmds = "";
                foreach (Match m in Regex.Matches(txt, @"<(Command|Arguments)>(.*?)</\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)) cmds += " " + m.Groups[2].Value;
                bool exeMatch = id.Exact.Any(e => e.Length >= 4 && TextUtil.Norm(cmds).Contains(e));
                bool nameMatch = rel.Split('\\').Any(seg => IsAppCandidate(seg, id));
                if (!inLoc && !exeMatch && !nameMatch) continue;
                string taskName = "\\" + rel.Replace(Path.DirectorySeparatorChar, '\\');
                if (!seen.Add("task:" + taskName.ToLowerInvariant())) continue;
                items.Add(new LeftoverItem
                {
                    Category = Loc.T(CatTasks), Order = 4, Kind = LeftoverKind.ScheduledTask, Display = taskName,
                    Detail = Loc.T("tarefa agendada"),
                    Payload = taskName
                });
            }
            catch { }
        }
    }

    // ============ ATALHOS E PASTAS DO MENU INICIAR ============
    // Somente atalhos do programa desinstalado, mostrados na tela de
    // revisão para confirmação. Não existe varredura geral de atalhos
    // órfãos (botão cancelado pelo Diego).
    private static void ScanStartup(List<LeftoverItem> items, HashSet<string> seen, Identity id, string installLoc)
    {
        var dirs = new List<(string Path, bool Recursive, string Detail)>();
        void AddDir(string? path, bool recursive, string detail)
        {
            if (!string.IsNullOrWhiteSpace(path)) dirs.Add((path!, recursive, detail));
        }
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.Startup), false, "atalho de inicialização");
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), false, "atalho de inicialização");
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false, "atalho na Área de Trabalho");
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false, "atalho na Área de Trabalho");
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.Programs), true, "atalho no Menu Iniciar");
        AddDir(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true, "atalho no Menu Iniciar");
        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        AddDir(Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"),
            false, "atalho na Barra de Tarefas");
        AddDir(Path.Combine(roaming, "Microsoft", "Internet Explorer", "Quick Launch"),
            false, "atalho na Barra de Tarefas");

        string normLoc = TextUtil.Norm(installLoc);
        foreach (var (d, recursive, detail) in dirs.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(d)) continue;
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(d, "*.lnk", option)
                    .Concat(Directory.EnumerateFiles(d, "*.url", option)).ToList();
            }
            catch { continue; }
            foreach (string f in files)
            {
                try
                {
                    string nm = Path.GetFileNameWithoutExtension(f);
                    bool strong = IsAppCandidate(nm, id);
                    if (!strong && f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    {
                        string target = GetShortcutTarget(f);
                        if (target.Length > 0)
                        {
                            bool inLoc = normLoc.Length > 5 && TextUtil.Norm(target).StartsWith(normLoc + "\\");
                            bool exeMatch = id.Exact.Contains(Compact(Path.GetFileNameWithoutExtension(target)));
                            strong = inLoc || exeMatch;
                        }
                    }
                    if (!strong) continue;
                    string full = Path.GetFullPath(f);
                    if (!IsSafeToMove(full, LeftoverKind.Shortcut)) continue;
                    if (!seen.Add("path:" + full.ToLowerInvariant())) continue;
                    long size = 0; try { size = new FileInfo(full).Length; } catch { }
                    items.Add(new LeftoverItem
                    {
                        Category = Loc.T(CatStartup), Order = 5, Kind = LeftoverKind.Shortcut, Display = full,
                        Detail = Loc.T(detail), SizeBytes = size,
                        Payload = full
                    });
                }
                catch { }
            }
        }

        // Pasta do programa no Menu Iniciar (ex.: Programas\VelozBrowser),
        // incluindo dentro da pasta do fabricante.
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            string root = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            List<string> dirsTop;
            try { dirsTop = Directory.EnumerateDirectories(root).ToList(); } catch { continue; }
            foreach (string d in dirsTop)
            {
                try
                {
                    string nm = Path.GetFileName(d);
                    if (IsAppCandidate(nm, id))
                    {
                        AddStartMenuFolder(items, seen, d);
                        continue;
                    }
                    if (!IsPublisherContainer(nm, id)) continue;
                    foreach (string child in Directory.EnumerateDirectories(d))
                    {
                        try
                        {
                            if (IsAppCandidate(Path.GetFileName(child), id, nestedUnderPublisher: true))
                                AddStartMenuFolder(items, seen, child);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
    }

    private static void AddStartMenuFolder(List<LeftoverItem> items, HashSet<string> seen, string dir)
    {
        try
        {
            string full = Path.GetFullPath(dir).TrimEnd('\\');
            if (!Directory.Exists(full)) return;
            if (!IsSafeToMove(full, LeftoverKind.Folder)) return;
            if (!seen.Add("path:" + full.ToLowerInvariant())) return;
            // Atalhos dentro dela já listados saem junto com a pasta.
            items.RemoveAll(i => i.Payload is string p &&
                p.StartsWith(full + "\\", StringComparison.OrdinalIgnoreCase));
            long size = ProgramScanner.ComputeFolderSize(full);
            items.Add(new LeftoverItem
            {
                Category = Loc.T(CatStartup), Order = 5, Kind = LeftoverKind.Folder, Display = full,
                Detail = Loc.T("pasta no Menu Iniciar") + " · " + (size > 0 ? Fmt.Bytes(size) : Loc.T("tamanho n/d")),
                SizeBytes = size, Payload = full
            });
        }
        catch { }
    }

    private static string GetShortcutTarget(string lnkPath)
    {
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return "";
            dynamic shell = Activator.CreateInstance(t)!;
            dynamic sc = shell.CreateShortcut(lnkPath);
            string target = sc.TargetPath as string ?? "";
            System.Runtime.InteropServices.Marshal.ReleaseComObject(sc);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            return target;
        }
        catch { return ""; }
    }
}
