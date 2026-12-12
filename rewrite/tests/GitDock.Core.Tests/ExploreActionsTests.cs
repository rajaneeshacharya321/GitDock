using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ExploreActionsTests
{
    private sealed class Fake(string output = "[]", int code = 0, string error = "") : IToolRunner
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(arguments.ToList());
            return new GitResult(code, output, error);
        }
    }

    [Fact]
    public void SplitQuery_keeps_quoted_phrases_together()
    {
        Assert.Equal(new[] { "cli", "language:go", "-topic:web app", "hello world" },
            ExploreActions.SplitQuery("  cli language:go -topic:\"web app\" \"hello world\" "));
        Assert.Empty(ExploreActions.SplitQuery("  \"\" "));
        Assert.Empty(ExploreActions.SplitQuery(null));
    }

    [Fact]
    public void Search_reads_repositories_with_words_after_the_separator()
    {
        var gh = new Fake("""[{"fullName":"a/b","description":"Thing","stargazersCount":12,"language":"C#","url":"https://github.com/a/b"}]""");

        var list = new ExploreActions(gh).Search(ExploreKind.Repositories, "git ui");

        Assert.Equal("1 result.", list.Message);
        Assert.Equal(new ExploreRow("a/b", "a/b", "12 stars - C# - Thing", "https://github.com/a/b"), list.Rows.Single());
        Assert.Equal(new[] { "search", "repos", "--limit", "40", "--json", "fullName,description,stargazersCount,language,url", "--", "git", "ui" }, gh.Calls.Single());
    }

    [Fact]
    public void Search_reads_code_hits()
    {
        var gh = new Fake("""[{"path":"src/a.cs","repository":{"nameWithOwner":"a/b"},"url":"https://x"}]""");
        var list = new ExploreActions(gh).Search(ExploreKind.Code, "foo");
        Assert.Equal(new ExploreRow("a/b", "a/b", "src/a.cs", "https://x"), list.Rows.Single());
    }

    [Fact]
    public void Notifications_link_to_the_item_and_need_no_query()
    {
        var gh = new Fake("""
            [{"reason":"review_requested","repository":{"full_name":"a/b"},"subject":{"title":"Fix","type":"PullRequest","url":"https://api.github.com/repos/a/b/pulls/7"}},
             {"reason":"subscribed","repository":{"full_name":"a/b"},"subject":{"title":"v1","type":"Release","url":null}}]
            """);

        var list = new ExploreActions(gh).Search(ExploreKind.Notifications, "");

        Assert.Equal(new ExploreRow("a/b", "Fix", "PullRequest - review requested - a/b", "https://github.com/a/b/pull/7"), list.Rows[0]);
        Assert.Equal("https://github.com/a/b", list.Rows[1].Url);
    }

    [Fact]
    public void Search_reports_an_empty_query_a_failure_and_a_bad_answer()
    {
        var gh = new Fake();
        Assert.False(new ExploreActions(gh).Search(ExploreKind.Code, " ").Ok);
        Assert.Empty(gh.Calls);
        Assert.Contains("rate limit", new ExploreActions(new Fake("", 1, "rate limit")).Search(ExploreKind.Code, "x").Message);
        Assert.False(new ExploreActions(new Fake("{}")).Search(ExploreKind.Repositories, "x").Ok);
    }

    [Fact]
    public void MarkAllRead_sends_a_put()
    {
        var gh = new Fake();
        Assert.True(new ExploreActions(gh).MarkAllRead().Ok);
        Assert.Equal("api --method PUT notifications -F read=true", string.Join(' ', gh.Calls.Single()));
    }
}
