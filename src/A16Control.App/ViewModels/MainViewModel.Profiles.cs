using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using A16Control.Core;

namespace A16Control.App.ViewModels;

/// <summary>Editor de perfiles personalizados: vatios de CPU y GPU y curva de ventiladores, siempre dentro de SafeLimits.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<CustomProfile> Profiles { get; } = new();
    public string[] FanModes { get; } = ["Automáticos (como Equilibrado)", "Rápidos (como Gaming)", "Al máximo (como Turbo)", "Mi curva"];

    // límites fijos para los deslizadores
    public int CpuFastMin => SafeLimits.CpuFastMin;
    public int CpuFastMax => SafeLimits.CpuFastMax;
    public int CpuSlowMin => SafeLimits.CpuSlowMin;
    public int CpuSustainedMin => SafeLimits.CpuSustainedMin;

    bool loadingProfile;

    [ObservableProperty] private CustomProfile? selectedProfile;
    [ObservableProperty] private string edName = "";
    [ObservableProperty] private int edCpuFast;
    [ObservableProperty] private int edCpuSlow;
    [ObservableProperty] private int edCpuSustained;
    [ObservableProperty] private int edCpuSlowMax = SafeLimits.CpuSlowMax;
    [ObservableProperty] private int edCpuSustainedMax = SafeLimits.CpuSustainedMax;
    [ObservableProperty] private bool edGpuBoost;
    [ObservableProperty] private bool edGpuLimitOn;
    [ObservableProperty] private int edGpuLimit;
    [ObservableProperty] private int gpuLimitMin = SafeLimits.GpuFloor;
    [ObservableProperty] private int gpuLimitMax = 85;
    [ObservableProperty] private int edFans;
    [ObservableProperty] private bool profileDirty;
    [ObservableProperty] private bool applyingProfile;
    [ObservableProperty] private string gpuLimitText = "";
    [ObservableProperty] private string profileStatus = "";
    [ObservableProperty] private double cpuTempNow = double.NaN;

    /// <summary>Puntos de la curva que se están editando (el editor los modifica directamente).</summary>
    [ObservableProperty] private List<FanPoint> edCurve = FanCurve.Factory();

    public bool EdShowsCurve => EdFans == (int)FanControlMode.Curva;
    public bool HasProfiles => Profiles.Count > 0;
    public bool IsSelectedActive => SelectedProfile != null && Controller.Settings.ActiveCustomId == SelectedProfile.Id && Controller.Settings.ModeAC == Perf.Personalizado;

    /// <summary>Perfil en uso, sin crear ninguno.</summary>
    CustomProfile CurrentCustom =>
        Controller.Settings.CustomProfiles.FirstOrDefault(p => p.Id == Controller.Settings.ActiveCustomId)
        ?? Controller.Settings.CustomProfiles.FirstOrDefault() ?? new CustomProfile();

    void RefreshProfiles()
    {
        string? keep = SelectedProfile?.Id ?? Controller.Settings.ActiveCustomId;
        Profiles.Clear();
        foreach (var p in Controller.Settings.CustomProfiles) Profiles.Add(p);
        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == keep) ?? Profiles.FirstOrDefault();
        if (SelectedProfile == null) LoadEditor(new CustomProfile { Name = "Mi perfil" });
        OnPropertyChanged(nameof(HasProfiles));
        OnPropertyChanged(nameof(IsSelectedActive));
    }

    partial void OnSelectedProfileChanged(CustomProfile? value)
    {
        if (value != null) LoadEditor(value);
        OnPropertyChanged(nameof(IsSelectedActive));
    }

    void LoadEditor(CustomProfile p)
    {
        loadingProfile = true;
        EdName = p.Name;
        EdCpuFast = p.CpuFast;
        EdCpuSlowMax = Math.Min(EdCpuFast, SafeLimits.CpuSlowMax);
        EdCpuSlow = p.CpuSlow;
        EdCpuSustainedMax = Math.Min(SafeLimits.CpuSustainedMax, EdCpuSlow);
        EdCpuSustained = p.CpuSustained;
        EdGpuBoost = p.GpuBoost;
        EdGpuLimitOn = p.GpuLimit > 0;
        EdGpuLimit = p.GpuLimit > 0 ? p.GpuLimit : Math.Clamp(60, GpuLimitMin, GpuLimitMax);
        EdFans = (int)p.Fans;
        EdCurve = FanCurve.Sanitize(p.Curve);
        loadingProfile = false;
        ProfileDirty = false;
        ProfileStatus = "";
        OnPropertyChanged(nameof(EdShowsCurve));
    }

    CustomProfile EditorToProfile() => new()
    {
        Id = SelectedProfile?.Id ?? Guid.NewGuid().ToString("N"),
        Name = EdName,
        CpuFast = EdCpuFast, CpuSlow = EdCpuSlow, CpuSustained = EdCpuSustained,
        GpuBoost = EdGpuBoost, GpuLimit = EdGpuLimitOn ? EdGpuLimit : 0,
        Fans = (FanControlMode)EdFans,
        Curve = EdCurve.Select(x => x.Clone()).ToList(),
    };

    void Dirty() { if (!loadingProfile) ProfileDirty = true; }

    // Mantener el orden pico ≥ sostenido ≥ media mientras se mueven los deslizadores
    partial void OnEdCpuFastChanged(int value)
    {
        EdCpuSlowMax = Math.Min(value, SafeLimits.CpuSlowMax);
        if (EdCpuSlow > EdCpuSlowMax) EdCpuSlow = EdCpuSlowMax;
        Dirty();
    }

    partial void OnEdCpuSlowChanged(int value)
    {
        EdCpuSustainedMax = Math.Min(SafeLimits.CpuSustainedMax, value);
        if (EdCpuSustained > EdCpuSustainedMax) EdCpuSustained = EdCpuSustainedMax;
        Dirty();
    }

    partial void OnEdCpuSustainedChanged(int value) => Dirty();
    partial void OnEdNameChanged(string value) => Dirty();
    partial void OnEdGpuBoostChanged(bool value) => Dirty();
    partial void OnEdGpuLimitOnChanged(bool value) => Dirty();
    partial void OnEdGpuLimitChanged(int value) => Dirty();

    partial void OnEdFansChanged(int value)
    {
        OnPropertyChanged(nameof(EdShowsCurve));
        Dirty();
    }

    /// <summary>Lo llama el editor de curva al arrastrar un punto.</summary>
    public void CurveEdited() => Dirty();

    void UpdateProfileState(AppState st)
    {
        ApplyingProfile = st.ApplyingProfile;
        var (lo, hi) = SafeLimits.GpuRange(st.GpuPower);
        GpuLimitMin = lo;
        GpuLimitMax = hi;
        string now = st.GpuPower is { } g ? $" Ahora: límite {g.Enforced:0} W (de fábrica {g.Default:0} W, máximo {g.Max:0} W)." : "";
        GpuLimitText = st.GpuLimitSupported switch
        {
            false => "El driver de NVIDIA no deja cambiar el límite de vatios en este portátil. Se usa solo la potencia normal o máxima de la BIOS." + now,
            true => "El driver acepta el límite." + now,
            _ => st.GpuOn ? "Se probará al aplicar el perfil: muchos portátiles no lo permiten." + now : "Enciende la gráfica para ver sus límites.",
        };
    }

    [RelayCommand]
    void NewProfile()
    {
        var p = new CustomProfile { Name = $"Perfil {Profiles.Count + 1}" };
        Controller.Settings.CustomProfiles.Add(p);
        Controller.Settings.Save();
        RefreshProfiles();
        SelectedProfile = Profiles.First(x => x.Id == p.Id);
    }

    [RelayCommand]
    void DuplicateProfile()
    {
        if (SelectedProfile == null) return;
        var p = EditorToProfile().Clone();
        p.Name = EdName + " (copia)";
        Controller.Settings.CustomProfiles.Add(SafeLimits.Sanitize(p, false));
        Controller.Settings.Save();
        RefreshProfiles();
        SelectedProfile = Profiles.First(x => x.Id == p.Id);
    }

    [RelayCommand]
    async Task DeleteProfile()
    {
        if (SelectedProfile == null) return;
        if (!await Dialogs.Confirm("Borrar perfil", $"¿Borrar el perfil «{SelectedProfile.Name}»?", "Borrar")) return;
        Controller.DeleteCustomProfile(SelectedProfile.Id);
        SelectedProfile = null;
        RefreshProfiles();
        RefreshSelections();
    }

    [RelayCommand]
    void FactoryCurve()
    {
        EdCurve = FanCurve.Factory();
        Dirty();
    }

    [RelayCommand]
    async Task LoadBiosCurve()
    {
        var c = await Controller.ReadBiosCurveAsync();
        if (c == null) { await Dialogs.Info("Curva de la BIOS", "No he podido leer la curva que tiene la BIOS."); return; }
        EdCurve = FanCurve.Sanitize(c);
        Dirty();
    }

    [RelayCommand]
    Task SaveProfile() => Save(use: false);

    [RelayCommand]
    Task UseProfile() => Save(use: true);

    async Task Save(bool use)
    {
        if (!WmiOk) { await Dialogs.Info("Perfil", "Sin acceso a la BIOS no se pueden aplicar perfiles."); return; }
        var p = EditorToProfile();
        bool writesCurve = use && p.Fans == FanControlMode.Curva && OnAC;
        ProfileStatus = writesCurve ? "Aplicando… la curva de ventiladores tarda unos 15 segundos." : "Guardando…";
        var saved = await Controller.SaveCustomProfileAsync(p, use);
        RefreshProfiles();
        SelectedProfile = Profiles.FirstOrDefault(x => x.Id == saved.Id);
        RefreshSelections();
        ProfileStatus = use
            ? OnAC ? $"«{saved.Name}» en uso." + (GpuOn && saved.CpuSlow > SafeLimits.CpuSlowMaxWithGpu ? " Con la RTX encendida el sostenido se limita a 65 W." : "")
                   : $"«{saved.Name}» se usará al enchufar (con batería no se permiten perfiles personalizados)."
            : $"«{saved.Name}» guardado.";
    }
}
