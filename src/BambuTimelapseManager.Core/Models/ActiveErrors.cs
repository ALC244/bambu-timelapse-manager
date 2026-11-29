namespace BambuTimelapseManager.Core.Models;

// Each probe clears only its own error after recovery.
public sealed class ActiveErrors
{
    private readonly Dictionary<string, string> errors = new();
    public string Message => errors.Values.LastOrDefault() ?? "";
    public void Update(string source, string? message)
    {
        errors.Remove(source);
        if (!string.IsNullOrEmpty(message)) errors[source] = message;
    }
    public void Clear() => errors.Clear();
}
