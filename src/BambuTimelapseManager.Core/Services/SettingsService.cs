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
            // Preserve v0.1/v0.2 preferences when migrating the UI to English.
            if (settings is not null) settings = settings with { Theme = settings.Theme switch
                { "Sombre" => "Dark", "Clair" => "Light", _ => settings.Theme } };
            if (settings is null || settings.Validate() is not null) throw new JsonException();
            return new(settings, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return new(new(), "Settings are unreadable or invalid. Defaults were loaded; the existing file was kept."); }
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
