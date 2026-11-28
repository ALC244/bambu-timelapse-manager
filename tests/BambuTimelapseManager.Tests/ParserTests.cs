using BambuTimelapseManager.Core.Models;
using BambuTimelapseManager.Core.Parsing;
using BambuTimelapseManager.Core.Services;
using Xunit;

namespace BambuTimelapseManager.Tests;

public sealed class DockerParserTests
{
    [Theory]
    [InlineData("[]", 0)]
    [InlineData(" \n", 0)]
    [InlineData("[{\"Service\":\"bambu-timelapse-sync\",\"State\":\"running\",\"Health\":\"healthy\"}]", 1)]
    [InlineData("{\"Service\":\"bambu-timelapse-sync\",\"State\":\"running\"}\n{\"Service\":\"bambu-storage-cleanup\",\"State\":\"exited\"}", 2)]
    public void SupportsComposeFormats(string json, int count) => Assert.Equal(count, DockerOutputParser.Parse(json).Count);

    [Fact]
    public void PreservesHealthAndState()
    {
        var result = Assert.Single(DockerOutputParser.Parse("[{\"Service\":\"bambu-timelapse-sync\",\"Name\":\"sync\",\"State\":\"running\",\"Health\":\"unhealthy\",\"Status\":\"Up 3 hours\"}]"));
        Assert.True(result.IsRunning); Assert.Equal("unhealthy", result.Health); Assert.Equal("Up 3 hours", result.Status);
    }
    [Fact]
    public void AcceptsNamesAndMissingOptionalFields()
    {
        var result = Assert.Single(DockerOutputParser.Parse("{\"Names\":\"bambu-storage-cleanup\",\"State\":\"exited\"}"));
        Assert.Equal(ServiceNames.Cleanup, result.Service); Assert.False(result.IsRunning); Assert.Equal("", result.Health);
    }
    [Theory]
    [InlineData("garbage")]
    [InlineData("{}")]
    [InlineData("[17]")]
    public void RejectsUnusableState(string text) => Assert.ThrowsAny<Exception>(() => DockerOutputParser.Parse(text));
}

public sealed class FtpParserTests
{
    [Fact]
    public void UnixListingPreservesSpacesAndSizes()
    {
        var entries = FtpListingParser.Parse("total 2\r\n-rw------- 1 ftp ftp 123456 Nov 28 22:10 video with spaces.mp4\r\ndrwx------ 2 ftp ftp 4096 Nov 28 2026 cache\r\n");
        Assert.Equal(2, entries.Count); Assert.Equal("video with spaces.mp4", entries[0].Name);
        Assert.Equal(123456L, entries[0].Size); Assert.False(entries[0].IsDirectory); Assert.True(entries[1].IsDirectory);
    }
    [Fact]
    public void ParsesMlsdAndIgnoresParentAndSymlinks()
    {
        var entries = FtpListingParser.Parse("type=cdir;modify=20261128; .\ntype=pdir; ..\ntype=file;size=5500000000;modify=20261128220000; video_1.mp4\ntype=dir; folder\ntype=OS.unix=slink;size=5; link");
        Assert.Equal(2, entries.Count); Assert.Equal(5_500_000_000, entries[0].Size); Assert.True(entries[1].IsDirectory);
    }
    [Fact]
    public void SkipsUnixSymlinks() => Assert.Empty(FtpListingParser.Parse("lrwxrwxrwx 1 ftp ftp 8 Nov 28 2026 a -> b"));
    [Theory]
    [InlineData("")]
    [InlineData("\r\n")]
    [InlineData("total 0\n")]
    public void EmptySuccessfulListingMeansEmpty(string listing) => Assert.Empty(FtpListingParser.Parse(listing));
    [Theory]
    [InlineData("530 Authentication failed")]
    [InlineData("unrecognised server listing")]
    [InlineData("type=file;modify=20261128; missing-size.mp4")]
    [InlineData("type=file;size=-4; bad.mp4")]
    public void InvalidListingNeverBecomesZero(string listing) => Assert.Throws<FormatException>(() => FtpListingParser.Parse(listing));
    [Theory]
    [InlineData("VIDEO.MP4", true)]
    [InlineData("video.avi", true)]
    [InlineData("video.mp4.tmp", false)]
    [InlineData("recording.log", false)]
    public void RecognisesVideoExtensions(string name, bool expected) => Assert.Equal(expected, FtpListingParser.IsVideo(name));
}

public sealed class LogParserTests
{
    [Fact]
    public void ParsesComposeServiceAndNanosecondTimestamp()
    {
        var result = LogParser.Parse("bambu-timelapse-sync  | 2026-11-28T21:58:22.123456789Z [SYNC] Nothing to do");
        Assert.Equal(ServiceNames.Sync, result.Service); Assert.Equal(LogLevel.Success, result.Level);
        Assert.Equal(21, result.Timestamp.UtcDateTime.Hour); Assert.Equal(123, result.Timestamp.Millisecond);
        Assert.True(LogParser.IsSyncCompleted(result));
    }
    [Fact]
    public void RecognisesCleanupCheck()
    {
        var result = LogParser.Parse("bambu-storage-cleanup | 2026-11-28T21:58:22Z 2026-11-28 22:58:22 Timelapses: 0.00 GB");
        Assert.Equal(ServiceNames.Cleanup, result.Service); Assert.True(LogParser.IsStorageCheck(result));
    }
    [Theory]
    [InlineData("Connection failed", LogLevel.Error)]
    [InlineData("Cleanup interrupted: RuntimeError", LogLevel.Error)]
    [InlineData("Skipped: checksum mismatch", LogLevel.Warning)]
    [InlineData("Connected to printer", LogLevel.Success)]
    [InlineData("Starting up", LogLevel.Info)]
    public void MapsLevels(string message, LogLevel expected) => Assert.Equal(expected, LogParser.Parse(message).Level);
    [Fact]
    public void RemovesAnsiCodes() => Assert.Equal("Connected", LogParser.Parse("\u001b[32mConnected\u001b[0m").Message);
    [Theory]
    [InlineData("ACCESS_CODE=topsecret")]
    [InlineData("password: \"topsecret\"")]
    [InlineData("ftps://bblp:topsecret@printer/timelapse/")]
    [InlineData("curl --user bblp:topsecret ftps://printer")]
    [InlineData("{\"ACCESS_CODE\":\"topsecret\"}")]
    public void MasksSensitiveStrings(string message) => Assert.DoesNotContain("topsecret", SecretRedactor.Redact(message));
    [Fact]
    public void BufferBoundsAndDeduplicatesReconnects()
    {
        var buffer = new BoundedLogBuffer(3);
        var entry = new LogEntry(DateTimeOffset.UtcNow, "app", LogLevel.Info, "one");
        Assert.True(buffer.AddLine(entry)); Assert.False(buffer.AddLine(entry));
        foreach (var text in new[] { "two", "three", "four" }) buffer.AddLine(entry with { Message = text });
        Assert.Equal(3, buffer.Count); Assert.Equal("two", buffer[0].Message);
        buffer.Clear(); Assert.True(buffer.AddLine(entry));
    }
}
