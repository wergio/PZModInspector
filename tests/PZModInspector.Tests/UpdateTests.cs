using System.Net;
using PZModInspector.Core.Updates;

namespace PZModInspector.Tests;

/// <summary>The check for a new version, with a fake GitHub.</summary>
public class UpdateTests
{
    [Theory]
    [InlineData("1.2.0", "1.1.1", true)]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.1.1", "1.1.1", false)]
    [InlineData("1.1.0", "1.1.1", false)]
    [InlineData("1.2.0", "1.2.0-beta.1", true)]
    [InlineData("1.1.1", "1.2.0-beta.1", false)]
    [InlineData(null, "1.1.1", false)]
    [InlineData("nightly", "1.1.1", false)]
    public void Newer_compares_the_numbers_and_puts_a_pre_release_before_its_release(string? latest, string current, bool newer) =>
        Assert.Equal(newer, UpdateChecker.IsNewer(latest, current));

    [Fact]
    public async Task GitHub_is_asked_once_a_day_but_the_new_version_is_reported_every_time()
    {
        using var tree = new TestTree();
        var gitHub = new FakeGitHub { Tag = "v1.2.0" };
        var clock = new FakeClock();
        // A new checker each time, like a new start of the program.
        Task<string?> Start(string current = "1.1.1") =>
            new UpdateChecker(Path.Combine(tree.Root, "data", "update-check.json"), gitHub, clock, current).FindNewerVersionAsync();

        Assert.Equal("1.2.0", await Start());
        clock.Now += TimeSpan.FromHours(23);
        Assert.Equal("1.2.0", await Start());
        Assert.Equal(1, gitHub.Requests);
        // Installed: nothing to say, without asking again.
        Assert.Null(await Start("1.2.0"));
        Assert.Equal(1, gitHub.Requests);

        gitHub.Tag = "v1.3.0";
        clock.Now += TimeSpan.FromHours(1);
        Assert.Equal("1.3.0", await Start("1.2.0"));
        Assert.Equal(2, gitHub.Requests);
    }

    [Fact]
    public async Task A_failed_check_keeps_the_known_version_and_is_tried_again_after_an_hour()
    {
        using var tree = new TestTree();
        var path = Path.Combine(tree.Root, "update-check.json");
        var gitHub = new FakeGitHub { Tag = "v1.2.0" };
        var clock = new FakeClock();
        Task<string?> Start() => new UpdateChecker(path, gitHub, clock, "1.1.1").FindNewerVersionAsync();
        await Start();

        gitHub.Tag = null;
        clock.Now += TimeSpan.FromDays(1);
        Assert.Equal("1.2.0", await Start());
        Assert.Equal("1.2.0", await Start());
        Assert.Equal(2, gitHub.Requests);
        clock.Now += TimeSpan.FromHours(1);
        await Start();
        Assert.Equal(3, gitHub.Requests);

        // Offline and with an unreadable file: no version, no error.
        File.WriteAllText(path, "{ broken");
        Assert.Null(await Start());
    }

    [Fact]
    public async Task A_check_scheduled_by_a_wrong_clock_does_not_stop_the_next_ones()
    {
        using var tree = new TestTree();
        var gitHub = new FakeGitHub { Tag = "v1.2.0" };
        var clock = new FakeClock();
        Task<string?> Start() => new UpdateChecker(Path.Combine(tree.Root, "update-check.json"), gitHub, clock, "1.1.1").FindNewerVersionAsync();
        await Start();
        clock.Now -= TimeSpan.FromDays(365);
        await Start();
        Assert.Equal(2, gitHub.Requests);
    }

    private sealed class FakeClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

/// <summary>Answers with the tag of the latest release, or fails when there is none.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    public string? Tag { get; set; }
    public int Requests { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests++;
        Assert.Equal("api.github.com", request.RequestUri!.Host);
        Assert.NotEmpty(request.Headers.UserAgent);
        return Task.FromResult(Tag is null
            ? new HttpResponseMessage(HttpStatusCode.Forbidden)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$"""{"tag_name":"{{Tag}}","prerelease":false}""") });
    }
}
