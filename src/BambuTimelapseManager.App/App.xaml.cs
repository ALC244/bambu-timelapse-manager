using System.Text.Json;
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
        DispatcherUnhandledException += (_, args) =>
        {
            if (MainWindow?.DataContext is MainViewModel model) model.ReportError(args.Exception);
            else MessageBox.Show("L’application n’a pas pu démarrer. " + args.Exception.GetType().Name, "Bambu Timelapse Manager");
            args.Handled = true;
        };
        try
        {
            var settingsPath = ArgumentValue(e.Args, "--settings");
            var settingsService = new SettingsService(settingsPath);
            var loaded = await settingsService.LoadAsync();
            var demo = e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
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
                message => MessageBox.Show(MainWindow, message, "Confirmer l’action", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
            var window = new MainWindow(model);
            MainWindow = window;
            window.Show();
            if (loaded.Warning is { } warning) model.AddNotice(warning);
            model.Start();
            if (e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase)) window.WindowState = WindowState.Minimized;
        }
        catch (Exception error)
        {
            MessageBox.Show("Impossible de démarrer l’application.\n\n" + error.Message, "Bambu Timelapse Manager", MessageBoxButton.OK, MessageBoxImage.Error);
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
