using System.Globalization;
using System.Text.RegularExpressions;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Parsing;

public static partial class LogParser
{
    [GeneratedRegex(@"\x1B\[[0-?]*[ -/]*[@-~]")]
    private static partial Regex Ansi();
    [GeneratedRegex(@"(?<stamp>\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2}))\s*")]
    private static partial Regex Timestamp();
    [GeneratedRegex(@"(\.\d{7})\d+(?=Z|[+-])")]
    private static partial Regex Nanoseconds();

    public static LogEntry Parse(string raw, DateTimeOffset? receivedAt = null)
    {
        var message = SecretRedactor.Redact(Ansi().Replace(raw, "")).Trim();
        var service = message.Contains("bambu-storage-cleanup", StringComparison.OrdinalIgnoreCase) || message.Contains("[CLEANUP]", StringComparison.OrdinalIgnoreCase)
            ? ServiceNames.Cleanup : message.Contains("bambu-timelapse-sync", StringComparison.OrdinalIgnoreCase) || message.Contains("[SYNC]", StringComparison.OrdinalIgnoreCase)
                ? ServiceNames.Sync : "app";
        var pipe = message.IndexOf('|');
        if (pipe >= 0 && pipe < 100) message = message[(pipe + 1)..].Trim();
        var match = Timestamp().Match(message);
        var timestamp = receivedAt ?? DateTimeOffset.Now;
        if (match.Success && DateTimeOffset.TryParse(Nanoseconds().Replace(match.Groups["stamp"].Value, "$1"),
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
        {
            timestamp = parsed;
            message = message.Remove(match.Index, match.Length).Trim();
        }
        var lower = message.ToLowerInvariant();
        var level = new[] { "error", "exception", "failed", "failure", "denied", "interrupted", "unhealthy", "erreur", "échec" }.Any(lower.Contains) ? LogLevel.Error
            : new[] { "warning", "warn", "retry", "skipped", "reconnect" }.Any(lower.Contains) ? LogLevel.Warning
            : new[] { "connected", "downloaded", "complete", "nothing to do", "below threshold", "healthy", "synchronisation terminée" }.Any(lower.Contains) ? LogLevel.Success
            : LogLevel.Info;
        return new(timestamp, service, level, message);
    }

    public static bool IsSyncCompleted(LogEntry entry) => entry.Service == ServiceNames.Sync &&
        new[] { "nothing to do", "sync complete", "synchronisation terminée", "next sync", "sleeping", "no new", "downloaded", "copied" }
            .Any(x => entry.Message.Contains(x, StringComparison.OrdinalIgnoreCase)) && entry.Level != LogLevel.Error;

    public static bool IsStorageCheck(LogEntry entry) => entry.Service == ServiceNames.Cleanup &&
        new[] { "timelapses:", "below threshold", "remaining:" }.Any(x => entry.Message.Contains(x, StringComparison.OrdinalIgnoreCase));
}
