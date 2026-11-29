using System.Collections.ObjectModel;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Parsing;

namespace BambuTimelapseManager.Core.Services;

public interface ILogService
{
    Task FollowAsync(Func<LogEntry, Task> onEntry, Action<bool> onConnection, CancellationToken cancellationToken);
}

public sealed class LogService(WslService wsl) : ILogService
{
    public async Task FollowAsync(Func<LogEntry, Task> onEntry, Action<bool> onConnection, CancellationToken cancellationToken)
    {
        var delay = 2;
        while (!cancellationToken.IsCancellationRequested)
        {
            var received = false;
            try
            {
                await wsl.FollowLogsAsync(async line =>
                {
                    if (!received) { received = true; onConnection(true); delay = 2; }
                    await onEntry(LogParser.Parse(line)).ConfigureAwait(false);
                }, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                await onEntry(new(DateTimeOffset.Now, "app", LogLevel.Warning,
                    "Logs are unavailable. Reconnecting automatically. " + SecretRedactor.Redact(error.Message))).ConfigureAwait(false);
            }
            onConnection(false);
            await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken).ConfigureAwait(false);
            delay = Math.Min(delay * 2, 30);
        }
    }
}

public sealed class BoundedLogBuffer : ObservableCollection<LogEntry>
{
    private readonly HashSet<LogEntry> known = [];
    public int Capacity { get; }
    public BoundedLogBuffer(int capacity = 2000)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
    }
    public bool AddLine(LogEntry entry)
    {
        if (!known.Add(entry)) return false;
        while (Count >= Capacity)
        {
            known.Remove(this[0]);
            RemoveAt(0);
        }
        Add(entry);
        return true;
    }
    protected override void ClearItems() { known.Clear(); base.ClearItems(); }
}
