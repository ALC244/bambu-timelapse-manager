namespace BambuTimelapseManager.Core.Models;

public static class ServiceNames
{
    public const string Sync = "bambu-timelapse-sync";
    public const string Cleanup = "bambu-storage-cleanup";
    public static readonly string[] All = [Sync, Cleanup];
}

public sealed record ContainerStatus(string Service, string Name, string State, string Health,
    string Status, string RunningFor, DateTimeOffset? StartedAt = null)
{
    public bool IsRunning => State.Equals("running", StringComparison.OrdinalIgnoreCase);
}

public sealed record RuntimeSnapshot(bool WslAvailable, bool DockerAvailable,
    IReadOnlyList<ContainerStatus> Containers, bool? DryRun, string PrinterHost,
    string? DockerVersion, string? Error);

public sealed record FtpEntry(string Name, long Size, bool IsDirectory);
public sealed record RemoteStorageSnapshot(long? Bytes, int? Count, DateTimeOffset CheckedAt, string? Error);
public sealed record LocalStorageSnapshot(long? Bytes, int? Count, long? FreeBytes, string? Error);
public sealed record UsbEstimate(long? Bytes, int? Files, int? Directories, bool Complete, string? Error);

public enum DockerAction { Start, Stop, Restart, SyncNow, CheckStorage }
public enum LogLevel { Info, Success, Warning, Error }
public sealed record LogEntry(DateTimeOffset Timestamp, string Service, LogLevel Level, string Message)
{
    public string DisplayService => Service switch
    {
        ServiceNames.Sync => "SYNC",
        ServiceNames.Cleanup => "CLEANUP",
        _ => "APP"
    };
    public string LocalTime => Timestamp.LocalDateTime.ToString("HH:mm:ss");
    public string Formatted => $"{Timestamp.LocalDateTime:yyyy-MM-dd HH:mm:ss} [{DisplayService}] {Message}";
}
