using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using LimpaApp.Services;
using Microsoft.Win32;

namespace LimpaApp.Models;

public class AppInfo : INotifyPropertyChanged
{
    public string Name { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string Version { get; set; } = "";
    public string InstallDate { get; set; } = "";
    private long _sizeBytes;
    public long SizeBytes
    {
        get => _sizeBytes;
        set { if (_sizeBytes != value) { _sizeBytes = value; OnPropertyChanged(); OnPropertyChanged(nameof(SizeText)); } }
    }
    public string InstallLocation { get; set; } = "";
    public string UninstallString { get; set; } = "";
    public string QuietUninstallString { get; set; } = "";
    public string DisplayIcon { get; set; } = "";
    public bool IsMsi { get; set; }
    public string ProductCode { get; set; } = "";

    public RegistryHive Hive { get; set; } = RegistryHive.LocalMachine;
    public RegistryView View { get; set; } = RegistryView.Registry64;
    public string KeyName { get; set; } = "";

    public const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\";

    public string KeyPathForApi => UninstallSubKey + KeyName;

    public string KeyPathDisplay
    {
        get
        {
            string root = Hive == RegistryHive.LocalMachine ? "HKLM\\" : "HKCU\\";
            string mid = View == RegistryView.Registry32 ? @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" : UninstallSubKey;
            return root + mid + KeyName;
        }
    }

    public string ScopeText
    {
        get
        {
            if (Hive == RegistryHive.CurrentUser) return Loc.T("Somente este usuário");
            return View == RegistryView.Registry32 ? Loc.T("Todos os usuários · 32 bits") : Loc.T("Todos os usuários");
        }
    }

    public bool IsUserScope => Hive == RegistryHive.CurrentUser;

    public ImageSource? IconImage
    {
        get => _icon;
        set { _icon = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasIconImage)); }
    }
    private ImageSource? _icon;
    public bool HasIconImage => _icon != null;

    public string Initials
    {
        get
        {
            var words = Name.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return "?";
            if (words.Length == 1) return words[0].Substring(0, 1).ToUpperInvariant();
            return (words[0][0].ToString() + words[1][0].ToString()).ToUpperInvariant();
        }
    }

    private SolidColorBrush? _tile;
    public SolidColorBrush TileBrush => _tile ??= MakeTileBrush(Name);

    private static readonly (byte r, byte g, byte b)[] TilePalette =
    {
        (16, 185, 129), (59, 130, 246), (139, 92, 246), (236, 72, 153),
        (245, 158, 11), (20, 184, 166), (99, 102, 241), (239, 68, 68),
        (34, 197, 94), (14, 165, 233), (168, 85, 247), (249, 115, 22)
    };

    private static SolidColorBrush MakeTileBrush(string name)
    {
        uint h = 2166136261;
        unchecked
        {
            foreach (char c in name) h = (h ^ c) * 16777619;
        }
        var (r, g, b) = TilePalette[(int)(h % (uint)TilePalette.Length)];
        var br = new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, (byte)(r * 0.42), (byte)(g * 0.42), (byte)(b * 0.42)));
        br.Freeze();
        return br;
    }

    private SolidColorBrush? _tileInk;
    public SolidColorBrush TileInk => _tileInk ??= MakeInkBrush(Name);

    private static SolidColorBrush MakeInkBrush(string name)
    {
        uint h = 2166136261;
        unchecked
        {
            foreach (char c in name) h = (h ^ c) * 16777619;
        }
        var (r, g, b) = TilePalette[(int)(h % (uint)TilePalette.Length)];
        var br = new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, (byte)Math.Min(255, r * 0.75 + 60), (byte)Math.Min(255, g * 0.75 + 60), (byte)Math.Min(255, b * 0.75 + 60)));
        br.Freeze();
        return br;
    }

    public string SizeText => SizeBytes > 0 ? Fmt.Bytes(SizeBytes) : "—";

    public string InstallDateText
    {
        get
        {
            if (InstallDate.Length == 8 && DateTime.TryParseExact(InstallDate, "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var dt))
                return dt.ToString("dd/MM/yyyy");
            return "—";
        }
    }

    public string MetaLine
    {
        get
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(Publisher)) parts.Add(Publisher.Trim());
            if (!string.IsNullOrWhiteSpace(Version)) parts.Add("v" + Version.Trim());
            return string.Join("  ·  ", parts);
        }
    }

    public bool CanUninstall => !string.IsNullOrWhiteSpace(UninstallString) || !string.IsNullOrWhiteSpace(QuietUninstallString) || (IsMsi && !string.IsNullOrWhiteSpace(ProductCode));

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

public static class Fmt
{
    private static readonly System.Globalization.CultureInfo Culture = Loc.Lang switch
    {
        "pt" => System.Globalization.CultureInfo.GetCultureInfo("pt-BR"),
        "es" => System.Globalization.CultureInfo.GetCultureInfo("es-ES"),
        _ => System.Globalization.CultureInfo.GetCultureInfo("en-US")
    };

    public static string Bytes(long b)
    {
        if (b <= 0) return "0 B";
        string[] u = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        string n = i == 0 || v >= 100 ? v.ToString("0", Culture) : v >= 10 ? v.ToString("0.0", Culture) : v.ToString("0.00", Culture);
        return $"{n} {u[i]}";
    }
}
