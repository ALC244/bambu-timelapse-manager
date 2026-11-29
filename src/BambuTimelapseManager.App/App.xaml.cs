using System.Text.Json;
using System.Globalization;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows;
using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.App.ViewModels;
using BambuTimelapseManager.App.Views;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Services;

namespace BambuTimelapseManager.App;

public partial class App : System.Windows.Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("en-GB");
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-GB");
        var screenshotDirectory = ArgumentValue(e.Args, "--screenshots");
        using var capture = screenshotDirectory is not null ? new DocumentationCapture() : null;
        DispatcherUnhandledException += (_, args) =>
        {
            if (MainWindow?.DataContext is MainViewModel model) model.ReportError(args.Exception);
            else MessageBox.Show("The application could not start. " + args.Exception.GetType().Name, "Bambu Timelapse Manager");
            args.Handled = true;
        };
        try
        {
            var settingsPath = ArgumentValue(e.Args, "--settings");
            var settingsService = new SettingsService(settingsPath);
            var demo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
            if (screenshotDirectory is not null && !demo) throw new ArgumentException("Use --demo with --screenshots. Real settings cannot be captured.");
            var loaded = screenshotDirectory is not null
                ? new SettingsLoadResult(new AppSettings { ComposeDirectory = "/home/demo/docker/bambu-timelapse-sync", VideoDirectory = @"C:\Timelapses", Theme = "Dark" }, null)
                : await settingsService.LoadAsync();
            if (screenshotDirectory is not null) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            if (demo && !File.Exists(settingsService.FilePath)) loaded = loaded with { Settings = loaded.Settings with { VideoDirectory = @"C:\Timelapses" } };
            if (demo && string.IsNullOrEmpty(loaded.Settings.ComposeDirectory))
                loaded = loaded with { Settings = loaded.Settings with { ComposeDirectory = "/home/demo/docker/bambu-timelapse-sync" } };
            if (!demo && string.IsNullOrEmpty(loaded.Settings.ComposeDirectory))
            {
                try
                {
                    var directory = await new ConfigurationService(new WslService(new ProcessRunner(), loaded.Settings)).DiscoverDirectoryAsync();
                    if (directory is not null)
                    {
                        var discovered = loaded.Settings with { ComposeDirectory = directory };
                        var connection = await new ConfigurationService(new WslService(new ProcessRunner(), discovered)).ReadAsync();
                        discovered = discovered with { VideoDirectory = connection.VideoDirectory };
                        if (ArgumentValue(e.Args, "--diagnostics") is null) await settingsService.SaveAsync(discovered);
                        loaded = loaded with { Settings = discovered };
                    }
                }
                catch (Exception) { /* First-run setup remains available when discovery fails. */ }
            }
            if (ArgumentValue(e.Args, "--diagnostics") is { } diagnosticPath)
            {
                await WriteDiagnosticsAsync(loaded.Settings, demo, diagnosticPath);
                Shutdown(); return;
            }
            ThemeService.Apply(loaded.Settings.Theme);
            var model = new MainViewModel(loaded.Settings, demo, settingsService, Dispatcher,
                message => new ConfirmationWindow(message) { Owner = MainWindow }.ShowDialog() == true);
            var window = new MainWindow(model);
            MainWindow = window;
            window.Show();
            if (loaded.Warning is { } warning) model.AddNotice(warning);
            model.Start();
            if (screenshotDirectory is not null)
            {
                await capture!.SaveAsync(window, model, screenshotDirectory);
                await model.StopAsync();
                Shutdown(); return;
            }
            if (e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase)) window.WindowState = WindowState.Minimized;
        }
        catch (Exception error)
        {
            if (screenshotDirectory is not null)
            {
                Directory.CreateDirectory(screenshotDirectory);
                await File.WriteAllTextAsync(Path.Combine(screenshotDirectory, "capture-error.txt"), error.ToString());
            }
            else MessageBox.Show("The application could not start.\n\n" + error.Message, "Bambu Timelapse Manager", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    private static string? ArgumentValue(string[] arguments, string name)
    {
        var index = Array.FindIndex(arguments, x => x.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private static async Task WriteDiagnosticsAsync(AppSettings settings, bool demo, string path)
    {
        // Explicit local diagnostic mode, read-only. No Compose lifecycle actions.
        var wsl = new WslService(new ProcessRunner(), settings);
        IDockerService docker = demo ? new DemoDockerService() : new DockerService(wsl);
        IStorageService storage = demo ? new DemoStorageService() : new StorageService(wsl, settings);
        ILogService logs = demo ? new DemoLogService() : new LogService(wsl);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(85));
        var snapshotTask = docker.GetSnapshotAsync(timeout.Token);
        var remoteTask = storage.ReadRemoteAsync(timeout.Token);
        var localTask = storage.ReadLocalAsync(timeout.Token);
        var entries = new List<LogEntry>();
        using (var logTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token))
        {
            logTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            try { await logs.FollowAsync(entry => { lock (entries) if (entries.Count < 200) entries.Add(entry); return Task.CompletedTask; }, _ => { }, logTimeout.Token); }
            catch (OperationCanceledException) { }
        }
        var result = new { capturedAt = DateTimeOffset.Now, demo, runtime = await snapshotTask, remote = await remoteTask,
            local = await localTask, logs = entries.Select(x => x.Formatted).ToArray() };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    }
}
