using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoSettingsTests
{
    private sealed class Fake(GitResult? answer = null) : IToolRunner
    {
        public List<string> Calls { get; } = [];
        public List<string> Inputs { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            var args = arguments.ToList();
            Calls.Add(string.Join(' ', args.Select(a => a.Contains("gitdock-topics-") ? "<file>" : a)));
            var i = args.IndexOf("--input");
            if (i >= 0) Inputs.Add(File.ReadAllText(args[i + 1]));
            return answer ?? new GitResult(0, "", "");
        }
    }

    [Fact]
    public void ParseTopics_lowercases_dedupes_and_reports_bad_ones()
    {
        var topics = RepoSettings.ParseTopics("Android, kotlin  android\nbad_topic, -x", out var invalid);

        Assert.Equal(new[] { "android", "kotlin" }, topics);
        Assert.Equal(new[] { "bad_topic", "-x" }, invalid);
        Assert.Empty(RepoSettings.ParseTopics("  ", out var none));
        Assert.Empty(none);
    }

    [Theory]
    [InlineData("main", true)]
    [InlineData("release/1.0", true)]
    [InlineData("-x", false)]
    [InlineData("a b", false)]
    [InlineData("a..b", false)]
    [InlineData("topic/", false)]
    [InlineData("x.lock", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidBranch_rejects_unsafe_names(string? name, bool ok)
        => Assert.Equal(ok, RepoSettings.IsValidBranch(name));

    [Fact]
    public void ParseDetails_reads_both_topic_shapes()
    {
        var a = RepoSettings.ParseDetails(
            "{\"description\":\"d\",\"homepageUrl\":\"https://x.io\",\"repositoryTopics\":[{\"name\":\"one\"}]}");
        var b = RepoSettings.ParseDetails(
            "{\"description\":null,\"repositoryTopics\":[{\"topic\":{\"name\":\"two\"}}]}");
        var c = RepoSettings.ParseDetails("{\"repositoryTopics\":null}");

        Assert.Equal(new RepoDetails("d", "https://x.io", ["one"]).Topics, a.Topics);
        Assert.Equal("https://x.io", a.Website);
        Assert.Equal(new[] { "two" }, b.Topics);
        Assert.Equal("", b.Description);
        Assert.Empty(c.Topics);
    }

    [Fact]
    public void Read_returns_details_or_the_gh_error()
    {
        var ok = new RepoSettings(new Fake(new GitResult(0, "{\"description\":\"hi\"}", ""))).Read("me/app");
        var bad = new RepoSettings(new Fake(new GitResult(1, "", "nope\n"))).Read("me/app");

        Assert.Equal("hi", ok.Details!.Description);
        Assert.False(bad.Ok);
        Assert.Equal("Could not read the repository: nope", bad.Message);
        Assert.False(new RepoSettings(new Fake()).Read("me").Ok);
    }

    [Fact]
    public void Save_edits_then_puts_the_topics_from_a_file()
    {
        var gh = new Fake();

        var result = new RepoSettings(gh).Save("me/app", " My app ", "https://x.io", "Android Kotlin");

        Assert.True(result.Ok);
        Assert.Equal(new[]
        {
            "repo edit me/app --description My app --homepage https://x.io",
            "api --method PUT repos/me/app/topics --input <file>",
        }, gh.Calls);
        Assert.Equal("{\"names\":[\"android\",\"kotlin\"]}", Assert.Single(gh.Inputs));
    }

    [Fact]
    public void Save_can_clear_all_topics()
    {
        var gh = new Fake();

        Assert.True(new RepoSettings(gh).Save("me/app", "", "", "").Ok);
        Assert.Equal("{\"names\":[]}", Assert.Single(gh.Inputs));
    }

    [Fact]
    public void Save_checks_topics_before_calling_gh()
    {
        var gh = new Fake();
        var settings = new RepoSettings(gh);

        Assert.False(settings.Save("me/app", "d", "", "Bad_Topic").Ok);
        Assert.False(settings.Save("me/app", "d", "", string.Join(' ', Enumerable.Range(0, 21).Select(i => "t" + i))).Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void SetDefaultBranch_patches_the_repository()
    {
        var gh = new Fake();
        var settings = new RepoSettings(gh);

        Assert.True(settings.SetDefaultBranch("me/app", " main ").Ok);
        Assert.False(settings.SetDefaultBranch("me/app", "a b").Ok);
        Assert.Equal(new[] { "api --method PATCH repos/me/app -f default_branch=main" }, gh.Calls);
    }

    [Fact]
    public void Transfer_needs_the_full_name_typed_and_a_valid_owner()
    {
        var gh = new Fake();
        var settings = new RepoSettings(gh);

        Assert.False(settings.Transfer("me/app", "them", "app").Ok);
        Assert.False(settings.Transfer("me/app", "bad owner", "me/app").Ok);
        Assert.Empty(gh.Calls);

        Assert.True(settings.Transfer("me/app", " them ", "ME/app").Ok);
        Assert.Equal(new[] { "api --method POST repos/me/app/transfer -f new_owner=them" }, gh.Calls);
    }
}
