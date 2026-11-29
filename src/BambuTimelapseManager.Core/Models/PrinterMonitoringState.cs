namespace BambuTimelapseManager.Core.Models;

// Cancel work on pause and reject results from an older monitoring session.
public sealed class PrinterMonitoringState : IDisposable
{
    private CancellationTokenSource? scope;
    public bool Enabled => scope is not null;
    public int Generation { get; private set; }
    public CancellationToken Token => scope?.Token ?? new CancellationToken(true);
    public static bool ShouldMonitor(RuntimeSnapshot? snapshot) => snapshot is { WslAvailable: true, DockerAvailable: true }
        && snapshot.Containers.Any(c => ServiceNames.All.Contains(c.Service) && c.IsRunning);
    public bool Update(bool enabled)
    {
        if (enabled == Enabled) return false;
        var previous = scope;
        scope = enabled ? new() : null;
        Generation++;
        previous?.Cancel();
        previous?.Dispose();
        return true;
    }
    public bool CanPublish(int generation) => Enabled && generation == Generation;
    public void Dispose() => Update(false);
}
