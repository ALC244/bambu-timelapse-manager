using System.Diagnostics;
using System.Text.Json;
using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Services;
using Xunit;

namespace BambuTimelapseManager.Tests;

internal sealed class StubRunner(Func<ProcessRequest, CancellationToken, Task<ProcessResult>> run) : IProcessRunner
{
    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken token) => run(request, token);
    public Task<int> StreamAsync(ProcessRequest request, Func<string, Task> onLine, CancellationToken token) => throw new NotSupportedException();
    public static StubRunner Reply(string json, int exitCode = 0, bool wslAvailable = true) => new((request, _) =>
        Task.FromResult(request.Arguments.Last() == "true" ? new ProcessResult(wslAvailable ? 0 : 1, "", "") : new ProcessResult(exitCode, json, "")));
}

public sealed class ServiceTests
{
    [Fact]
    public async Task WslUnavailableProducesUnknownContainers()
    {
        var service = new DockerService(new(StubRunner.Reply("", wslAvailable: false), new()));
        var result = await service.GetSnapshotAsync(default);
        Assert.False(result.WslAvailable); Assert.False(result.DockerAvailable); Assert.Empty(result.Containers); Assert.Null(result.DryRun);
    }
    [Fact]
    public async Task DockerStoppedDoesNotImplyWslFailure()
    {
        var service = new DockerService(new(StubRunner.Reply("{\"dockerAvailable\":false,\"error\":\"Docker daemon not running\"}"), new()));
        var result = await service.GetSnapshotAsync(default);
        Assert.True(result.WslAvailable); Assert.False(result.DockerAvailable); Assert.NotNull(result.Error);
    }
    [Fact]
    public async Task DetectsActiveCleanupAndStartTime()
    {
        var reply = JsonSerializer.Serialize(new { dockerAvailable = true, dockerVersion = "27", printerHost = "printer.example",
            composeJson = "{\"Service\":\"bambu-storage-cleanup\",\"State\":\"running\"}",
            metadata = new[] { new { service = ServiceNames.Cleanup, dryRun = "false", startedAt = "2026-11-28T20:00:00Z" } } });
        var result = await new DockerService(new(StubRunner.Reply(reply), new())).GetSnapshotAsync(default);
        Assert.True(result.DockerAvailable); Assert.False(result.DryRun); Assert.NotNull(Assert.Single(result.Containers).StartedAt);
    }
    [Theory]
    [InlineData("curl: (67) Access denied: authentication failed")]
    [InlineData("curl: (7) Failed to connect to printer")]
    [InlineData("curl: (28) Connection timed out")]
    public async Task OfflineOrAuthenticationFailureGivesUnknownStorage(string message)
    {
        var json = JsonSerializer.Serialize(new { error = message });
        var storage = new StorageService(new(StubRunner.Reply(json, 1), new()), new());
        var result = await storage.ReadRemoteAsync(default);
        Assert.Null(result.Bytes); Assert.Null(result.Count); Assert.Contains(message, result.Error);
    }
    [Fact]
    public async Task CountsOnlyRemoteVideoFiles()
    {
        var json = JsonSerializer.Serialize(new { listing = "type=file;size=42; a.mp4\ntype=file;size=99; a.log\ntype=dir; cache" });
        var result = await new StorageService(new(StubRunner.Reply(json), new()), new()).ReadRemoteAsync(default);
        Assert.Equal(42L, result.Bytes); Assert.Equal(1, result.Count); Assert.Null(result.Error);
    }
    [Fact]
    public async Task SuccessfulEmptyStorageIsZero()
    {
        var result = await new StorageService(new(StubRunner.Reply("{\"listing\":\"\"}"), new()), new()).ReadRemoteAsync(default);
        Assert.Equal(0L, result.Bytes); Assert.Equal(0, result.Count); Assert.Null(result.Error);
    }
    [Fact]
    public async Task MalformedListingIsUnknown()
    {
        var result = await new StorageService(new(StubRunner.Reply("{\"listing\":\"invalid listing\"}"), new()), new()).ReadRemoteAsync(default);
        Assert.Null(result.Bytes); Assert.NotNull(result.Error);
    }
    [Fact]
    public void WslArgumentsKeepSpacedPathsAndShellCharactersLiteral()
    {
        var settings = new AppSettings { ComposeDirectory = "/home/a/project with spaces;echo nope", WslUser = "user" };
        var request = new WslService(StubRunner.Reply(""), settings).BuildRequest("docker", "compose", "ps");
        Assert.Equal("wsl.exe", request.FileName); Assert.Contains(settings.ComposeDirectory, request.Arguments);
        Assert.DoesNotContain("sh", request.Arguments); Assert.Equal("ps", request.Arguments.Last());
    }
    [Fact]
    public async Task ActionsRejectConcurrentRequests()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new StubRunner(async (_, token) => { entered.TrySetResult(); await release.Task.WaitAsync(token); return new(0, "{}", ""); });
        var docker = new DockerService(new(runner, new()));
        var first = docker.ExecuteAsync(DockerAction.SyncNow, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try { await Assert.ThrowsAsync<InvalidOperationException>(() => docker.ExecuteAsync(DockerAction.Stop, default)); }
        finally { release.TrySetResult(); await first; }
    }
    [Fact]
    public async Task LocalFolderCountsRecursivelyAndMissingFolderIsUnknown()
    {
        var directory = Path.Combine(Path.GetTempPath(), "btm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(directory, "nested folder"));
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(directory, "nested folder", "a video.mp4"), new byte[128]);
            await File.WriteAllTextAsync(Path.Combine(directory, "ignored.txt"), "ignored");
            var settings = new AppSettings { VideoDirectory = directory };
            var storage = new StorageService(new(StubRunner.Reply(""), settings), settings);
            var result = await storage.ReadLocalAsync(default);
            Assert.Equal(1, result.Count); Assert.Equal(128L, result.Bytes);
            var missing = settings with { VideoDirectory = Path.Combine(directory, "absent") };
            var unknown = await new StorageService(new(StubRunner.Reply(""), missing), missing).ReadLocalAsync(default);
            Assert.Null(unknown.Bytes); Assert.Null(unknown.Count);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}

public sealed class SettingsAndProcessTests
{
    [Fact]
    public async Task SettingsRoundTripAndCorruptFileRecovery()
    {
        var directory = Path.Combine(Path.GetTempPath(), "btm-settings-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var service = new SettingsService(path);
            Assert.Null((await service.LoadAsync()).Warning);
            var settings = new AppSettings { ComposeDirectory = "/srv/bambu-timelapse-sync", RefreshSeconds = 15, Theme = "Clair", VideoDirectory = @"C:\Folder with spaces" };
            await service.SaveAsync(settings);
            Assert.Equal(settings, (await service.LoadAsync()).Settings);
            Assert.DoesNotContain("ACCESS_CODE", await File.ReadAllTextAsync(path));
            await File.WriteAllTextAsync(path, "bad json");
            Assert.NotNull((await service.LoadAsync()).Warning);
            Assert.Equal("bad json", await File.ReadAllTextAsync(path));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }
    [Theory]
    [InlineData(1)]
    [InlineData(301)]
    public void RejectsInvalidRefreshInterval(int interval) => Assert.NotNull((new AppSettings { RefreshSeconds = interval }).Validate());
    [Fact]
    public void RejectsRelativePaths() => Assert.NotNull((new AppSettings { ComposeDirectory = "relative" }).Validate());
    [Fact]
    public async Task CapturesStdoutStderrAndExitCode()
    {
        var result = await new ProcessRunner().RunAsync(new("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
            "[Console]::Out.Write('sortie'); [Console]::Error.Write('erreur'); exit 7"]), default);
        Assert.Equal(7, result.ExitCode); Assert.Equal("sortie", result.Output); Assert.Equal("erreur", result.Error);
    }
    [Fact]
    public async Task CancelsLongProcessWithoutWaitingForCompletion()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
        var timer = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(
            new("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", "Start-Sleep -Seconds 30"]), cancellation.Token));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10));
    }
}
