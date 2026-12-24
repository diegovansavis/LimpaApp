using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Win32;

namespace LimpaApp.Models;

public enum LeftoverKind { Folder, File, RegistryKey, RegistryValue, Service, ScheduledTask, Shortcut }

public class RegTarget
{
    public RegistryHive Hive { get; set; }
    public RegistryView View { get; set; } = RegistryView.Registry64;
    public string SubKeyPath { get; set; } = "";   // caminho relativo ao hive (API), ex: SOFTWARE\Foo
    public string? ValueName { get; set; }         // preenchido quando Kind == RegistryValue
}

public class LeftoverItem : INotifyPropertyChanged
{
    public string Category { get; set; } = "";
    public int Order { get; set; }
    public LeftoverKind Kind { get; set; }
    public string Display { get; set; } = "";      // caminho/nome exibido na lista
    public string Detail { get; set; } = "";       // ex.: "pasta · 12,4 MB", "chave de registro", "serviço"
    public string Warning { get; set; } = "";
    public long SizeBytes { get; set; }
    public object? Payload { get; set; }

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);
    public string SizeText => SizeBytes > 0 ? Fmt.Bytes(SizeBytes) : "";

    private bool _selected = true;
    public bool Selected
    {
        get => _selected;
        set { if (_selected != value) { _selected = value; OnPropertyChanged(); } }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
