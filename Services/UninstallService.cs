using System.ComponentModel;
using System.Diagnostics;
using LimpaApp.Models;

namespace LimpaApp.Services;

public class UninstallPlan
{
    public string Exe { get; set; } = "";
    public string Args { get; set; } = "";
    public bool Silent { get; set; }
}

public static class UninstallService
{
    public static UninstallPlan? BuildPlan(AppInfo app, bool silent)
    {
        try
        {
            if (app.IsMsi && !string.IsNullOrWhiteSpace(app.ProductCode))
            {
                if (silent)
                    return new UninstallPlan { Exe = ShellUtil.SystemExe("msiexec.exe"), Args = $"/x {app.ProductCode} /qn /norestart", Silent = true };
                return new UninstallPlan { Exe = ShellUtil.SystemExe("msiexec.exe"), Args = $"/x {app.ProductCode}", Silent = false };
            }

            string cmd = silent && !string.IsNullOrWhiteSpace(app.QuietUninstallString) ? app.QuietUninstallString : app.UninstallString;
            if (string.IsNullOrWhiteSpace(cmd)) cmd = app.QuietUninstallString;
            if (string.IsNullOrWhiteSpace(cmd)) return null;

            if (cmd.Contains("msiexec", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(app.ProductCode))
            {
                string msiArgs = silent ? $"/x {app.ProductCode} /qn /norestart" : $"/x {app.ProductCode}";
                return new UninstallPlan { Exe = ShellUtil.SystemExe("msiexec.exe"), Args = msiArgs, Silent = silent };
            }

            var (exe, args) = ShellUtil.SplitCommand(cmd);
            bool looksSilent = silent && !string.IsNullOrWhiteSpace(app.QuietUninstallString);
            return new UninstallPlan { Exe = exe, Args = args, Silent = looksSilent };
        }
        catch (Exception ex)
        {
            Logger.Log("BuildPlan erro: " + ex.Message);
            return null;
        }
    }

    public static async Task<int> RunUninstallerAsync(AppInfo app, bool silent, Action<string> status, CancellationToken ct = default)
    {
        var plan = BuildPlan(app, silent);
        if (plan == null || string.IsNullOrWhiteSpace(plan.Exe))
        {
            Logger.Log($"[{app.Name}] sem comando de desinstalacao");
            return -3;
        }
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = plan.Exe,
                Arguments = plan.Args,
                UseShellExecute = false,
                CreateNoWindow = silent && plan.Silent
            };
            using var p = Process.Start(psi);
            if (p == null) return -1;
            try
            {
                await p.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return -4;
            }
            if (p.ExitCode != 0) Logger.Log($"[{app.Name}] desinstalador finalizou com codigo {p.ExitCode}");
            return p.ExitCode;
        }
        catch (Exception ex)
        {
            Logger.Log($"[{app.Name}] erro ao executar desinstalador: {ex.Message}");
            status("Falha ao iniciar o desinstalador: " + ex.Message);
            return -1;
        }
    }

    private static readonly HashSet<string> CriticalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "svchost", "lsass", "csrss", "winlogon", "services", "smss", "wininit", "dwm", "sihost",
        "taskhostw", "runtimebroker", "startmenuexperiencehost", "shellexperiencehost", "searchhost",
        "system", "registry", "memcompression", "fontdrvhost", "ctfmon", "limpaapp", "conhost", "cmd", "powershell", "pwsh"
    };

    public static int KillRelatedProcesses(AppInfo app)
    {
        int killed = 0;
        var nameTokens = TextUtil.NameTokens(app.Name);
        var pubTokens = TextUtil.PublisherTokens(app.Publisher);
        string compactName = new string(TextUtil.Norm(app.Name).Where(char.IsLetterOrDigit).ToArray());
        string loc = ProgramScanner.CleanPath(app.InstallLocation).ToLowerInvariant();
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                string pname = p.ProcessName;
                if (CriticalProcesses.Contains(pname)) continue;
                string? path = null;
                try { path = p.MainModule?.FileName; } catch { }
                bool related = false;
                if (!string.IsNullOrEmpty(path) && loc.Length > 5 && path.ToLowerInvariant().StartsWith(loc)) related = true;
                else
                {
                    string pn = TextUtil.Norm(pname);
                    string compactProc = new string(pn.Where(char.IsLetterOrDigit).ToArray());
                    if (compactProc == compactName) related = true;
                    else
                        foreach (var t in nameTokens)
                            // Token so do fabricante nao encerra processo
                            // de outro programa do mesmo fabricante.
                            if (t.Length >= 4 && !pubTokens.Contains(t) && pn.Contains(t)) { related = true; break; }
                }
                if (!related) continue;
                try { p.Kill(true); killed++; } catch { }
            }
            catch { }
            finally { p.Dispose(); }
        }
        if (killed > 0) Thread.Sleep(1200);
        return killed;
    }
}
