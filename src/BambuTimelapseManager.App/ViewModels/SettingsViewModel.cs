using System.Windows.Input;
using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Services;

namespace BambuTimelapseManager.App.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    public string Distribution { get; set; }
    public string User { get; set; }
    public string ComposeDirectory { get; set; }
    public string VideoDirectory { get; set; }
    public string RefreshSeconds { get; set; }
    public string Theme { get; set; }
    public string[] Themes { get; } = ["Dark", "Light"];
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; }
    public string PrinterHost { get; set; } = "";
    public bool? CleanupDryRun { get; set; }
    public bool CanEditCleanupMode => configuration?.CleanupDryRun is not null;
    public string CleanupModeInfo => configuration?.RunningCleanupDryRun switch
    {
        true => "Container mode: Dry run. Changes take effect after Save and confirmation.",
        false => "Container mode: REAL DELETION enabled. Changes take effect after Save and confirmation.",
        _ => "Container mode: Unknown. Load the configuration to verify the mode."
    };
    public string EffectiveUserInfo => configuration is null ? "Blank uses the distribution's default user." : "Effective WSL user: " + configuration.EffectiveWslUser;
    public string NewAccessCode { private get; set; } = "";
    private string configurationInfo = "Load the configuration to read the current IP and folder. The existing code stays hidden.";
    public string ConfigurationInfo { get => configurationInfo; private set => Set(ref configurationInfo, value); }
    private PrinterConfiguration? configuration;
    private AppSettings? loadedConnection;
    public ICommand LoadCommand { get; }
    private string error = "";
    public string Error { get => error; private set => Set(ref error, value); }
    private bool isSaving;
    public bool IsSaving { get => isSaving; private set => Set(ref isSaving, value); }
    public ICommand SaveCommand { get; }
    public event Action? Saved;

    public SettingsViewModel(AppSettings settings, Func<AppSettings, Task<PrinterConfiguration>> load,
        Func<AppSettings, ConfigurationChange?, Task> save)
    {
        Distribution = settings.WslDistribution; User = settings.WslUser;
        ComposeDirectory = settings.ComposeDirectory; VideoDirectory = settings.VideoDirectory;
        RefreshSeconds = settings.RefreshSeconds.ToString(); Theme = settings.Theme;
        StartWithWindows = settings.StartWithWindows; MinimizeToTray = settings.MinimizeToTray;
        LoadCommand = new AsyncCommand(async () =>
        {
            Error = ""; IsSaving = true;
            try
            {
                var connection = BuildSettings();
                if (connection.Validate() is { } validation) { Error = validation; return; }
                configuration = await load(connection);
                loadedConnection = connection;
                PrinterHost = configuration.PrinterHost;
                CleanupDryRun = configuration.CleanupDryRun;
                Raise(nameof(CleanupDryRun)); Raise(nameof(CanEditCleanupMode)); Raise(nameof(EffectiveUserInfo)); Raise(nameof(CleanupModeInfo));
                VideoDirectory = configuration.VideoDirectory;
                Raise(nameof(PrinterHost)); Raise(nameof(VideoDirectory));
                ConfigurationInfo = configuration.HasAccessCode ? "Configuration loaded. An access code is stored in WSL; leave the field blank to keep it." : "Configuration loaded. Enter the printer access code.";
            }
            finally { IsSaving = false; }
        }, exception => Error = exception.Message, () => !IsSaving);
        SaveCommand = new AsyncCommand(async () =>
        {
            Error = "";
            if (!int.TryParse(RefreshSeconds, out var seconds)) { Error = "The refresh interval must be a whole number."; return; }
            var updated = BuildSettings() with { RefreshSeconds = seconds };
            if (updated.Validate() is { } validation) { Error = validation; return; }
            ConfigurationChange? change = null;
            if (configuration is not null)
            {
                if (loadedConnection is null || loadedConnection.WslDistribution != updated.WslDistribution ||
                    loadedConnection.WslUser != updated.WslUser || loadedConnection.ComposeDirectory != updated.ComposeDirectory)
                { Error = "Reload the configuration after changing the WSL connection."; return; }
                if (updated.VideoDirectory != configuration.VideoDirectory || PrinterHost.Trim() != configuration.PrinterHost || NewAccessCode.Length > 0 || CleanupDryRun != configuration.CleanupDryRun)
                {
                    if (CleanupDryRun is null) { Error = "Select a known cleanup mode before saving."; return; }
                    change = new(updated, PrinterHost.Trim(), NewAccessCode, configuration.Revision,
                        CleanupDryRun != configuration.CleanupDryRun ? CleanupDryRun : null);
                    if (change.Validate() is { } invalid) { Error = invalid; return; }
                }
            }
            else if (updated.VideoDirectory != settings.VideoDirectory || PrinterHost.Length > 0 || NewAccessCode.Length > 0)
            { Error = "Load the Docker configuration before applying these settings to the services."; return; }
            IsSaving = true;
            try { await save(updated, change); NewAccessCode = ""; Saved?.Invoke(); }
            finally { IsSaving = false; }
        }, exception => Error = exception.Message, () => !IsSaving);
    }
    private AppSettings BuildSettings() => new() { WslDistribution = Distribution.Trim(), WslUser = User.Trim(),
        ComposeDirectory = ComposeDirectory.Trim(), VideoDirectory = VideoDirectory.Trim(),
        RefreshSeconds = int.TryParse(RefreshSeconds, out var value) ? value : 5,
        Theme = Theme, StartWithWindows = StartWithWindows, MinimizeToTray = MinimizeToTray };
}
