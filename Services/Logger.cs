using System.IO;
using System.Text;

namespace LimpaApp.Services;

public static class Logger
{
    public static readonly string RootDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "LimpaApp");
    public static readonly string LogDir = Path.Combine(RootDir, "logs");
    public static readonly string QuarantineDir = Path.Combine(RootDir, "Quarantine");

    private static readonly object Sync = new();
    private static string? _currentFile;

    public static string? CurrentFile => _currentFile;

    public static void StartSession(string tag)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            _currentFile = Path.Combine(LogDir, $"limpaapp-{DateTime.Now:yyyyMMdd-HHmmss}-{tag}.log");
            var v = typeof(Logger).Assembly.GetName().Version ?? new Version(0, 0, 0);
            Log($"===== LimpaApp {v.Major}.{v.Minor}.{Math.Max(v.Build, 0)} | sessao '{tag}' | usuario={Environment.UserName} | admin={IsAdmin()} =====");
        }
        catch { }
    }

    public static bool IsAdmin()
    {
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public static void Log(string msg)
    {
        try
        {
            string line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
            lock (Sync)
            {
                if (_currentFile == null)
                {
                    Directory.CreateDirectory(LogDir);
                    _currentFile = Path.Combine(LogDir, $"limpaapp-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                }
                File.AppendAllText(_currentFile, line + "\r\n", new UTF8Encoding(false));
            }
        }
        catch { }
    }
}
