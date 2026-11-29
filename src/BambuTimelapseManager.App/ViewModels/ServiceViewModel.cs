using BambuTimelapseManager.App.Infrastructure;
using BambuTimelapseManager.Core.Models;

namespace BambuTimelapseManager.App.ViewModels;

public sealed class ServiceViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;
    public string Title => Name == ServiceNames.Sync ? "Timelapse Sync" : "Storage Cleanup";
    public string Description => Name == ServiceNames.Sync ? "Hourly timelapse sync" : "Hourly storage check";
    private string status = "Unknown";
    public string Status { get => status; private set => Set(ref status, value); }
    private string detail = "Waiting for WSL…";
    public string Detail { get => detail; private set => Set(ref detail, value); }
    private string health = "Healthcheck: unknown";
    public string Health { get => health; private set => Set(ref health, value); }
    private bool running;
    public bool Running { get => running; private set => Set(ref running, value); }
    private bool problem;
    public bool Problem { get => problem; private set => Set(ref problem, value); }

    public void Update(ContainerStatus? container, bool dockerAvailable)
    {
        Running = container?.IsRunning == true;
        Problem = container?.Health == "unhealthy" || container?.State is "dead" or "restarting";
        Status = !dockerAvailable ? "Unknown" : container is null ? "Missing" : Running ? "Running" : container.State switch
        { "exited" => "Stopped", "paused" => "Paused", "restarting" => "Restarting", "created" => "Created", _ => container.State };
        if (Running && container?.StartedAt is { } started)
        {
            var uptime = DateTimeOffset.Now - started;
            Detail = "Running for " + (uptime.TotalDays >= 1 ? $"{(int)uptime.TotalDays} d {uptime.Hours} h" :
                uptime.TotalHours >= 1 ? $"{(int)uptime.TotalHours} h {uptime.Minutes:00} min" : $"{Math.Max(0, (int)uptime.TotalMinutes)} min");
        }
        else Detail = dockerAvailable ? container?.Status ?? "Container not found in this Compose project" : "Docker connection unavailable";
        Health = !dockerAvailable ? "Healthcheck: unknown" : container?.Health switch
        { "healthy" => "Healthcheck: healthy", "unhealthy" => "Healthcheck: unhealthy", "starting" => "Healthcheck: starting", _ => "No healthcheck configured" };
    }
}
