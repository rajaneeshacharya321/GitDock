using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class IssueActionsTests
{
    private sealed class Fake(string output = "", int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return new GitResult(code, output, error);
        }
    }

    [Fact]
    public void List_reads_issues_with_their_labels()
    {
        var gh = new Fake("""
            [{"number":7,"title":"Crash on start","state":"OPEN","author":{"login":"sam"},"labels":[{"name":"bug"},{"name":"ui"}]},
             {"number":3,"title":"Docs","state":"CLOSED","author":null,"labels":[]}]
            """);

        var list = new IssueActions(gh).List("me/app", IssueKind.Issue, "all");

        Assert.True(list.Ok);
        Assert.Equal("issue list -R me/app --state all --limit 60 --json number,title,state,author,labels", gh.Calls.Single());
        Assert.Equal("me/app: 2 issues.", list.Message);
        Assert.Equal(new IssueRow(7, "Crash on start", "open", "sam", "bug, ui"), list.Rows[0]);
        Assert.Equal("#7  Crash on start", list.Rows[0].Line);
        Assert.Equal("open - by sam - bug, ui", list.Rows[0].Info);
        Assert.Equal("", list.Rows[1].Author);
        Assert.Equal("closed", list.Rows[1].Info);
    }

    [Fact]
    public void List_reads_pull_requests_and_names_a_draft()
    {
        var gh = new Fake("""
            [{"number":12,"title":"Add login","state":"OPEN","author":{"login":"ana"},"headRefName":"task/login","isDraft":false},
             {"number":13,"title":"Wip","state":"OPEN","author":{"login":"bo"},"headRefName":"task/wip","isDraft":true},
             {"number":9,"title":"Old","state":"MERGED","author":{"login":"ana"},"headRefName":"task/old","isDraft":false}]
            """);

        var list = new IssueActions(gh).List("me/app", IssueKind.PullRequest, "open");

        Assert.True(list.Ok);
        Assert.Equal("pr list -R me/app --state open --limit 60 --json number,title,state,author,headRefName,isDraft", gh.Calls.Single());
        Assert.Equal(new[] { "open", "draft", "merged" }, list.Rows.Select(r => r.State));
        Assert.Equal("task/login", list.Rows[0].Detail);
        Assert.Equal("draft - by bo - task/wip", list.Rows[1].Info);
    }

    [Fact]
    public void List_says_one_item_in_the_singular()
    {
        var gh = new Fake("""[{"number":1,"title":"A","state":"OPEN","author":{"login":"x"},"labels":[]}]""");
        Assert.Equal("me/app: 1 issue.", new IssueActions(gh).List("me/app", IssueKind.Issue, "open").Message);
    }

    [Theory]
    [InlineData("open", "open")]
    [InlineData("CLOSED", "closed")]
    [InlineData(" all ", "all")]
    [InlineData("merged", "open")]
    [InlineData("", "open")]
    [InlineData(null, "open")]
    public void CleanState_keeps_only_the_three_states(string? text, string expected)
        => Assert.Equal(expected, IssueActions.CleanState(text));

    [Fact]
    public void List_reports_a_failure_or_a_bad_answer()
    {
        var failed = new IssueActions(new Fake("", 1, "no access")).List("me/app", IssueKind.Issue, "open");
        Assert.False(failed.Ok);
        Assert.Contains("no access", failed.Message);
        Assert.False(new IssueActions(new Fake("nope")).List("me/app", IssueKind.PullRequest, "open").Ok);
    }

    [Fact]
    public void Link_points_at_the_item_or_the_list()
    {
        Assert.Equal("https://github.com/me/app/issues", IssueActions.Link("me/app", IssueKind.Issue, null));
        Assert.Equal("https://github.com/me/app/pulls", IssueActions.Link("me/app", IssueKind.PullRequest, null));
        Assert.Equal("https://github.com/me/app/issues/4", IssueActions.Link("me/app", IssueKind.Issue, 4));
        Assert.Equal("https://github.com/me/app/pull/4", IssueActions.Link("me/app", IssueKind.PullRequest, 4));
    }
}
