using System.Diagnostics;
using System.Text;

namespace LimpaApp.Services;

public static class ShellUtil
{
    public static (int exit, string output) Run(string exe, string args, int timeoutMs = 120000, bool hidden = true)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
            };
            using var p = Process.Start(psi);
            if (p == null) return (-1, "nao iniciou");
            string outp = p.StandardOutput.ReadToEnd();
            string err = p.StandardError.ReadToEnd();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                return (-2, "timeout: " + outp + err);
            }
            string all = (outp + " " + err).Trim();
            return (p.ExitCode, all);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    public static string SystemExe(string name)
    {
        string sys = Environment.SystemDirectory;
        return Path.Combine(sys, name);
    }

    /// <summary>Quebra uma linha de comando do registro em executavel + argumentos.</summary>
    public static (string exe, string args) SplitCommand(string commandLine)
    {
        commandLine = (commandLine ?? "").Trim();
        if (commandLine.Length == 0) return ("", "");
        if (commandLine.StartsWith('"'))
        {
            int end = commandLine.IndexOf('"', 1);
            if (end > 0)
            {
                string exe = commandLine[1..end];
                string args = commandLine[(end + 1)..].Trim();
                return (ResolveExe(exe), args);
            }
        }
        int sp = commandLine.IndexOf(' ');
        if (sp < 0) return (ResolveExe(commandLine), "");
        return (ResolveExe(commandLine[..sp]), commandLine[(sp + 1)..].Trim());
    }

    private static string ResolveExe(string exe)
    {
        exe = exe.Trim().Trim('"');
        try { exe = Environment.ExpandEnvironmentVariables(exe); } catch { }
        if (File.Exists(exe)) return exe;
        if (!exe.Contains('\\'))
        {
            string inSys = Path.Combine(Environment.SystemDirectory, exe);
            if (File.Exists(inSys)) return inSys;
            string inSys32 = Path.Combine(Environment.SystemDirectory, exe);
        }
        return exe;
    }
}
