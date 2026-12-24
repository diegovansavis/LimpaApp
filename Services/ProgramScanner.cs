using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using LimpaApp.Models;
using Microsoft.Win32;

namespace LimpaApp.Services;

public static class ProgramScanner
{
    public static List<AppInfo> Scan()
    {
        var list = new List<AppInfo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ScanHive(RegistryHive.LocalMachine, RegistryView.Registry64, list, seen);
        ScanHive(RegistryHive.LocalMachine, RegistryView.Registry32, list, seen);
        ScanHive(RegistryHive.CurrentUser, RegistryView.Registry64, list, seen);
        ScanHive(RegistryHive.CurrentUser, RegistryView.Registry32, list, seen);
        return list;
    }

    private static void ScanHive(RegistryHive hive, RegistryView view, List<AppInfo> list, HashSet<string> seen)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninst = baseKey.OpenSubKey(AppInfo.UninstallSubKey.TrimEnd('\\'));
            if (uninst == null) return;
            foreach (string subName in uninst.GetSubKeyNames())
            {
                try
                {
                    using var k = uninst.OpenSubKey(subName);
                    if (k == null) continue;
                    var app = ReadEntry(k, hive, view, subName);
                    if (app == null) continue;
                    string key = (app.Name + "|" + app.Version + "|" + app.Publisher).ToLowerInvariant();
                    if (!seen.Add(key)) continue;
                    list.Add(app);
                }
                catch (Exception ex) { Logger.Log($"scan erro subkey {subName}: {ex.Message}"); }
            }
        }
        catch (Exception ex) { Logger.Log($"scan erro hive {hive}/{view}: {ex.Message}"); }
    }

    private static string? Str(RegistryKey k, string name) => k.GetValue(name) as string;

    private static bool DwordIsOne(RegistryKey k, string name)
    {
        var v = k.GetValue(name);
        return v is int i && i == 1;
    }

    private static AppInfo? ReadEntry(RegistryKey k, RegistryHive hive, RegistryView view, string subName)
    {
        string? name = Str(k, "DisplayName");
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim();
        if (DwordIsOne(k, "SystemComponent")) return null;
        string? parentKey = Str(k, "ParentKeyName");
        if (!string.IsNullOrWhiteSpace(parentKey)) return null;
        string? releaseType = Str(k, "ReleaseType");
        if (!string.IsNullOrWhiteSpace(releaseType) &&
            (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) || releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
            return null;
        if (name.StartsWith("Update for ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Security Update", StringComparison.OrdinalIgnoreCase))
            return null;

        string uninstall = (Str(k, "UninstallString") ?? "").Trim();
        string quiet = (Str(k, "QuietUninstallString") ?? "").Trim();
        bool isMsi = DwordIsOne(k, "WindowsInstaller") || uninstall.Contains("msiexec", StringComparison.OrdinalIgnoreCase) || quiet.Contains("msiexec", StringComparison.OrdinalIgnoreCase);
        string productCode = "";
        if (isMsi)
        {
            var m = Regex.Match(uninstall + " " + quiet, @"\{[0-9A-Fa-f\-]{36}\}");
            if (m.Success) productCode = m.Value;
        }
        if (string.IsNullOrWhiteSpace(uninstall) && string.IsNullOrWhiteSpace(quiet) && string.IsNullOrWhiteSpace(productCode))
            return null;

        var app = new AppInfo
        {
            Name = name,
            Publisher = (Str(k, "Publisher") ?? "").Trim(),
            Version = (Str(k, "DisplayVersion") ?? "").Trim(),
            InstallDate = (Str(k, "InstallDate") ?? "").Trim(),
            InstallLocation = CleanPath(Str(k, "InstallLocation")),
            UninstallString = uninstall,
            QuietUninstallString = quiet,
            DisplayIcon = (Str(k, "DisplayIcon") ?? "").Trim(),
            IsMsi = isMsi,
            ProductCode = productCode,
            Hive = hive,
            View = view,
            KeyName = subName
        };

        var sizeObj = k.GetValue("EstimatedSize");
        if (sizeObj is int sz && sz > 0) app.SizeBytes = (long)sz * 1024;
        else if (sizeObj is long szl && szl > 0) app.SizeBytes = szl * 1024;

        return app;
    }

    public static string CleanPath(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return "";
        string s = p.Trim().Trim('"');
        try { s = Environment.ExpandEnvironmentVariables(s); } catch { }
        return s.TrimEnd('\\');
    }

    /// <summary>Calcula o tamanho da pasta de instalacao quando nao ha EstimatedSize.</summary>
    public static long ComputeFolderSize(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return 0;
        try
        {
            string full = Path.GetFullPath(dir);
            if (!Directory.Exists(full)) return 0;
            // nao mede pastas-raiz do sistema
            string? root = Path.GetPathRoot(full)?.TrimEnd('\\');
            if (string.Equals(full.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase)) return 0;
            long total = 0;
            var stack = new Stack<string>();
            stack.Push(full);
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0 };
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(cur, "*", opts))
                    {
                        try { total += new FileInfo(f).Length; } catch { }
                    }
                    foreach (var d in Directory.EnumerateDirectories(cur, "*", opts))
                    {
                        var di = new DirectoryInfo(d);
                        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        stack.Push(d);
                    }
                }
                catch { }
            }
            return total;
        }
        catch { return 0; }
    }
}
