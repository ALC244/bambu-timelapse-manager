using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.App.ViewModels;

public sealed class ServiceViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;
    public string Title => Name == ServiceNames.Sync ? "Timelapse Sync" : "Storage Cleanup";
    public string Description => Name == ServiceNames.Sync ? "Synchronisation toutes les heures" : "Contrôle du stockage toutes les heures";
    private string status = "Inconnu";
    public string Status { get => status; private set => Set(ref status, value); }
    private string detail = "En attente de WSL…";
    public string Detail { get => detail; private set => Set(ref detail, value); }
    private string health = "Healthcheck : inconnu";
    public string Health { get => health; private set => Set(ref health, value); }
    private bool running;
    public bool Running { get => running; private set => Set(ref running, value); }
    private bool problem;
    public bool Problem { get => problem; private set => Set(ref problem, value); }

    public void Update(ContainerStatus? container, bool dockerAvailable)
    {
        Running = container?.IsRunning == true;
        Problem = container?.Health == "unhealthy" || container?.State is "dead" or "restarting";
        Status = !dockerAvailable ? "Inconnu" : container is null ? "Absent" : Running ? "En cours" : container.State switch
        { "exited" => "Arrêté", "paused" => "En pause", "restarting" => "Redémarrage", "created" => "Créé", _ => container.State };
        if (Running && container?.StartedAt is { } started)
        {
            var uptime = DateTimeOffset.Now - started;
            Detail = "En service depuis " + (uptime.TotalDays >= 1 ? $"{(int)uptime.TotalDays} j {uptime.Hours} h" :
                uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours} h {uptime.Minutes:00} min" : $"{Math.Max(0, (int)uptime.TotalMinutes)} min");
        }
        else Detail = dockerAvailable ? container?.Status ?? "Conteneur non trouvé dans ce projet Compose" : "Connexion à Docker indisponible";
        Health = !dockerAvailable ? "Healthcheck : inconnu" : container?.Health switch
        { "healthy" => "Healthcheck : sain", "unhealthy" => "Healthcheck : en échec", "starting" => "Healthcheck : démarrage", _ => "Aucun healthcheck déclaré" };
    }
}
