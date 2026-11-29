using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BambuTimelapseManager.App.ViewModels;
using BambuTimelapseManager.App.Views;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Services;

namespace BambuTimelapseManager.App.Infrastructure;

/// <summary>Render the real WPF views with fixed demo settings, without capturing the user's desktop.</summary>
public sealed class DocumentationCapture : IDisposable
{
    private readonly StringWriter errors = new(CultureInfo.InvariantCulture);
    private readonly TextWriterTraceListener listener;
    private readonly SourceLevels previousLevel;

    public DocumentationCapture()
    {
        listener = new(errors);
        previousLevel = PresentationTraceSources.DataBindingSource.Switch.Level;
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
    }

    public async Task SaveAsync(MainWindow window, MainViewModel model, string directory)
    {
        if (!model.IsDemo) throw new InvalidOperationException("Documentation capture requires demo mode.");
        Directory.CreateDirectory(directory);
        await IdleAsync(window);

        // Exercise renamed filter values against the simulated log stream.
        model.SearchText = "threshold";
        if (model.LogsView.Cast<LogEntry>().Count() != 1) throw new InvalidOperationException("Log search regression.");
        model.SearchText = "";
        model.ServiceFilter = "Cleanup";
        if (model.LogsView.Cast<LogEntry>().Count() != 2) throw new InvalidOperationException("Service filter regression.");
        model.ServiceFilter = "All services";
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "dashboard.png"));

        var settingsModel = new SettingsViewModel(model.Settings, model.ReadConfigurationAsync, (_, _) => Task.CompletedTask);
        var settingsWindow = new SettingsWindow(settingsModel) { Owner = window };
        settingsWindow.Show();
        await IdleAsync(settingsWindow);
        if (settingsModel.IsSaving || settingsModel.Error.Length > 0 || settingsModel.PrinterHost != "printer.local")
            throw new InvalidOperationException("Demo configuration did not load correctly.");
        if (settingsModel.CleanupDryRun != true || !settingsModel.EffectiveUserInfo.Contains("demo"))
            throw new InvalidOperationException("Cleanup mode or effective WSL user did not load.");
        SaveContent(settingsWindow, Path.Combine(directory, "settings.png"));
        settingsWindow.Close();

        ConfigurationChange? requestedChange = null;
        var modeModel = new SettingsViewModel(model.Settings, model.ReadConfigurationAsync,
            (_, change) => { requestedChange = change; return Task.CompletedTask; });
        modeModel.LoadCommand.Execute(null);
        await IdleAsync(window);
        modeModel.CleanupDryRun = false;
        modeModel.SaveCommand.Execute(null);
        await IdleAsync(window);
        if (requestedChange?.CleanupDryRun != false) throw new InvalidOperationException("Cleanup switch did not send an explicit mode change.");
        string? confirmationText = null;
        var preferencesPath = Path.Combine(directory, "canceled-settings.json");
        var cancelModel = new MainViewModel(model.Settings, true, new SettingsService(preferencesPath), window.Dispatcher,
            message => { confirmationText = message; return false; });
        try
        {
            await cancelModel.ApplySettingsAsync(model.Settings, requestedChange);
            throw new InvalidOperationException("Canceled cleanup change was accepted.");
        }
        catch (InvalidOperationException error) when (error.Message == "Service configuration change canceled.") { }
        if (File.Exists(preferencesPath) || confirmationText?.Contains("REAL DELETION") != true)
            throw new InvalidOperationException("Cleanup activation confirmation regression.");

        ThemeService.Apply("Light");
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "dashboard-light.png"));
        model.ReportError(new InvalidOperationException("Demo: printer unavailable. This banner shows current issues; historical errors remain in the logs."));
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "connection-warning-light.png"));
        ThemeService.Apply("Dark");
        await IdleAsync(window);
        SaveContent(window, Path.Combine(directory, "connection-warning.png"));

        var confirmation = new ConfirmationWindow(confirmationText!) { Owner = window };
        confirmation.Show();
        await IdleAsync(confirmation);
        SaveContent(confirmation, Path.Combine(directory, "cleanup-confirmation.png"));
        confirmation.Close();

        await VerifyStoppedServicesAsync(window, model, directory);

        listener.Flush();
        if (errors.GetStringBuilder().Length > 0)
            throw new InvalidOperationException("WPF binding validation failed: " + errors);
    }

    private static Task IdleAsync(Window window) => window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle).Task;

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!condition()) await Task.Delay(20, timeout.Token);
    }

    private static async Task VerifyStoppedServicesAsync(MainWindow window, MainViewModel original, string directory)
    {
        var storage = new CaptureStorage();
        var model = new MainViewModel(original.Settings, true,
            new SettingsService(Path.Combine(directory, "unused-settings.json")), window.Dispatcher, _ => true, storage);
        window.DataContext = model;
        try
        {
            model.Start();
            await WaitUntilAsync(() => model.IsReadingRemote && storage.RemoteCalls == 1);
            model.StopCommand.Execute(null);
            await WaitUntilAsync(() => !model.IsBusy && !model.SyncService.Running);
            if (!storage.ReadCanceled || !model.PrinterScansPaused || model.IsReadingRemote || model.EstimateCommand.CanExecute(null))
                throw new InvalidOperationException("Stopping demo services did not pause/cancel printer work.");
            // A provider that ignores cancellation must not publish its stale result.
            storage.Pending.TrySetResult(new(99_000_000_000, 999, DateTimeOffset.Now, null));
            await WaitUntilAsync(() => model.LocalSize != "Unknown");
            if (model.RemoteSize != "Paused") throw new InvalidOperationException("A late read replaced the paused state.");
            var calls = storage.RemoteCalls;
            var localCalls = storage.LocalCalls;
            model.RefreshCommand.Execute(null);
            await WaitUntilAsync(() => storage.LocalCalls > localCalls);
            if (storage.RemoteCalls != calls || !model.LogConnectionText.StartsWith("Paused"))
                throw new InvalidOperationException("Refresh or log reconnect continued contacting stopped services.");
            await IdleAsync(window);
            SaveContent(window, Path.Combine(directory, "services-stopped.png"));

            storage.Hold = false;
            storage.Fail = true;
            model.StartCommand.Execute(null);
            await WaitUntilAsync(() => model.SyncService.Running && model.HasError && !model.IsBusy && !model.IsReadingRemote);
            if (model.PrinterScansPaused || !model.RemoteUnknown || !model.EstimateCommand.CanExecute(null))
                throw new InvalidOperationException("Printer monitoring did not resume correctly.");
            await IdleAsync(window);
            SaveContent(window, Path.Combine(directory, "ftps-unavailable.png"));
            storage.Fail = false;
            model.RefreshCommand.Execute(null);
            await WaitUntilAsync(() => model.RemoteSize == "8.46 GB" && !model.HasError);
        }
        finally
        {
            storage.Pending.TrySetCanceled();
            await model.StopAsync();
            window.DataContext = original;
        }
    }

    private sealed class CaptureStorage : IStorageService
    {
        private readonly DemoStorageService inner = new();
        public TaskCompletionSource<RemoteStorageSnapshot> Pending { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RemoteCalls { get; private set; }
        public int LocalCalls { get; private set; }
        public bool ReadCanceled { get; private set; }
        public bool Hold { get; set; } = true;
        public bool Fail { get; set; }
        public async Task<RemoteStorageSnapshot> ReadRemoteAsync(CancellationToken token)
        {
            RemoteCalls++;
            if (!Hold) return Fail ? new(null, null, DateTimeOffset.Now, "Demo: printer unavailable.") : await inner.ReadRemoteAsync(token);
            using var registration = token.Register(() => ReadCanceled = true);
            return await Pending.Task;
        }
        public Task<LocalStorageSnapshot> ReadLocalAsync(CancellationToken token)
        {
            LocalCalls++;
            return inner.ReadLocalAsync(token);
        }
        public Task<UsbEstimate> EstimateUsbAsync(CancellationToken token) => inner.EstimateUsbAsync(token);
    }

    private static void SaveContent(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var width = (int)Math.Ceiling(content.ActualWidth + 48);
        var height = (int)Math.Ceiling(content.ActualHeight + 48);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
            context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill }, null,
                new Rect(24, 24, content.ActualWidth, content.ActualHeight));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    public void Dispose()
    {
        PresentationTraceSources.DataBindingSource.Listeners.Remove(listener);
        PresentationTraceSources.DataBindingSource.Switch.Level = previousLevel;
        listener.Dispose();
        errors.Dispose();
    }
}
