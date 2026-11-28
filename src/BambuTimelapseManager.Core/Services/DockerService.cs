using System.Text.Json;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Parsing;

namespace BambuTimelapseManager.Core.Services;

public interface IDockerService
{
    Task<RuntimeSnapshot> GetSnapshotAsync(CancellationToken cancellationToken);
    Task ExecuteAsync(DockerAction action, CancellationToken cancellationToken);
}

public sealed class DockerService(WslService wsl) : IDockerService
{
    private readonly SemaphoreSlim actionGate = new(1, 1);

    public async Task<RuntimeSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        if (!await wsl.IsAvailableAsync(cancellationToken).ConfigureAwait(false))
            return new(false, false, [], null, "", null, "WSL indisponible : vérifiez la distribution et le répertoire Compose dans les paramètres.");
        try
        {
            using var document = await wsl.QueryAsync("status", cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            if (!root.GetProperty("dockerAvailable").GetBoolean())
                return new(true, false, [], null, "", null, "Docker est arrêté ou inaccessible dans WSL.");
            var containers = DockerOutputParser.Parse(root.GetProperty("composeJson").GetString() ?? "").ToList();
            bool? dryRun = null;
            foreach (var meta in root.GetProperty("metadata").EnumerateArray())
            {
                var service = meta.GetProperty("service").GetString();
                var index = containers.FindIndex(x => x.Service == service);
                if (index >= 0 && DateTimeOffset.TryParse(meta.GetProperty("startedAt").GetString(), out var started))
                    containers[index] = containers[index] with { StartedAt = started };
                if (service == ServiceNames.Cleanup && bool.TryParse(meta.GetProperty("dryRun").GetString(), out var mode)) dryRun = mode;
            }
            return new(true, true, containers, dryRun, root.GetProperty("printerHost").GetString() ?? "",
                root.GetProperty("dockerVersion").GetString(), null);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return new(true, false, [], null, "", null, SecretRedactor.Redact(error.Message)); }
    }

    public async Task ExecuteAsync(DockerAction action, CancellationToken cancellationToken)
    {
        if (!await actionGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("Une action Docker est déjà en cours.");
        try
        {
            var operation = action switch
            {
                DockerAction.Start => "start", DockerAction.Stop => "stop", DockerAction.Restart => "restart",
                DockerAction.SyncNow => "sync", DockerAction.CheckStorage => "check", _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            using var result = await wsl.QueryAsync(operation, cancellationToken).ConfigureAwait(false);
        }
        finally { actionGate.Release(); }
    }
}
