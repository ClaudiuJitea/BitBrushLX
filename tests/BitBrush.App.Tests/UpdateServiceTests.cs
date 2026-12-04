using System.Net;
using BitBrush.App.Services;
using Xunit;

namespace BitBrush.App.Tests;

public sealed class UpdateServiceTests
{
    private const string ReleaseJson = """
        {"tag_name":"v0.2.0","name":"BitBrushLX 0.2.0","draft":false,"prerelease":false,
         "html_url":"https://github.com/ClaudiuJitea/BitBrushLX/releases/tag/v0.2.0",
         "body":"New stuff\n","published_at":"2026-12-01T10:00:00Z"}
        """;

    [Theory]
    [InlineData("v0.1.2", 0, 1, 2)]
    [InlineData("0.2", 0, 2, 0)]
    [InlineData("V1.0.0-beta.1", 1, 0, 0)]
    [InlineData("v2.3.4+build5", 2, 3, 4)]
    [InlineData("3", 3, 0, 0)]
    public void TryParseVersion_AcceptsReleaseTags(string tag, int major, int minor, int build)
    {
        Assert.True(UpdateService.TryParseVersion(tag, out var v));
        Assert.Equal(new Version(major, minor, build), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData(null)]
    public void TryParseVersion_RejectsJunk(string? tag) => Assert.False(UpdateService.TryParseVersion(tag, out _));

    [Fact]
    public void ParseRelease_ReadsFields()
    {
        var info = UpdateService.ParseRelease(ReleaseJson);
        Assert.NotNull(info);
        Assert.Equal(new Version(0, 2, 0), info!.Version);
        Assert.Equal("BitBrushLX 0.2.0", info.Name);
        Assert.Equal("New stuff", info.Notes);
        Assert.Equal("https://github.com/ClaudiuJitea/BitBrushLX/releases/tag/v0.2.0", info.Url);
    }

    [Fact]
    public void ParseRelease_IgnoresPrereleaseAndForeignLinks()
    {
        Assert.Null(UpdateService.ParseRelease("""{"tag_name":"v9.0.0","prerelease":true}"""));
        var info = UpdateService.ParseRelease("""{"tag_name":"v9.0.0","html_url":"https://evil.example/x"}""");
        Assert.Equal(UpdateService.ReleasesPage, info!.Url);
    }

    [Fact]
    public void AutomaticCheck_RunsOncePerDayAndHonoursOptOut()
    {
        var now = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdateService.IsAutomaticCheckDue(new AppSettings(), now));
        Assert.False(UpdateService.IsAutomaticCheckDue(new AppSettings { LastUpdateCheckUtc = now.AddHours(-2) }, now));
        Assert.True(UpdateService.IsAutomaticCheckDue(new AppSettings { LastUpdateCheckUtc = now.AddDays(-2) }, now));
        Assert.False(UpdateService.IsAutomaticCheckDue(new AppSettings { CheckForUpdates = false }, now));
    }

    [Theory]
    [InlineData("0.1.2", UpdateCheckStatus.UpdateAvailable)]
    [InlineData("0.2.0", UpdateCheckStatus.UpToDate)]
    [InlineData("0.3.0", UpdateCheckStatus.UpToDate)]
    public async Task CheckAsync_ComparesAgainstLatestRelease(string current, UpdateCheckStatus expected)
    {
        var service = new UpdateService(new StubHandler(HttpStatusCode.OK, ReleaseJson));
        var result = await service.CheckAsync(Version.Parse(current));
        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task CheckAsync_ReportsServerErrors()
    {
        var service = new UpdateService(new StubHandler(HttpStatusCode.Forbidden, "{}"));
        var result = await service.CheckAsync(new Version(0, 1, 2));
        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("403", result.Error);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Contains("BitBrushLX", request.Headers.UserAgent.ToString());
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
