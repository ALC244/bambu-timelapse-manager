using System.Globalization;
using System.Text.RegularExpressions;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Parsing;

public static partial class FtpListingParser
{
    [GeneratedRegex(@"^(?<kind>[-dl])[rwxstST-]{9}[+@.]?\s+\d+\s+\S+\s+\S+\s+(?<size>\d+)\s+\S+\s+\d{1,2}\s+\S+\s+(?<name>.+)$")]
    private static partial Regex UnixLine();
    [GeneratedRegex(@"^(?<facts>(?:[A-Za-z][\w.-]*=[^;\r\n]*;)+)\s(?<name>.+)$")]
    private static partial Regex MlsdLine();

    public static IReadOnlyList<FtpEntry> Parse(string listing)
    {
        var entries = new List<FtpEntry>();
        foreach (var raw in listing.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith("total ", StringComparison.OrdinalIgnoreCase)) continue;
            var mlsd = MlsdLine().Match(line);
            if (mlsd.Success)
            {
                var facts = mlsd.Groups["facts"].Value.Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x[1], StringComparer.OrdinalIgnoreCase);
                facts.TryGetValue("type", out var type);
                if (type is "cdir" or "pdir" || type?.Contains("slink", StringComparison.OrdinalIgnoreCase) == true) continue;
                if (type is not ("file" or "dir")) throw new FormatException("Unrecognized MLSD entry type.");
                var size = 0L;
                if (type == "file" && (!facts.TryGetValue("size", out var value) || !long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out size)))
                    throw new FormatException("Missing or invalid MLSD file size.");
                entries.Add(new(mlsd.Groups["name"].Value, size, type == "dir"));
                continue;
            }
            var unix = UnixLine().Match(line);
            if (!unix.Success) throw new FormatException("Unrecognized FTPS listing format. Size is unknown.");
            if (unix.Groups["kind"].Value == "l") continue;
            entries.Add(new(unix.Groups["name"].Value,
                long.Parse(unix.Groups["size"].Value, CultureInfo.InvariantCulture), unix.Groups["kind"].Value == "d"));
        }
        return entries;
    }

    public static bool IsVideo(string name) => Path.GetExtension(name).ToLowerInvariant() is ".mp4" or ".avi" or ".mov" or ".mkv" or ".webm";
}
