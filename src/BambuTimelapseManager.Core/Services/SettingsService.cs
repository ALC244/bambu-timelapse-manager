using System.Text.Json;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Services;

public sealed record SettingsLoadResult(AppSettings Settings, string? Warning);

public sealed class SettingsService
{
    public string FilePath { get; }
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public SettingsService(string? filePath = null) => FilePath = filePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BambuTimelapseManager", "settings.json");

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(FilePath)) return new(new(), null);
        try
        {
            var json = await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, Options);
            if (settings is null || settings.Validate() is not null) throw new JsonException();
            return new(settings, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return new(new(), "Paramètres illisibles ou invalides : valeurs par défaut chargées. Le fichier existant est conservé."); }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (settings.Validate() is { } error) throw new ArgumentException(error);
        var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath))!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, "settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(settings, Options), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
