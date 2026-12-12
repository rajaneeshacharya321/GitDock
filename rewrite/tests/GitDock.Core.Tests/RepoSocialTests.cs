using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoSocialTests
{
    private sealed class Fake(GitResult? answer = null) : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return answer ?? new GitResult(0, "", "");
        }
    }

    [Theory]
    [InlineData("me/app", "me/app")]
    [InlineData("  me/app/  ", "me/app")]
    [InlineData("https://github.com/me/app", "me/app")]
    [InlineData("https://www.github.com/me/app.git", "me/app")]
    [InlineData("github.com/me/app/issues/3", "me/app")]
    [InlineData("HTTP://GitHub.com/me/app", "me/app")]
    [InlineData("app", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("me/a b", null)]
    [InlineData("-me/app", null)]
    public void ParseSpec_reads_names_and_links(string? text, string? expected)
        => Assert.Equal(expected, RepoSocial.ParseSpec(text));

    [Fact]
    public void Fork_forks_without_cloning_and_refuses_bad_text()
    {
        var gh = new Fake();
        var social = new RepoSocial(gh);

        Assert.False(social.Fork("nonsense").Ok);
        Assert.Empty(gh.Calls);

        Assert.True(social.Fork("https://github.com/them/tool.git").Ok);
        Assert.Equal(new[] { "repo fork them/tool --clone=false" }, gh.Calls);
    }

    [Fact]
    public void SyncFork_calls_repo_sync()
    {
        var gh = new Fake();

        Assert.True(new RepoSocial(gh).SyncFork("me/app").Ok);
        Assert.False(new RepoSocial(gh).SyncFork("me").Ok);
        Assert.Equal(new[] { "repo sync me/app" }, gh.Calls);
    }

    [Fact]
    public void Star_and_unstar_use_the_starred_endpoint()
    {
        var gh = new Fake();
        var social = new RepoSocial(gh);

        Assert.Equal("Starred me/app.", social.SetStar("me/app", true).Message);
        Assert.Equal("Unstarred me/app.", social.SetStar("me/app", false).Message);

        Assert.Equal(new[]
        {
            "api --method PUT user/starred/me/app",
            "api --method DELETE user/starred/me/app",
        }, gh.Calls);
    }

    [Fact]
    public void Watch_and_stop_watching_use_the_subscription_endpoint()
    {
        var gh = new Fake();
        var social = new RepoSocial(gh);

        Assert.Equal("Watching me/app.", social.SetWatch("me/app", true).Message);
        Assert.Equal("Stopped watching me/app.", social.SetWatch("me/app", false).Message);

        Assert.Equal(new[]
        {
            "api --method PUT repos/me/app/subscription -F subscribed=true",
            "api --method DELETE repos/me/app/subscription",
        }, gh.Calls);
    }

    [Fact]
    public void Failures_carry_what_gh_said()
    {
        var gh = new Fake(new GitResult(1, "", "HTTP 404\n"));
        var social = new RepoSocial(gh);

        Assert.Equal("Could not fork it: HTTP 404", social.Fork("me/app").Message);
        Assert.False(social.SetStar("me/app", true).Ok);
        Assert.False(social.SetWatch("me/app", true).Ok);
        Assert.False(social.SyncFork("me/app").Ok);
    }
}
