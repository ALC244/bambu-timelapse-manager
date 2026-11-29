using System.Text.RegularExpressions;

namespace BambuTimelapseManager.Core.Parsing;

public static partial class SecretRedactor
{
    [GeneratedRegex("(?i)(\\b(?:ACCESS_CODE|PASSWORD|PASSWD|TOKEN|SECRET|API_KEY)\\b[\\\"']?\\s*[:=]\\s*)(?:\\\"[^\\\"]*\\\"|'[^']*'|[^\\s,;]+)")]
    private static partial Regex Assignment();
    [GeneratedRegex(@"(?i)(ftps?://)[^\s/@]+:[^\s/@]+@")]
    private static partial Regex UrlCredentials();
    [GeneratedRegex("(?i)(--user\\s+)(?:\\\"[^\\\"]*\\\"|'[^']*'|\\S+)")]
    private static partial Regex CurlUser();
    public static string Redact(string text) => CurlUser().Replace(
        UrlCredentials().Replace(Assignment().Replace(text, "$1[redacted]"), "$1[redacted]@"), "$1[redacted]");
}
