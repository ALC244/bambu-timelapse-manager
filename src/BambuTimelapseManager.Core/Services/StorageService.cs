using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Parsing;

namespace BambuTimelapseManager.Core.Services;

public interface IStorageService
{
    Task<RemoteStorageSnapshot> ReadRemoteAsync(CancellationToken cancellationToken);
    Task<LocalStorageSnapshot> ReadLocalAsync(CancellationToken cancellationToken);
    Task<UsbEstimate> EstimateUsbAsync(CancellationToken cancellationToken);
}

public sealed class StorageService(WslService wsl, AppSettings settings) : IStorageService
{
    public async Task<RemoteStorageSnapshot> ReadRemoteAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var result = await wsl.QueryAsync("storage", cancellationToken).ConfigureAwait(false);
            var entries = FtpListingParser.Parse(result.RootElement.GetProperty("listing").GetString() ?? "")
                .Where(x => !x.IsDirectory && FtpListingParser.IsVideo(x.Name)).ToList();
            return new(entries.Sum(x => x.Size), entries.Count, DateTimeOffset.Now, null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(null, null, DateTimeOffset.Now, SecretRedactor.Redact(error.Message)); }
    }

    public Task<LocalStorageSnapshot> ReadLocalAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        long? free = null;
        try
        {
            var root = Path.GetPathRoot(settings.VideoDirectory);
            if (root is not null) free = new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { }
        try
        {
            if (!Directory.Exists(settings.VideoDirectory))
                return new LocalStorageSnapshot(null, null, free, "Dossier de sauvegarde introuvable.");
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint, ReturnSpecialDirectories = false };
            long bytes = 0;
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(settings.VideoDirectory, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!FtpListingParser.IsVideo(path)) continue;
                bytes = checked(bytes + new FileInfo(path).Length);
                count++;
            }
            return new LocalStorageSnapshot(bytes, count, free, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        { return new LocalStorageSnapshot(null, null, free, "Impossible de parcourir entièrement le dossier de sauvegarde."); }
    }, cancellationToken);

    public async Task<UsbEstimate> EstimateUsbAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var document = await wsl.QueryAsync("estimate", cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            return new(root.GetProperty("bytes").GetInt64(), root.GetProperty("files").GetInt32(),
                root.GetProperty("directories").GetInt32(), root.GetProperty("complete").GetBoolean(),
                root.TryGetProperty("error", out var error) ? error.GetString() : null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(null, null, null, false, SecretRedactor.Redact(error.Message)); }
    }
}
