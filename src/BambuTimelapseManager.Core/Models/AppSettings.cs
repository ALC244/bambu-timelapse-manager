namespace BambuTimelapseManager.Core.Models;

public sealed record AppSettings
{
    public string WslDistribution { get; init; } = "Debian";
    public string WslUser { get; init; } = "";
    public string ComposeDirectory { get; init; } = "";
    public string VideoDirectory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Bambu Timelapses");
    public int RefreshSeconds { get; init; } = 5;
    public string Theme { get; init; } = "Sombre";
    public bool StartWithWindows { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public const long QuotaBytes = 30_000_000_000;
    public const long TargetBytes = 10_000_000_000;

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(WslDistribution) || WslDistribution.Any(char.IsControl))
            return "Indiquez une distribution WSL valide.";
        if (WslUser is null || WslUser.Any(char.IsControl))
            return "Indiquez un utilisateur WSL valide.";
        if (string.IsNullOrWhiteSpace(ComposeDirectory) || !ComposeDirectory.StartsWith('/') || ComposeDirectory.Any(char.IsControl))
            return "Le répertoire Compose doit être un chemin Linux absolu.";
        if (string.IsNullOrWhiteSpace(VideoDirectory) || !Path.IsPathFullyQualified(VideoDirectory) || VideoDirectory.Any(char.IsControl))
            return "Le dossier des vidéos doit être un chemin Windows absolu.";
        if (RefreshSeconds is < 5 or > 300)
            return "La fréquence doit être comprise entre 5 et 300 secondes.";
        if (Theme is not ("Sombre" or "Clair"))
            return "Choisissez le thème Sombre ou Clair.";
        return null;
    }
}
