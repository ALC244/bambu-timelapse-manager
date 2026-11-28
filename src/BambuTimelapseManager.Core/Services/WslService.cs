using System.Reflection;
using System.Text.Json;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.Core.Services;

public sealed class WslService(IProcessRunner runner, AppSettings settings)
{
    private static readonly Lazy<string> Script = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BambuTimelapseManager.Core.Scripts.bridge.py")
            ?? throw new InvalidOperationException("Passerelle WSL absente de l’application.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    public ProcessRequest BuildRequest(params string[] command)
    {
        var arguments = new List<string> { "--distribution", settings.WslDistribution };
        if (!string.IsNullOrWhiteSpace(settings.WslUser)) arguments.AddRange(["--user", settings.WslUser]);
        if (!string.IsNullOrWhiteSpace(settings.ComposeDirectory)) arguments.AddRange(["--cd", settings.ComposeDirectory]);
        arguments.Add("--exec");
        arguments.AddRange(command);
        return new("wsl.exe", arguments);
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try { return (await runner.RunAsync(BuildRequest("true"), timeout.Token).ConfigureAwait(false)).ExitCode == 0; }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return false; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    public async Task<JsonDocument> QueryAsync(string operation, CancellationToken cancellationToken, string? input = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(operation == "configure" ? 180 : operation == "estimate" ? 90 : 70));
        ProcessResult result;
        try
        {
            result = await runner.RunAsync(BuildRequest("python3", "-u", "-c", Script.Value, operation) with { Input = input }, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Le délai de réponse WSL est dépassé."); }
        JsonDocument document;
        try { document = JsonDocument.Parse(result.Output); }
        catch (JsonException)
        {
            throw new InvalidOperationException("WSL n’a pas répondu : vérifiez la distribution, l’utilisateur, le chemin Compose et python3.");
        }
        if (document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String &&
            (result.ExitCode != 0 || operation != "estimate"))
        {
            var message = error.GetString() ?? "Erreur WSL.";
            document.Dispose();
            throw new InvalidOperationException(message);
        }
        if (result.ExitCode != 0)
        {
            document.Dispose();
            throw new InvalidOperationException("La commande WSL a échoué.");
        }
        return document;
    }

    public Task<int> FollowLogsAsync(Func<string, Task> onLine, CancellationToken cancellationToken) =>
        runner.StreamAsync(BuildRequest("python3", "-u", "-c", Script.Value, "logs"), onLine, cancellationToken);
}
