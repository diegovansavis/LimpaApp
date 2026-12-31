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
    private static string? _lastMessage;

    public static string? CurrentFile => _currentFile;

    public static void StartSession(string tag)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            _currentFile = Path.Combine(LogDir, $"limpaapp-{DateTime.Now:yyyyMMdd-HHmmss}-{tag}.log");
            // Log só de erros: abrir o programa não escreve nada.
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
            lock (Sync)
            {
                if (string.Equals(_lastMessage, msg, StringComparison.Ordinal)) return;
                _lastMessage = msg;
                string line = $"{DateTime.Now:HH:mm:ss.fff} {msg}";
                if (_currentFile == null)
                {
                    Directory.CreateDirectory(LogDir);
                    _currentFile = Path.Combine(LogDir, $"limpaapp-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                }
                try
                {
                    var info = new FileInfo(_currentFile);
                    if (info.Exists && info.Length > 1024 * 1024)
                        File.WriteAllText(_currentFile, "", new UTF8Encoding(false));
                }
                catch { }
                File.AppendAllText(_currentFile, line + "\r\n", new UTF8Encoding(false));
            }
        }
        catch { }
    }
}
