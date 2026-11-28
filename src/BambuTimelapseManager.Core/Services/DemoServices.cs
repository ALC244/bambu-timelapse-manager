using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Services;

public sealed class DemoDockerService : IDockerService
{
    private bool running = true;
    private DateTimeOffset started = DateTimeOffset.Now.AddHours(-3).AddMinutes(-24);
    public Task<RuntimeSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var containers = ServiceNames.All.Select(s => new ContainerStatus(s, s, running ? "running" : "exited",
            s == ServiceNames.Sync && running ? "healthy" : "", running ? "Up 3 hours" : "Exited", "", running ? started : null)).ToList();
        return Task.FromResult(new RuntimeSnapshot(true, true, containers, true, "printer.local", "démo", null));
    }
    public async Task ExecuteAsync(DockerAction action, CancellationToken cancellationToken)
    {
        await Task.Delay(650, cancellationToken);
        running = action != DockerAction.Stop;
        if (running) started = DateTimeOffset.Now;
    }
}

public sealed class DemoStorageService : IStorageService
{
    public Task<RemoteStorageSnapshot> ReadRemoteAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new RemoteStorageSnapshot(8_460_000_000, 42, DateTimeOffset.Now, null));
    public Task<LocalStorageSnapshot> ReadLocalAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new LocalStorageSnapshot(24_820_000_000, 128, 284_500_000_000, null));
    public async Task<UsbEstimate> EstimateUsbAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(800, cancellationToken);
        return new(16_700_000_000, 76, 8, true, null);
    }
}

public sealed class DemoLogService : ILogService
{
    public async Task FollowAsync(Func<LogEntry, Task> onEntry, Action<bool> onConnection, CancellationToken cancellationToken)
    {
        onConnection(true);
        var now = DateTimeOffset.Now;
        LogEntry[] seed = [
            new(now.AddMinutes(-12).AddSeconds(-4), ServiceNames.Sync, LogLevel.Info, "Starting up"),
            new(now.AddMinutes(-12).AddSeconds(-3), ServiceNames.Sync, LogLevel.Success, "Connected to printer"),
            new(now.AddMinutes(-12).AddSeconds(-1), ServiceNames.Sync, LogLevel.Success, "Nothing to do. Next sync in 3600 seconds."),
            new(now.AddMinutes(-8), ServiceNames.Cleanup, LogLevel.Info, "Timelapses: 8.46 GB"),
            new(now.AddMinutes(-8).AddSeconds(1), ServiceNames.Cleanup, LogLevel.Success, "Below threshold: nothing to delete"),
            new(now, "app", LogLevel.Info, "Démonstration : données simulées. Aucune commande WSL, Docker ou FTPS n’est exécutée.")
        ];
        foreach (var entry in seed) await onEntry(entry);
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            await onEntry(new(DateTimeOffset.Now, "app", LogLevel.Info, "Démonstration · services disponibles, prochain cycle dans moins d’une heure."));
        }
    }
}
