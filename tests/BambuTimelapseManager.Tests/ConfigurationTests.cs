using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Services;
using Xunit;

namespace BambuTimelapseManager.Tests;

public sealed class ConfigurationTests
{
    private static readonly AppSettings Settings = new() { ComposeDirectory = "/srv/bambu", VideoDirectory = @"C:\Video Test" };
    [Fact]
    public void DefaultsDoNotContainAPersonalUserOrPath()
    {
        var settings = new AppSettings();
        Assert.Equal("", settings.WslUser); Assert.Equal("", settings.ComposeDirectory);
        var request = new WslService(StubRunner.Reply(""), settings).BuildRequest("true");
        Assert.DoesNotContain("--user", request.Arguments); Assert.DoesNotContain("--cd", request.Arguments);
    }
    [Fact]
    public async Task ReadsOnlyPublicConfigurationMetadata()
    {
        var service = new ConfigurationService(new(StubRunner.Reply("{\"printerHost\":\"printer.local\",\"hasAccessCode\":true,\"videoDirectory\":\"C:\\\\Video Test\",\"revision\":\"revision-1\"}"), Settings));
        var result = await service.ReadAsync();
        Assert.True(result.HasAccessCode); Assert.Equal("printer.local", result.PrinterHost);
        Assert.Equal("revision-1", result.Revision);
    }
    [Fact]
    public async Task SendsNewCodeThroughStdinAndKeepsItOutOfDescriptions()
    {
        ProcessRequest? captured = null;
        var runner = new StubRunner((request, _) => { captured = request; return Task.FromResult(new ProcessResult(0, "{}", "")); });
        var change = new ConfigurationChange(Settings, "printer.local", "ABCD1234", "revision-1");
        await new ConfigurationService(new(runner, Settings)).ApplyAsync(change);
        Assert.NotNull(captured); Assert.Contains("ABCD1234", captured.Input);
        Assert.DoesNotContain("ABCD1234", string.Join(" ", captured.Arguments));
        Assert.DoesNotContain("ABCD1234", captured.ToString()); Assert.DoesNotContain("ABCD1234", change.ToString());
    }
    [Theory]
    [InlineData("printer.local", "", "revision", true)]
    [InlineData("printer.local", "ABCD1234", "revision", true)]
    [InlineData("printer;command", "ABCD1234", "revision", false)]
    [InlineData("printer.local", "a\nb", "revision", false)]
    [InlineData("printer.local", "ABCD1234", "", false)]
    public void ValidatesConfigurationBeforeSending(string host, string code, string revision, bool valid) =>
        Assert.Equal(valid, new ConfigurationChange(Settings, host, code, revision).Validate() is null);
    [Fact]
    public async Task NullSettingsRecoverWithoutCrashing()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            await File.WriteAllTextAsync(path, "{\"ComposeDirectory\":null,\"VideoDirectory\":null}");
            Assert.NotNull((await new SettingsService(path).LoadAsync()).Warning);
        }
        finally { File.Delete(path); }
    }
}
