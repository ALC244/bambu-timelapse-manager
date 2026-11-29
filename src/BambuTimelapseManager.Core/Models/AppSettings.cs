namespace BambuTimelapseManager.Core.Models;

public sealed record AppSettings
{
    public string WslDistribution { get; init; } = "Debian";
    public string WslUser { get; init; } = "";
    public string ComposeDirectory { get; init; } = "";
    public string VideoDirectory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Bambu Timelapses");
    public int RefreshSeconds { get; init; } = 5;
    public string Theme { get; init; } = "Dark";
    public bool StartWithWindows { get; init; }
    public bool MinimizeToTray { get; init; } = true;
    public const long QuotaBytes = 30_000_000_000;
    public const long TargetBytes = 10_000_000_000;

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(WslDistribution) || WslDistribution.Any(char.IsControl))
            return "Enter a valid WSL distribution.";
        if (WslUser is null || WslUser.Any(char.IsControl))
            return "Enter a valid WSL user.";
        if (string.IsNullOrWhiteSpace(ComposeDirectory) || !ComposeDirectory.StartsWith('/') || ComposeDirectory.Any(char.IsControl))
            return "The Compose directory must be an absolute Linux path.";
        if (string.IsNullOrWhiteSpace(VideoDirectory) || !Path.IsPathFullyQualified(VideoDirectory) || VideoDirectory.Any(char.IsControl))
            return "The video folder must be an absolute Windows path.";
        if (RefreshSeconds is < 5 or > 300)
            return "The refresh interval must be between 5 and 300 seconds.";
        if (Theme is not ("Dark" or "Light"))
            return "Choose the Dark or Light theme.";
        return null;
    }
}
