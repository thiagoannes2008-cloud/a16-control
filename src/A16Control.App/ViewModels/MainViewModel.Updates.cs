using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using A16Control.Core;

namespace A16Control.App.ViewModels;

/// <summary>Buscar e instalar versiones nuevas desde las releases de GitHub.</summary>
public sealed partial class MainViewModel
{
    [ObservableProperty] private UpdateInfo? availableUpdate;
    [ObservableProperty] private string updateStatus = "";
    [ObservableProperty] private bool updateBusy;
    [ObservableProperty] private double updateProgress;
    [ObservableProperty] private bool autoUpdateCheck;

    public bool HasUpdate => AvailableUpdate != null;
    public string UpdateTitle => AvailableUpdate is { } u ? $"Hay una versión nueva: {u.Version.ToString(3)}" : "";
    public string UpdateButtonText => AvailableUpdate is { } u ? $"Actualizar a la {u.Version.ToString(3)}" : "Actualizar";

    /// <summary>Se llama al pulsar «Actualizar» y, cuando todo está listo, la app debe cerrarse para dar paso a la nueva.</summary>
    public event Action? RestartForUpdate;

    static Version CurrentVersion => typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0);

    partial void OnAvailableUpdateChanged(UpdateInfo? value)
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateTitle));
        OnPropertyChanged(nameof(UpdateButtonText));
    }

    partial void OnAutoUpdateCheckChanged(bool value)
    {
        if (syncing) return;
        Controller.Settings.AutoUpdateCheck = value;
        Controller.Settings.Save();
    }

    /// <summary>Comprobación automática: como mucho una vez al día y solo si está activada.</summary>
    public async Task AutoCheckUpdatesAsync()
    {
        var s = Controller.Settings;
        if (!s.AutoUpdateCheck || UpdateBusy) return;
        if (DateTime.UtcNow - s.LastUpdateCheck < TimeSpan.FromHours(20)) return;
        await CheckUpdates();
    }

    [RelayCommand]
    async Task CheckUpdates()
    {
        if (UpdateBusy) return;
        UpdateBusy = true;
        UpdateStatus = "Buscando…";
        var info = await Updater.CheckAsync(CurrentVersion);
        Controller.Settings.LastUpdateCheck = DateTime.UtcNow;
        Controller.Settings.Save();
        AvailableUpdate = info;
        UpdateStatus = info != null ? $"La {info.Version.ToString(3)} está lista para instalar." : $"Tienes la última versión ({Version}). Comprobado a las {DateTime.Now:HH:mm}.";
        UpdateBusy = false;
    }

    [RelayCommand]
    async Task InstallUpdate()
    {
        if (AvailableUpdate is not { } info || UpdateBusy) return;
        string? exe = Environment.ProcessPath;
        if (exe == null || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return;
        UpdateBusy = true;
        UpdateProgress = 0;
        try
        {
            UpdateStatus = "Descargando…";
            var progress = new Progress<double>(p => { UpdateProgress = p * 100; UpdateStatus = $"Descargando… {p * 100:0} %"; });
            string file = await Updater.DownloadAsync(info, exe, progress);
            UpdateStatus = "Instalando…";
            Updater.Swap(exe, file);
            Log.W($"Actualizada a {info.Version}: reiniciando");
            // La copia nueva espera a que esta se cierre antes de arrancar del todo
            Process.Start(new ProcessStartInfo(exe, $"--after-update {Environment.ProcessId}") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe) });
            RestartForUpdate?.Invoke();
        }
        catch (Exception e)
        {
            Log.W("Actualización fallida: " + e);
            UpdateStatus = "";
            UpdateBusy = false;
            await Dialogs.Info("Actualizar A16 Control", "No se ha podido actualizar:\n" + e.Message +
                "\n\nPuedes descargarla a mano desde la página de GitHub.");
        }
    }

    [RelayCommand]
    void OpenReleasePage()
    {
        string url = AvailableUpdate?.PageUrl ?? Updater.RepoUrl + "/releases";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
