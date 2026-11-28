using System.Text.Json;
using System.Text.RegularExpressions;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Services;

public sealed record PrinterConfiguration(string PrinterHost, bool HasAccessCode, string VideoDirectory, string Revision);

// Never persist or log this transient object. An empty access code preserves the existing one.
public sealed class ConfigurationChange(AppSettings settings, string printerHost, string accessCode, string revision)
{
    public AppSettings Settings { get; } = settings;
    public string PrinterHost { get; } = printerHost;
    public string AccessCode { get; } = accessCode;
    public string Revision { get; } = revision;
    public override string ToString() => "Modification de configuration (code d’accès masqué)";
    public string? Validate()
    {
        if (!Regex.IsMatch(PrinterHost, @"^[A-Za-z0-9][A-Za-z0-9.-]{0,252}$")) return "Indiquez une IP ou un nom d’hôte valide.";
        if (AccessCode.Length > 0 && !Regex.IsMatch(AccessCode, @"^[A-Za-z0-9]{8,64}$")) return "Le nouveau code doit contenir 8 à 64 caractères alphanumériques.";
        if (string.IsNullOrEmpty(Revision)) return "Chargez d’abord la configuration Docker existante.";
        return Settings.Validate();
    }
}

public sealed class ConfigurationService(WslService wsl)
{
    public async Task<PrinterConfiguration> ReadAsync(CancellationToken token = default)
    {
        using var document = await wsl.QueryAsync("configuration", token).ConfigureAwait(false);
        var root = document.RootElement;
        return new(root.GetProperty("printerHost").GetString() ?? "", root.GetProperty("hasAccessCode").GetBoolean(),
            root.GetProperty("videoDirectory").GetString() ?? "", root.GetProperty("revision").GetString() ?? "");
    }
    public async Task ApplyAsync(ConfigurationChange change, CancellationToken token = default)
    {
        if (change.Validate() is { } error) throw new ArgumentException(error);
        var input = JsonSerializer.Serialize(new { printerHost = change.PrinterHost, accessCode = change.AccessCode,
            videoDirectory = change.Settings.VideoDirectory, revision = change.Revision });
        using var result = await wsl.QueryAsync("configure", token, input).ConfigureAwait(false);
    }
    public async Task<string?> DiscoverDirectoryAsync(CancellationToken token = default)
    {
        using var document = await wsl.QueryAsync("discover", token).ConfigureAwait(false);
        return document.RootElement.GetProperty("composeDirectory").GetString();
    }
}
