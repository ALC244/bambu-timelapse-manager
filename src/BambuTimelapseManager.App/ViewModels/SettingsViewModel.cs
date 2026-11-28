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
    public string[] Themes { get; } = ["Sombre", "Clair"];
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; }
    public string PrinterHost { get; set; } = "";
    public string NewAccessCode { private get; set; } = "";
    private string configurationInfo = "Charger la configuration pour lire l’IP et le dossier réels. Le code existant reste masqué.";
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
                VideoDirectory = configuration.VideoDirectory;
                Raise(nameof(PrinterHost)); Raise(nameof(VideoDirectory));
                ConfigurationInfo = configuration.HasAccessCode ? "Configuration chargée. Code d’accès présent dans WSL ; laisser le champ vide pour le conserver." : "Configuration chargée. Saisissez le code d’accès de l’imprimante.";
            }
            finally { IsSaving = false; }
        }, exception => Error = exception.Message, () => !IsSaving);
        SaveCommand = new AsyncCommand(async () =>
        {
            Error = "";
            if (!int.TryParse(RefreshSeconds, out var seconds)) { Error = "La fréquence doit être un nombre entier."; return; }
            var updated = BuildSettings() with { RefreshSeconds = seconds };
            if (updated.Validate() is { } validation) { Error = validation; return; }
            ConfigurationChange? change = null;
            if (configuration is not null)
            {
                if (loadedConnection is null || loadedConnection.WslDistribution != updated.WslDistribution ||
                    loadedConnection.WslUser != updated.WslUser || loadedConnection.ComposeDirectory != updated.ComposeDirectory)
                { Error = "Rechargez la configuration après avoir changé la connexion WSL."; return; }
                if (updated.VideoDirectory != configuration.VideoDirectory || PrinterHost.Trim() != configuration.PrinterHost || NewAccessCode.Length > 0)
                {
                    change = new(updated, PrinterHost.Trim(), NewAccessCode, configuration.Revision);
                    if (change.Validate() is { } invalid) { Error = invalid; return; }
                }
            }
            else if (updated.VideoDirectory != settings.VideoDirectory || PrinterHost.Length > 0 || NewAccessCode.Length > 0)
            { Error = "Chargez d’abord la configuration Docker pour appliquer ces paramètres aux services."; return; }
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
