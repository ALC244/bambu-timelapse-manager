using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Parsing;
using BambuTimelapseManager.Core.Services;

namespace BambuTimelapseManager.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly Dispatcher dispatcher;
    private readonly SettingsService settingsService;
    private readonly Func<string, bool> confirm;
    private IDockerService docker = null!;
    private IStorageService storage = null!;
    private ILogService logService = null!;
    private CancellationTokenSource? session;
    private CancellationTokenSource? operation;
    private Task[] sessionTasks = [];
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private readonly SemaphoreSlim storageGate = new(1, 1);
    private RuntimeSnapshot? snapshot;
    private RemoteStorageSnapshot? remote;
    private LocalStorageSnapshot? local;
    private DateTimeOffset? lastSync;
    private DateTimeOffset? lastCheck;
    private string serviceFilter = "Tous les services";
    private string searchText = "";
    private bool isBusy;
    private bool logsConnected;
    private bool autoScroll = true;
    private string statusMessage = "Connexion aux services…";
    private string lastError = "";
    private string usbEstimateText = "Occupation totale de la clé : non estimée";
    private string usbEstimateDetail = "Le volume des timelapses ne représente pas l’occupation totale de la clé.";

    public AppSettings Settings { get; private set; }
    public bool IsDemo { get; }
    public ServiceViewModel SyncService { get; } = new(ServiceNames.Sync);
    public ServiceViewModel CleanupService { get; } = new(ServiceNames.Cleanup);
    public BoundedLogBuffer Logs { get; } = new();
    public ICollectionView LogsView { get; }
    public string[] ServiceFilters { get; } = ["Tous les services", "Synchronisation", "Nettoyage", "Application"];
    public event Action? SettingsRequested;
    public event Action<string>? ExportRequested;
    public event Action<string>? CopyRequested;
    public ICommand RefreshCommand { get; }
    public ICommand SyncCommand { get; }
    public ICommand CheckCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand RestartCommand { get; }
    public ICommand EstimateCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand SettingsCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand CopyCommand { get; }
    public ICommand ExportCommand { get; }

    public MainViewModel(AppSettings settings, bool demo, SettingsService settingsService, Dispatcher dispatcher, Func<string, bool> confirm)
    {
        Settings = settings;
        IsDemo = demo;
        this.settingsService = settingsService;
        this.dispatcher = dispatcher;
        this.confirm = confirm;
        LogsView = CollectionViewSource.GetDefaultView(Logs);
        LogsView.Filter = FilterLog;
        RefreshCommand = new AsyncCommand(RefreshAllAsync, ReportError, () => !IsBusy);
        SyncCommand = ActionCommand(DockerAction.SyncNow);
        CheckCommand = ActionCommand(DockerAction.CheckStorage);
        StartCommand = ActionCommand(DockerAction.Start);
        StopCommand = ActionCommand(DockerAction.Stop);
        RestartCommand = ActionCommand(DockerAction.Restart);
        EstimateCommand = new AsyncCommand(EstimateAsync, ReportError, () => !IsBusy);
        CancelCommand = new RelayCommand(() => operation?.Cancel(), () => IsBusy);
        SettingsCommand = new RelayCommand(() => SettingsRequested?.Invoke(), () => !IsBusy);
        OpenFolderCommand = new RelayCommand(OpenFolder);
        CopyCommand = new RelayCommand(() => CopyRequested?.Invoke(VisibleLogs()));
        ExportCommand = new RelayCommand(() => ExportRequested?.Invoke(VisibleLogs()));
    }

    private ICommand ActionCommand(DockerAction action) => new AsyncCommand(() => ExecuteActionAsync(action), ReportError, () => !IsBusy);
    public bool IsBusy { get => isBusy; private set { if (Set(ref isBusy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public bool AutoScroll { get => autoScroll; set => Set(ref autoScroll, value); }
    public bool LogsConnected { get => logsConnected; private set { if (Set(ref logsConnected, value)) Raise(nameof(LogConnectionText)); } }
    public string LogConnectionText => LogsConnected ? "En direct" : "Reconnexion…";
    public string StatusMessage { get => statusMessage; private set => Set(ref statusMessage, value); }
    public string LastError { get => lastError; private set { if (Set(ref lastError, value)) Raise(nameof(HasError)); } }
    public bool HasError => LastError.Length > 0;
    public string UsbEstimateText { get => usbEstimateText; private set => Set(ref usbEstimateText, value); }
    public string UsbEstimateDetail { get => usbEstimateDetail; private set => Set(ref usbEstimateDetail, value); }
    public string ServiceFilter { get => serviceFilter; set { if (Set(ref serviceFilter, value)) RefreshFilter(); } }
    public string SearchText { get => searchText; set { if (Set(ref searchText, value)) RefreshFilter(); } }
    public string PrinterText => "X2D · " + (string.IsNullOrEmpty(snapshot?.PrinterHost) ? "adresse inconnue" : snapshot.PrinterHost);
    public string WslText => snapshot?.WslAvailable == true ? "WSL · " + Settings.WslDistribution : "WSL · indisponible";
    public string DockerText => snapshot?.DockerAvailable == true ? "Docker · connecté" : "Docker · indisponible";
    public bool WslAvailable => snapshot?.WslAvailable == true;
    public bool DockerAvailable => snapshot?.DockerAvailable == true;
    public string ComposePath => Settings.ComposeDirectory;
    public string VideoPath => Settings.VideoDirectory;
    public string ModeText => snapshot?.DryRun switch { true => "Simulation", false => "Nettoyage actif", _ => "Mode inconnu" };
    public bool IsDryRun => snapshot?.DryRun == true;
    public string RemoteSize => Size(remote?.Bytes);
    public string RemoteCount => remote?.Count is { } count ? $"{count:N0} vidéo{(count == 1 ? "" : "s")} sur l’imprimante" : "Nombre de vidéos inconnu";
    public bool RemoteUnknown => remote?.Bytes is null;
    public double QuotaPercent => remote?.Bytes is { } bytes ? Math.Clamp(bytes * 100d / AppSettings.QuotaBytes, 0, 100) : 0;
    public string QuotaText => remote?.Bytes is { } bytes ? $"{bytes * 100d / AppSettings.QuotaBytes:0.#} % du quota" : "Quota : mesure inconnue";
    public string RemoteReadText => remote is null ? "Lecture FTPS en cours…" : remote.Error is not null
        ? "FTPS indisponible · survoler pour le détail" : $"Lecture FTPS à {remote.CheckedAt.LocalDateTime:HH:mm:ss} · toutes les 60 s";
    public string RemoteError => remote?.Error ?? "Lecture seule du répertoire /timelapse/. 1 Go = 1 000 000 000 octets.";
    public string LocalSize => Size(local?.Bytes);
    public string LocalCount => local?.Count is { } count ? $"{count:N0} vidéo{(count == 1 ? "" : "s")} sauvegardée{(count == 1 ? "" : "s")}" : "Nombre de sauvegardes inconnu";
    public string DiskFree => "Disque de destination : " + (local?.FreeBytes is { } free ? $"{Size(free)} libres" : "espace libre inconnu");
    public string LocalError => local?.Error ?? Settings.VideoDirectory;
    public string LastSyncText => "Dernière synchronisation : " + ObservedTime(lastSync);
    public string LastCheckText => "Dernier contrôle : " + ObservedTime(lastCheck);
    public string LogCountText => $"{LogsView.Cast<object>().Count()} affichées · {Logs.Count} / {Logs.Capacity} conservées";
    public string RefreshText => $"États toutes les {Settings.RefreshSeconds} s";

    private static string Size(long? bytes) => bytes is { } value ? (value / 1e9).ToString("N2", CultureInfo.GetCultureInfo("fr-FR")) + " Go" : "Inconnu";
    private static string ObservedTime(DateTimeOffset? time) => time is { } stamp ? stamp.LocalDateTime.ToString("dd/MM à HH:mm:ss") : "non observée dans les logs";

    public void Start()
    {
        if (session is not null) return;
        if (!IsDemo && Settings.Validate() is { } invalid) { StatusMessage = "Ouvrez les paramètres pour configurer la connexion. " + invalid; return; }
        if (IsDemo)
        {
            docker = new DemoDockerService(); storage = new DemoStorageService(); logService = new DemoLogService();
        }
        else
        {
            var wsl = new WslService(new ProcessRunner(), Settings);
            docker = new DockerService(wsl); storage = new StorageService(wsl, Settings); logService = new LogService(wsl);
        }
        session = new();
        var token = session.Token;
        sessionTasks = [RuntimeLoopAsync(token), StorageLoopAsync(token), FollowLogsAsync(token)];
    }

    public async Task StopAsync()
    {
        operation?.Cancel();
        if (session is null) return;
        await session.CancelAsync();
        try { await Task.WhenAll(sessionTasks); }
        catch (OperationCanceledException) { }
        session.Dispose(); session = null;
    }

    private async Task RuntimeLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await RefreshRuntimeAsync(token);
                await Task.Delay(TimeSpan.FromSeconds(Settings.RefreshSeconds), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ReportError(error); }
    }
    private async Task StorageLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await RefreshStorageAsync(token);
                await Task.Delay(TimeSpan.FromSeconds(60), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ReportError(error); }
    }
    private async Task FollowLogsAsync(CancellationToken token)
    {
        try
        {
            await logService.FollowAsync(entry => dispatcher.InvokeAsync(() => AppendLog(entry)).Task,
                connected => _ = dispatcher.InvokeAsync(() => LogsConnected = connected), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ReportError(error); }
    }

    private async Task RefreshRuntimeAsync(CancellationToken token)
    {
        if (!await refreshGate.WaitAsync(0, token)) return;
        try
        {
            snapshot = await docker.GetSnapshotAsync(token);
            token.ThrowIfCancellationRequested();
            SyncService.Update(snapshot.Containers.FirstOrDefault(x => x.Service == ServiceNames.Sync), snapshot.DockerAvailable);
            CleanupService.Update(snapshot.Containers.FirstOrDefault(x => x.Service == ServiceNames.Cleanup), snapshot.DockerAvailable);
            if (snapshot.Error is { } error) { LastError = error; if (!IsBusy) StatusMessage = error; }
            else if (!IsBusy) StatusMessage = IsDemo ? "Démonstration · données simulées" : $"Dernière actualisation à {DateTime.Now:HH:mm:ss}";
            RaiseDashboard();
        }
        finally { refreshGate.Release(); }
    }
    private async Task RefreshStorageAsync(CancellationToken token)
    {
        if (!await storageGate.WaitAsync(0, token)) return;
        try
        {
            var remoteTask = storage.ReadRemoteAsync(token);
            local = await storage.ReadLocalAsync(token);
            RaiseStorage();
            remote = await remoteTask;
            if (remote.Error is { } error) LastError = "FTPS : " + error;
            if (local.Error is { } localError) LastError = localError;
            RaiseStorage();
        }
        finally { storageGate.Release(); }
    }
    private async Task RefreshAllAsync()
    {
        if (session is null) return;
        await Task.WhenAll(RefreshRuntimeAsync(session.Token), RefreshStorageAsync(session.Token));
    }

    private async Task ExecuteActionAsync(DockerAction action)
    {
        if (IsBusy || session is null) return;
        // Unknown state is treated conservatively: a download could be in progress.
        var interruptsSync = action is DockerAction.Stop or DockerAction.Restart or DockerAction.SyncNow;
        if (interruptsSync && (snapshot is null || !snapshot.DockerAvailable || SyncService.Running) &&
            !confirm("Cette action peut interrompre un téléchargement en cours.\n\nVoulez-vous continuer ?")) return;
        if (action is DockerAction.Start or DockerAction.Restart or DockerAction.CheckStorage && snapshot?.DryRun != true &&
            !confirm("Le mode de nettoyage est actif ou inconnu. Le service existant peut supprimer des vidéos selon sa configuration.\n\nVoulez-vous lancer cette action ?")) return;
        IsBusy = true;
        operation = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        StatusMessage = action switch
        {
            DockerAction.Start => "Démarrage des services…", DockerAction.Stop => "Arrêt des services…",
            DockerAction.Restart => "Redémarrage des services…", DockerAction.SyncNow => "Relance du service de synchronisation…", _ => "Relance du contrôle de stockage…"
        };
        try
        {
            await docker.ExecuteAsync(action, operation.Token);
            AppendLog(new(DateTimeOffset.Now, "app", LogLevel.Success, "Commande Docker terminée : " + action));
            StatusMessage = "Commande envoyée · vérification de l’état des services";
        }
        catch (OperationCanceledException) { StatusMessage = "Demande annulée · vérification de l’état réel des services"; }
        finally
        {
            operation.Dispose(); operation = null; IsBusy = false;
            if (session is not null && !session.IsCancellationRequested) await RefreshRuntimeAsync(session.Token);
        }
    }

    private async Task EstimateAsync()
    {
        if (IsBusy || session is null) return;
        IsBusy = true;
        operation = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        StatusMessage = "Parcours des fichiers accessibles sur la clé…";
        UsbEstimateText = "Estimation de l’occupation totale en cours…";
        try
        {
            var estimate = await storage.EstimateUsbAsync(operation.Token);
            UsbEstimateText = estimate.Bytes is { } bytes ? $"Occupation totale estimée : {Size(bytes)}{(estimate.Complete ? "" : " (partielle)")}" : "Occupation totale : inconnue";
            UsbEstimateDetail = estimate.Bytes is not null ?
                $"{estimate.Files} fichiers accessibles dans {estimate.Directories} dossiers. Capacité indicative : 57,3 Go. Ce parcours exclut les fichiers inaccessibles et l’espace système. " + estimate.Error : estimate.Error ?? "Mesure indisponible.";
            StatusMessage = "Estimation terminée · voir le détail au survol";
        }
        catch (OperationCanceledException) { UsbEstimateText = "Occupation totale : estimation annulée"; StatusMessage = "Estimation annulée"; }
        finally { operation.Dispose(); operation = null; IsBusy = false; }
    }

    public async Task<PrinterConfiguration> ReadConfigurationAsync(AppSettings connection)
    {
        if (IsDemo) return new("printer.local", true, connection.VideoDirectory, "demo-revision");
        return await new ConfigurationService(new WslService(new ProcessRunner(), connection)).ReadAsync();
    }

    public async Task ApplySettingsAsync(AppSettings updated, ConfigurationChange? change = null)
    {
        if (updated.Validate() is { } validation) throw new ArgumentException(validation);
        if (change is not null)
        {
            if (!confirm("Appliquer l’IP, le code d’accès et le dossier aux deux services Docker ?\n\nLes services pourront être recréés et un téléchargement interrompu. Les anciennes vidéos garderont leur emplacement. Le nettoyage restera en simulation.\n\nUne sauvegarde privée de la configuration sera conservée dans WSL."))
                throw new InvalidOperationException("Modification des services annulée.");
        }
        var startupChanged = updated.StartWithWindows != Settings.StartWithWindows;
        if (startupChanged) StartupService.Apply(updated.StartWithWindows);
        try
        {
            await settingsService.SaveAsync(updated);
            if (change is not null)
            {
                IsBusy = true;
                try
                {
                    if (IsDemo) await Task.Delay(500);
                    else await new ConfigurationService(new WslService(new ProcessRunner(), updated)).ApplyAsync(change);
                }
                catch
                {
                    if (Settings.Validate() is null) await settingsService.SaveAsync(Settings);
                    throw;
                }
                finally { IsBusy = false; }
            }
        }
        catch { if (startupChanged) StartupService.Apply(Settings.StartWithWindows); throw; }
        await StopAsync();
        Settings = updated;
        ThemeService.Apply(updated.Theme);
        snapshot = null; remote = null; local = null; lastSync = null; lastCheck = null;
        Logs.Clear(); LastError = ""; LogsConnected = false;
        UsbEstimateText = "Occupation totale de la clé : non estimée";
        UsbEstimateDetail = "Le volume des timelapses ne représente pas l’occupation totale de la clé.";
        RaiseDashboard(); RaiseStorage(); Raise(nameof(VideoPath)); Raise(nameof(ComposePath)); Raise(nameof(RefreshText));
        Raise(nameof(LastSyncText)); Raise(nameof(LastCheckText)); Raise(nameof(LogCountText));
        Start();
    }

    public void ReportError(Exception error)
    {
        if (!dispatcher.CheckAccess()) { _ = dispatcher.InvokeAsync(() => ReportError(error)); return; }
        LastError = SecretRedactor.Redact(error.Message);
        StatusMessage = LastError;
        AppendLog(new(DateTimeOffset.Now, "app", LogLevel.Error, LastError));
    }
    public void AddNotice(string message) => AppendLog(new(DateTimeOffset.Now, "app", LogLevel.Warning, message));
    private void AppendLog(LogEntry entry)
    {
        if (!Logs.AddLine(entry)) return;
        if (LogParser.IsSyncCompleted(entry) && (lastSync is null || entry.Timestamp > lastSync))
        { lastSync = entry.Timestamp; Raise(nameof(LastSyncText)); }
        if (LogParser.IsStorageCheck(entry) && (lastCheck is null || entry.Timestamp > lastCheck))
        { lastCheck = entry.Timestamp; Raise(nameof(LastCheckText)); }
        if (entry.Level == LogLevel.Error) LastError = entry.Formatted;
        Raise(nameof(LogCountText));
    }
    private bool FilterLog(object item)
    {
        if (item is not LogEntry entry) return false;
        var service = ServiceFilter switch { "Synchronisation" => ServiceNames.Sync, "Nettoyage" => ServiceNames.Cleanup, "Application" => "app", _ => null };
        return (service is null || entry.Service == service) && (SearchText.Length == 0 || entry.Formatted.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase));
    }
    private void RefreshFilter() { LogsView.Refresh(); Raise(nameof(LogCountText)); }
    private string VisibleLogs() => string.Join(Environment.NewLine, LogsView.Cast<LogEntry>().Select(x => x.Formatted));
    private void OpenFolder()
    {
        try
        {
            if (!Directory.Exists(Settings.VideoDirectory)) throw new DirectoryNotFoundException("Le dossier des vidéos n’existe pas. Vérifiez les paramètres.");
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add(Settings.VideoDirectory);
            Process.Start(info)?.Dispose();
        }
        catch (Exception error) { ReportError(error); }
    }
    private void RaiseDashboard()
    {
        foreach (var property in new[] { nameof(PrinterText), nameof(WslText), nameof(DockerText), nameof(WslAvailable), nameof(DockerAvailable), nameof(ModeText), nameof(IsDryRun) }) Raise(property);
    }
    private void RaiseStorage()
    {
        foreach (var property in new[] { nameof(RemoteSize), nameof(RemoteCount), nameof(RemoteUnknown), nameof(QuotaPercent), nameof(QuotaText), nameof(RemoteReadText), nameof(RemoteError), nameof(LocalSize), nameof(LocalCount), nameof(DiskFree), nameof(LocalError) }) Raise(property);
    }
}
