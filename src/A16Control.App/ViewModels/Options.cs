using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using A16Control.Core;
using Wpf.Ui.Controls;

namespace A16Control.App.ViewModels;

/// <summary>Opción seleccionable genérica (tarjetas de modo, porcentajes, efectos, frecuencias...).</summary>
public partial class OptionItem<T> : ObservableObject
{
    public OptionItem(T value, string title, Action<T> select)
    {
        Value = value;
        Title = title;
        SelectCommand = new RelayCommand(() => select(Value), () => IsEnabled);
    }

    public T Value { get; }
    public string Title { get; }
    public RelayCommand SelectCommand { get; }

    [ObservableProperty] private string subtitle = "";
    [ObservableProperty] private string detail = "";
    [ObservableProperty] private SymbolRegular icon = SymbolRegular.Circle24;
    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private bool isEnabled = true;
    [ObservableProperty] private Brush accent = Brushes.Transparent;

    partial void OnIsEnabledChanged(bool value) => SelectCommand.NotifyCanExecuteChanged();
}

public sealed class ModeOption(Perf value, string title, Action<Perf> select) : OptionItem<Perf>(value, title, select);

public sealed class IntOption(int value, string title, Action<int> select) : OptionItem<int>(value, title, select);

public sealed class EffectOption(KbEffect value, string title, Action<KbEffect> select) : OptionItem<KbEffect>(value, title, select)
{
    public bool HasDirection { get; init; }
    public bool HasColor { get; init; } = true;
    public bool HasSpeed { get; init; } = true;
}

public sealed class SourceOption(KbSource value, string title, Action<KbSource> select) : OptionItem<KbSource>(value, title, select);

public sealed partial class SwatchItem : ObservableObject
{
    public SwatchItem(string hex, Action<string> pick, string? name = null)
    {
        Hex = hex;
        Name = name ?? hex;
        Brush = new SolidColorBrush(hex == "System" ? SystemAccent() : (Color)ColorConverter.ConvertFromString(hex));
        Brush.Freeze();
        PickCommand = new RelayCommand(() => pick(Hex));
    }

    static Color SystemAccent()
    {
        try { return Wpf.Ui.Appearance.ApplicationAccentColorManager.GetColorizationColor(); }
        catch { return Colors.DodgerBlue; }
    }

    public string Hex { get; }
    public string Name { get; }
    public SolidColorBrush Brush { get; }
    public RelayCommand PickCommand { get; }
    [ObservableProperty] private bool isSelected;
}

/// <summary>Color por modo de rendimiento (teclado).</summary>
public sealed partial class ModeColorItem : ObservableObject
{
    readonly Action<Perf, string> changed;

    public ModeColorItem(Perf mode, string title, string hex, Action<Perf, string> changed)
    {
        Mode = mode;
        Title = title;
        this.changed = changed;
        this.hex = hex;
    }

    public Perf Mode { get; }
    public string Title { get; }
    [ObservableProperty] private string hex;

    public Brush Brush
    {
        get
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex)); }
            catch { return Brushes.White; }
        }
    }

    partial void OnHexChanged(string value)
    {
        OnPropertyChanged(nameof(Brush));
        changed(Mode, value);
    }
}

public sealed partial class BiosToggleItem : ObservableObject
{
    readonly Func<string, bool, Task<bool?>> write;
    bool syncing;

    public BiosToggleItem(BiosToggle t, bool value, Func<string, bool, Task<bool?>> write)
    {
        Toggle = t;
        this.write = write;
        syncing = true;
        isOn = value;
        syncing = false;
    }

    public BiosToggle Toggle { get; }
    public string Title => Toggle.Title;
    public string Description => Toggle.Description;
    [ObservableProperty] private bool isOn;

    async partial void OnIsOnChanged(bool value)
    {
        if (syncing) return;
        var now = await write(Toggle.Key, value);
        if (now is { } v && v != value)
        {
            syncing = true;
            IsOn = v;
            syncing = false;
        }
    }
}

public sealed record PresetItem(KeyboardPreset Preset, IRelayCommand Apply, IRelayCommand Delete)
{
    public string Name => Preset.Name;
    public Brush Brush => new SolidColorBrush((Color)ColorConverter.ConvertFromString(Preset.Color));
    public string Summary => $"{MainViewModel.EffectName(Preset.Effect)} · {Preset.Brightness} %";
}

public sealed record GpuProcItem(int Pid, string Name, IRelayCommand Close);
