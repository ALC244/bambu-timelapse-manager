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
    private readonly IStorageService? demoStorageOverride;
    private IDockerService docker = null!;
    private IStorageService storage = null!;
    private ILogService logService = null!;
    private CancellationTokenSource? session;
    private CancellationTokenSource? operation;
    private Task[] sessionTasks = [];
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private readonly SemaphoreSlim storageGate = new(1, 1);
    private readonly SemaphoreSlim storageWake = new(0, 1);
    private readonly PrinterMonitoringState printerMonitoring = new();
    private bool isReadingRemote;
    private bool stoppingServices;
    private RuntimeSnapshot? snapshot;
    private RemoteStorageSnapshot? remote;
    private LocalStorageSnapshot? local;
    private DateTimeOffset? lastSync;
    private DateTimeOffset? lastCheck;
    private string serviceFilter = "All services";
    private string searchText = "";
    private bool isBusy;
    private bool logsConnected;
    private bool autoScroll = true;
    private string statusMessage = "Connecting to services…";
    private string lastError = "";
    private readonly ActiveErrors activeErrors = new();
    private string usbEstimateText = "Total storage usage: not estimated";
    private string usbEstimateDetail = "Timelapse size is only part of total printer storage usage.";

    public AppSettings Settings { get; private set; }
    public bool IsDemo { get; }
    public ServiceViewModel SyncService { get; } = new(ServiceNames.Sync);
    public ServiceViewModel CleanupService { get; } = new(ServiceNames.Cleanup);
    public BoundedLogBuffer Logs { get; } = new();
    public ICollectionView LogsView { get; }
    public string[] ServiceFilters { get; } = ["All services", "Sync", "Cleanup", "Application"];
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

    public MainViewModel(AppSettings settings, bool demo, SettingsService settingsService, Dispatcher dispatcher, Func<string, bool> confirm,
        IStorageService? demoStorage = null)
    {
        Settings = settings;
        IsDemo = demo;
        this.settingsService = settingsService;
        this.dispatcher = dispatcher;
        this.confirm = confirm;
        if (!demo && demoStorage is not null) throw new ArgumentException("Storage overrides require demo mode.");
        demoStorageOverride = demoStorage;
        LogsView = CollectionViewSource.GetDefaultView(Logs);
        LogsView.Filter = FilterLog;
        RefreshCommand = new AsyncCommand(RefreshAllAsync, ReportError, () => !IsBusy);
        SyncCommand = ActionCommand(DockerAction.SyncNow);
        CheckCommand = ActionCommand(DockerAction.CheckStorage);
        StartCommand = ActionCommand(DockerAction.Start);
        StopCommand = ActionCommand(DockerAction.Stop);
        RestartCommand = ActionCommand(DockerAction.Restart);
        EstimateCommand = new AsyncCommand(EstimateAsync, ReportError, () => !IsBusy && printerMonitoring.Enabled);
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
    public string LogConnectionText => !printerMonitoring.Enabled ? "Paused · waiting for services" : LogsConnected ? "Live" : "Reconnecting…";
    public string StatusMessage { get => statusMessage; private set => Set(ref statusMessage, value); }
    public string LastError { get => lastError; private set { if (Set(ref lastError, value)) Raise(nameof(HasError)); } }
    public bool HasError => LastError.Length > 0;
    public string UsbEstimateText { get => usbEstimateText; private set => Set(ref usbEstimateText, value); }
    public string UsbEstimateDetail { get => usbEstimateDetail; private set => Set(ref usbEstimateDetail, value); }
    public string ServiceFilter { get => serviceFilter; set { if (Set(ref serviceFilter, value)) RefreshFilter(); } }
    public string SearchText { get => searchText; set { if (Set(ref searchText, value)) RefreshFilter(); } }
    public string PrinterText => "X2D · " + (string.IsNullOrEmpty(snapshot?.PrinterHost) ? "unknown address" : snapshot.PrinterHost);
    public string WslText => snapshot?.WslAvailable == true ? "WSL · " + Settings.WslDistribution : "WSL · unavailable";
    public string DockerText => snapshot?.DockerAvailable == true ? "Docker · connected" : "Docker · unavailable";
    public bool WslAvailable => snapshot?.WslAvailable == true;
    public bool DockerAvailable => snapshot?.DockerAvailable == true;
    public string ComposePath => Settings.ComposeDirectory;
    public string VideoPath => Settings.VideoDirectory;
    public string ModeText => snapshot?.DryRun switch
    {
        true => CleanupService.Running ? "Dry run" : "Stopped · dry run",
        false => CleanupService.Running ? "Cleanup active" : "Stopped · real deletion configured",
        _ => "Mode unknown"
    };
    public bool IsDryRun => snapshot?.DryRun == true;
    public bool PrinterScansPaused => !printerMonitoring.Enabled;
    public bool IsReadingRemote => printerMonitoring.Enabled && isReadingRemote;
    public string RemoteSize => PrinterScansPaused && snapshot is not null ? "Paused" : Size(remote?.Bytes);
    public string RemoteCount => PrinterScansPaused ? "Waiting for running services" : remote?.Count is { } count ? $"{count:N0} video{(count == 1 ? "" : "s")} on printer" : "Video count unknown";
    public bool RemoteUnknown => remote?.Bytes is null;
    public double QuotaPercent => remote?.Bytes is { } bytes ? Math.Clamp(bytes * 100d / AppSettings.QuotaBytes, 0, 100) : 0;
    public string QuotaText => remote?.Bytes is { } bytes ? $"{bytes * 100d / AppSettings.QuotaBytes:0.#}% of quota" : "Quota usage unknown";
    public string RemoteReadText => PrinterScansPaused ? snapshot is null ? "Waiting for service status…" : snapshot.DockerAvailable ? "Printer scans paused · services stopped" : "Printer scans paused · Docker unavailable"
        : IsReadingRemote ? "Reading FTPS storage…" : remote is null ? "Waiting for the next printer scan…" : remote.Error is not null
        ? "FTPS unavailable · hover for details" : $"FTPS read at {remote.CheckedAt.LocalDateTime:HH:mm:ss} · every 60 s";
    public string RemoteError => remote?.Error ?? "Read-only listing of /timelapse/. 1 GB = 1,000,000,000 bytes.";
    public string LocalSize => Size(local?.Bytes);
    public string LocalCount => local?.Count is { } count ? $"{count:N0} video{(count == 1 ? "" : "s")} backed up" : "Backup count unknown";
    public string DiskFree => "Destination drive: " + (local?.FreeBytes is { } free ? $"{Size(free)} free" : "free space unknown");
    public string LocalError => local?.Error ?? Settings.VideoDirectory;
    public string LastSyncText => "Last sync: " + ObservedTime(lastSync);
    public string LastCheckText => "Last check: " + ObservedTime(lastCheck);
    public string LogCountText => $"{LogsView.Cast<object>().Count()} shown · {Logs.Count} / {Logs.Capacity} retained";
    public string RefreshText => $"Status every {Settings.RefreshSeconds} s";

    private static string Size(long? bytes) => bytes is { } value ? (value / 1e9).ToString("N2", CultureInfo.GetCultureInfo("en-GB")) + " GB" : "Unknown";
    private static string ObservedTime(DateTimeOffset? time) => time is { } stamp ? stamp.LocalDateTime.ToString("dd MMM, HH:mm:ss", CultureInfo.GetCultureInfo("en-GB")) : "not observed in available logs";

    public void Start()
    {
        if (session is not null) return;
        if (!IsDemo && Settings.Validate() is { } invalid) { StatusMessage = "Open Settings to configure the connection. " + invalid; return; }
        if (IsDemo)
        {
            docker = new DemoDockerService(); storage = demoStorageOverride ?? new DemoStorageService(); logService = new DemoLogService();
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
        printerMonitoring.Update(false);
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
            var first = true;
            while (!token.IsCancellationRequested)
            {
                await storageWake.WaitAsync(first ? TimeSpan.Zero : TimeSpan.FromSeconds(60), token);
                first = false;
                await RefreshStorageAsync(token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ReportError(error); }
    }
    private async Task FollowLogsAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (!printerMonitoring.Enabled) { await Task.Delay(250, token); continue; }
                var generation = printerMonitoring.Generation;
                using var follow = CancellationTokenSource.CreateLinkedTokenSource(token, printerMonitoring.Token);
                try
                {
                    await logService.FollowAsync(entry => dispatcher.InvokeAsync(() =>
                        { if (printerMonitoring.CanPublish(generation)) AppendLog(entry); }).Task,
                        connected => _ = dispatcher.InvokeAsync(() =>
                        { if (printerMonitoring.CanPublish(generation)) LogsConnected = connected; }), follow.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                if (printerMonitoring.Enabled) await Task.Delay(1000, token);
            }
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
            UpdatePrinterMonitoring();
            UpdateError("runtime", snapshot.Error);
            if (snapshot.Error is { } error) { if (!IsBusy) StatusMessage = error; }
            else if (!IsBusy) StatusMessage = IsDemo ? "Demo · simulated data" : $"Last refreshed at {DateTime.Now:HH:mm:ss}";
            RaiseDashboard();
        }
        finally { refreshGate.Release(); }
    }
    private async Task RefreshStorageAsync(CancellationToken token)
    {
        if (!await storageGate.WaitAsync(0, token)) return;
        try
        {
            var localTask = storage.ReadLocalAsync(token);
            await Task.WhenAll(localTask, ReadPrinterAsync(token));
            local = await localTask;
            UpdateError("disk", local.Error);
            RaiseStorage();
        }
        finally { storageGate.Release(); }
    }
    private void UpdatePrinterMonitoring()
    {
        var enabled = !stoppingServices && PrinterMonitoringState.ShouldMonitor(snapshot);
        if (printerMonitoring.Update(enabled))
        {
            isReadingRemote = false;
            remote = null;
            LogsConnected = false;
            if (!enabled)
            {
                UpdateError("ftps", null);
                UpdateError("estimate", null);
            }
            else if (storageWake.CurrentCount == 0) storageWake.Release();
        }
        Raise(nameof(PrinterScansPaused)); Raise(nameof(LogConnectionText));
        RaiseStorage();
        CommandManager.InvalidateRequerySuggested();
    }
    private async Task ReadPrinterAsync(CancellationToken token)
    {
        if (!printerMonitoring.Enabled) return;
        var generation = printerMonitoring.Generation;
        using var read = CancellationTokenSource.CreateLinkedTokenSource(token, printerMonitoring.Token);
        isReadingRemote = true;
        RaiseStorage();
        try
        {
            var result = await storage.ReadRemoteAsync(read.Token);
            token.ThrowIfCancellationRequested();
            if (!printerMonitoring.CanPublish(generation)) return;
            remote = result;
            UpdateError("ftps", result.Error is { } error ? "FTPS: " + error : null);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        finally
        {
            if (printerMonitoring.CanPublish(generation)) isReadingRemote = false;
            RaiseStorage();
        }
    }
    private async Task RefreshAllAsync()
    {
        if (session is null) return;
        await RefreshRuntimeAsync(session.Token);
        await RefreshStorageAsync(session.Token);
    }

    private async Task ExecuteActionAsync(DockerAction action)
    {
        if (IsBusy || session is null) return;
        // Unknown state is treated conservatively: a download could be in progress.
        var interruptsSync = action is DockerAction.Stop or DockerAction.Restart or DockerAction.SyncNow;
        if (interruptsSync && (snapshot is null || !snapshot.DockerAvailable || SyncService.Running) &&
            !confirm("This action may interrupt a download in progress.\n\nContinue?")) return;
        if (action is DockerAction.Start or DockerAction.Restart or DockerAction.CheckStorage && snapshot?.DryRun != true &&
            !confirm("Cleanup is active or its mode is unknown. The existing service may delete videos according to its configuration.\n\nContinue?")) return;
        IsBusy = true;
        if (action == DockerAction.Stop)
        {
            stoppingServices = true;
            UpdatePrinterMonitoring();
        }
        operation = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        StatusMessage = action switch
        {
            DockerAction.Start => "Starting services…", DockerAction.Stop => "Stopping services…",
            DockerAction.Restart => "Restarting services…", DockerAction.SyncNow => "Restarting the sync service…", _ => "Restarting the storage check…"
        };
        try
        {
            await docker.ExecuteAsync(action, operation.Token);
            UpdateError("operation", null);
            AppendLog(new(DateTimeOffset.Now, "app", LogLevel.Success, "Docker command completed: " + action));
            StatusMessage = "Command sent · checking service status";
        }
        catch (OperationCanceledException) { StatusMessage = "Request canceled · checking actual service status"; }
        finally
        {
            operation.Dispose(); operation = null; IsBusy = false;
            stoppingServices = false;
            if (session is not null && !session.IsCancellationRequested) await RefreshRuntimeAsync(session.Token);
        }
    }

    private async Task EstimateAsync()
    {
        if (IsBusy || session is null || !printerMonitoring.Enabled) return;
        IsBusy = true;
        operation = CancellationTokenSource.CreateLinkedTokenSource(session.Token, printerMonitoring.Token);
        StatusMessage = "Scanning accessible files on printer storage…";
        UsbEstimateText = "Estimating total storage usage…";
        try
        {
            var estimate = await storage.EstimateUsbAsync(operation.Token);
            operation.Token.ThrowIfCancellationRequested();
            UpdateError("estimate", estimate.Error);
            UsbEstimateText = estimate.Bytes is { } bytes ? $"Estimated total usage: {Size(bytes)}{(estimate.Complete ? "" : " (partial)")}" : "Total storage usage: unknown";
            UsbEstimateDetail = estimate.Bytes is not null ?
                $"{estimate.Files} accessible files in {estimate.Directories} folders. Excludes inaccessible files and filesystem overhead. " + estimate.Error : estimate.Error ?? "Measurement unavailable.";
            StatusMessage = "Estimate complete · hover for details";
        }
        catch (OperationCanceledException) { UsbEstimateText = "Total storage usage: estimate canceled"; StatusMessage = "Estimate canceled"; }
        finally { operation.Dispose(); operation = null; IsBusy = false; }
    }

    public async Task<PrinterConfiguration> ReadConfigurationAsync(AppSettings connection)
    {
        if (IsDemo) return new("printer.local", true, connection.VideoDirectory, "demo-revision", true, "demo", true);
        return await new ConfigurationService(new WslService(new ProcessRunner(), connection)).ReadAsync();
    }

    public async Task ApplySettingsAsync(AppSettings updated, ConfigurationChange? change = null)
    {
        if (IsBusy) throw new InvalidOperationException("Wait for the current operation to finish before saving settings.");
        if (updated.Validate() is { } validation) throw new ArgumentException(validation);
        if (change is not null)
        {
            var modeWarning = change.CleanupDryRun switch
            {
                false => "REAL DELETION: dry run will be disabled. The existing cleanup service may immediately delete printer videos if its threshold is reached. This mode stays enabled for future cycles. Verify your backups first.",
                true => "Cleanup will be switched to dry-run mode. Deletions already accepted by the printer cannot be undone.",
                _ => "Cleanup mode will be preserved."
            };
            if (!confirm("Apply these settings to both Docker services?\n\n" + modeWarning + "\n\nServices may be recreated and a download interrupted. Existing PC videos stay in their folder. A private configuration backup will be kept in WSL."))
                throw new InvalidOperationException("Service configuration change canceled.");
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
        Logs.Clear(); activeErrors.Clear(); LastError = ""; LogsConnected = false;
        UsbEstimateText = "Total storage usage: not estimated";
        UsbEstimateDetail = "Timelapse size is only part of total printer storage usage.";
        RaiseDashboard(); RaiseStorage(); Raise(nameof(VideoPath)); Raise(nameof(ComposePath)); Raise(nameof(RefreshText));
        Raise(nameof(LastSyncText)); Raise(nameof(LastCheckText)); Raise(nameof(LogCountText));
        Start();
    }

    private void UpdateError(string source, string? error)
    {
        activeErrors.Update(source, error);
        LastError = activeErrors.Message;
    }

    public void ReportError(Exception error)
    {
        if (!dispatcher.CheckAccess()) { _ = dispatcher.InvokeAsync(() => ReportError(error)); return; }
        UpdateError("operation", SecretRedactor.Redact(error.Message));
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
        // Historical log errors stay in the log, not in the current-problem banner.
        Raise(nameof(LogCountText));
    }
    private bool FilterLog(object item)
    {
        if (item is not LogEntry entry) return false;
        var service = ServiceFilter switch { "Sync" => ServiceNames.Sync, "Cleanup" => ServiceNames.Cleanup, "Application" => "app", _ => null };
        return (service is null || entry.Service == service) && (SearchText.Length == 0 || entry.Formatted.Contains(SearchText, StringComparison.CurrentCultureIgnoreCase));
    }
    private void RefreshFilter() { LogsView.Refresh(); Raise(nameof(LogCountText)); }
    private string VisibleLogs() => string.Join(Environment.NewLine, LogsView.Cast<LogEntry>().Select(x => x.Formatted));
    private void OpenFolder()
    {
        try
        {
            if (!Directory.Exists(Settings.VideoDirectory)) throw new DirectoryNotFoundException("The video folder does not exist. Check Settings.");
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
        foreach (var property in new[] { nameof(RemoteSize), nameof(RemoteCount), nameof(RemoteUnknown), nameof(IsReadingRemote), nameof(QuotaPercent), nameof(QuotaText), nameof(RemoteReadText), nameof(RemoteError), nameof(LocalSize), nameof(LocalCount), nameof(DiskFree), nameof(LocalError) }) Raise(property);
    }
}
