using BambuTimelapseManager.Core.Models;
using Xunit;

namespace BambuTimelapseManager.Tests;

public sealed class ActiveErrorsTests
{
    [Fact]
    public void RecoveryClearsOnlyTheRecoveredSource()
    {
        var errors = new ActiveErrors();
        errors.Update("disk", "Disk unavailable");
        errors.Update("ftps", "Printer offline");
        errors.Update("runtime", null);
        Assert.Equal("Printer offline", errors.Message);
        errors.Update("ftps", null);
        Assert.Equal("Disk unavailable", errors.Message);
        errors.Update("disk", null);
        Assert.Equal("", errors.Message);
    }
}
