using BambuTimelapseManager.Core.Models;
using Xunit;

namespace BambuTimelapseManager.Tests;

public sealed class PrinterMonitoringTests
{
    [Theory]
    [InlineData(true, "running", "exited", true)]
    [InlineData(true, "exited", "running", true)]
    [InlineData(true, "exited", "exited", false)]
    [InlineData(true, "paused", "created", false)]
    [InlineData(false, "running", "running", false)]
    public void RequiresDockerAndAtLeastOneRunningExpectedService(bool docker, string sync, string cleanup, bool expected)
    {
        var snapshot = new RuntimeSnapshot(true, docker,
            [new(ServiceNames.Sync, "sync", sync, "", "", ""), new(ServiceNames.Cleanup, "cleanup", cleanup, "", "", "")],
            true, "printer.local", null, null);
        Assert.Equal(expected, PrinterMonitoringState.ShouldMonitor(snapshot));
    }
    [Fact]
    public void UnknownOrUnrelatedContainersDoNotEnableScans()
    {
        Assert.False(PrinterMonitoringState.ShouldMonitor(null));
        Assert.False(PrinterMonitoringState.ShouldMonitor(new(true, true, [new("other", "other", "running", "", "", "")], null, "", null, null)));
    }
    [Fact]
    public void PauseCancelsInFlightWorkAndRejectsItsLateResultAfterResume()
    {
        using var state = new PrinterMonitoringState();
        Assert.True(state.Token.IsCancellationRequested);
        state.Update(true);
        var token = state.Token;
        var generation = state.Generation;
        Assert.True(state.CanPublish(generation));
        Assert.False(state.Update(true));
        state.Update(false);
        Assert.True(token.IsCancellationRequested);
        Assert.False(state.CanPublish(generation));
        state.Update(true);
        Assert.False(state.Token.IsCancellationRequested);
        Assert.False(state.CanPublish(generation));
        Assert.True(state.CanPublish(state.Generation));
    }
}
