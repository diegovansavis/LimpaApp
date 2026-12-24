using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using LimpaApp.Services;

namespace LimpaApp.Models;

public class DriverPack
{
    public string FileName { get; set; } = "";
    public string Category { get; set; } = "";
    public long SizeBytes { get; set; }
    public string SizeText => Fmt.Bytes(SizeBytes);
}

public class DriverLibrary
{
    public string Root { get; set; } = "";
    public string EnginePath { get; set; } = "";
    public string DriversDir { get; set; } = "";
    public List<DriverPack> Packs { get; set; } = new();
    public long TotalBytes => Packs.Sum(p => p.SizeBytes);
    public int PackCount => Packs.Count;
}

public class DriverCategoryInfo
{
    public string Label { get; set; } = "";
    public int Count { get; set; }
    public long SizeBytes { get; set; }
    public string Tooltip => (Count == 1 ? Loc.T("1 pacote") : Loc.F("{0} pacotes", Count)) + " · " + Fmt.Bytes(SizeBytes);
}

public class ProblemDevice
{
    public string Name { get; set; } = "";
    public string PnpClass { get; set; } = "";
    public int ErrorCode { get; set; }
    public string DeviceId { get; set; } = "";
    public string Manufacturer { get; set; } = "";

    private static readonly Dictionary<int, string> ErrorMap = new()
    {
        [1] = "não está configurado corretamente",
        [2] = "não foi possível carregar os drivers",
        [3] = "driver corrompido ou carregando",
        [4] = "o driver pode estar danificado",
        [10] = "não foi possível iniciar o dispositivo",
        [12] = "recursos insuficientes",
        [14] = "requer reinicialização do computador",
        [16] = "recursos parcialmente identificados",
        [18] = "reinstale os drivers",
        [19] = "problema no registro do dispositivo",
        [21] = "removendo o dispositivo",
        [22] = "desativado",
        [24] = "dispositivo ausente ou desconectado",
        [28] = "drivers não instalados",
        [29] = "firmware não carregado",
        [31] = "não foi possível carregar os drivers",
        [32] = "driver de inicialização desabilitado",
        [37] = "falha ao inicializar o driver",
        [39] = "driver corrompido ou incompatível",
        [43] = "dispositivo interrompido por erro no driver",
        [45] = "dispositivo não conectado no momento",
        [52] = "assinatura digital do driver não pôde ser verificada"
    };

    public string ErrorText
    {
        get
        {
            string msg = ErrorMap.TryGetValue(ErrorCode, out var m) ? Loc.T(m) : Loc.T("erro de funcionamento");
            return Loc.F("Código {0}: {1}", ErrorCode, msg);
        }
    }

    public string ClassText => string.IsNullOrWhiteSpace(PnpClass) ? Loc.T("Classe desconhecida") : PnpClass;

    public string MetaLine => string.IsNullOrWhiteSpace(Manufacturer) ? ClassText : $"{ClassText} · {Manufacturer.Trim()}";

    public string IdLine => DeviceId;
}

public class DriverUpdateItem : INotifyPropertyChanged
{
    public string DeviceName { get; set; } = "";
    public string DeviceClass { get; set; } = "";
    public string DeviceStatus { get; set; } = "";
    public string ReasonText { get; set; } = "";

    public string InstalledName { get; set; } = "";
    public string InstalledProvider { get; set; } = "";
    public string InstalledVersion { get; set; } = "";
    public string InstalledDate { get; set; } = "";
    public string InstalledInf { get; set; } = "";

    public string AvailableName { get; set; } = "";
    public string AvailableProvider { get; set; } = "";
    public string AvailableVersion { get; set; } = "";
    public string AvailableDate { get; set; } = "";
    public string AvailableHwid { get; set; } = "";
    public string AvailableInfPath { get; set; } = "";
    public string AvailableInfSection { get; set; } = "";
    public string AvailablePack { get; set; } = "";

    private bool _selected = true;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public bool IsUpdate => !string.IsNullOrWhiteSpace(InstalledVersion) && !string.IsNullOrWhiteSpace(InstalledInf) && !InstalledInf.StartsWith("—", StringComparison.Ordinal);
    public bool HasProblem => DeviceStatus.Contains("problem", StringComparison.OrdinalIgnoreCase) || DeviceStatus.Contains("problema", StringComparison.OrdinalIgnoreCase);
    public string Kind => IsUpdate ? Loc.T("Atualização") : Loc.T("Ausente");
    public string PackName => AvailablePack.Contains('\\') ? AvailablePack[(AvailablePack.LastIndexOf('\\') + 1)..] : AvailablePack;

    public string VersionLine
    {
        get
        {
            string from = string.IsNullOrWhiteSpace(InstalledVersion) ? "—" : InstalledVersion;
            string to = string.IsNullOrWhiteSpace(AvailableVersion) ? "?" : AvailableVersion;
            return IsUpdate ? $"{from}  →  {to}" : to;
        }
    }

    public string DetailLine
    {
        get
        {
            var parts = new List<string>(4);
            if (!string.IsNullOrWhiteSpace(AvailableProvider)) parts.Add(AvailableProvider.Trim());
            if (!string.IsNullOrWhiteSpace(AvailableName) && !string.Equals(AvailableName, DeviceName, StringComparison.OrdinalIgnoreCase)) parts.Add(AvailableName.Trim());
            if (!string.IsNullOrWhiteSpace(PackName)) parts.Add(Loc.T("pacote") + " " + PackName);
            return string.Join("  ·  ", parts);
        }
    }

    public string ClassLine
    {
        get
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(DeviceClass)) parts.Add(DeviceClass.Trim());
            if (!string.IsNullOrWhiteSpace(AvailableDate)) parts.Add(Loc.T("driver de") + " " + AvailableDate);
            if (HasProblem && !string.IsNullOrWhiteSpace(DeviceStatus)) parts.Add(DeviceStatus.Trim());
            return string.Join("  ·  ", parts);
        }
    }

    public Brush KindBrush => IsUpdate ? UpdateBg : MissingBg;
    public Brush KindInk => IsUpdate ? UpdateInk : MissingInk;

    private static readonly Brush UpdateBg = Frozen(0x17, 0x2E, 0x28);
    private static readonly Brush UpdateInk = Frozen(0x34, 0xD3, 0x99);
    private static readonly Brush MissingBg = Frozen(0x36, 0x2B, 0x12);
    private static readonly Brush MissingInk = Frozen(0xFB, 0xBF, 0x24);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
