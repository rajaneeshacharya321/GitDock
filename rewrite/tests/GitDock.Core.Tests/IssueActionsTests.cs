using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class IssueActionsTests
{
    private sealed class Fake(string output = "", int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];
        public List<string> BodiesSeen { get; } = [];
        public Func<string, string>? Answer { get; set; }

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            var args = arguments.ToList();
            var call = string.Join(' ', args);
            Calls.Add(call);
            var i = args.IndexOf("--body-file");
            if (i >= 0) BodiesSeen.Add(File.ReadAllText(args[i + 1]));
            return new GitResult(code, Answer?.Invoke(call) ?? output, error);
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

    [Fact]
    public void CreateIssue_sends_the_body_in_a_file_and_returns_the_address()
    {
        var gh = new Fake("https://github.com/me/app/issues/8\n");

        var r = new IssueActions(gh).CreateIssue("me/app", "  Crash  ", "Line 1\r\nLine 2");

        Assert.True(r.Ok);
        Assert.Equal("Issue created: https://github.com/me/app/issues/8", r.Message);
        Assert.StartsWith("issue create -R me/app --title Crash --body-file ", gh.Calls.Single());
        Assert.Equal("Line 1\nLine 2", gh.BodiesSeen.Single());
        var path = gh.Calls.Single().Split(' ')[^1];
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void CreateIssue_needs_a_title_and_reports_a_failure()
    {
        var gh = new Fake();
        Assert.False(new IssueActions(gh).CreateIssue("me/app", "  ", "x").Ok);
        Assert.Empty(gh.Calls);
        var bad = new IssueActions(new Fake("", 1, "denied")).CreateIssue("me/app", "T", "");
        Assert.False(bad.Ok);
        Assert.Contains("denied", bad.Message);
    }

    [Fact]
    public void CreatePullRequest_pushes_first_then_opens_into_the_default_branch()
    {
        var gh = new Fake { Answer = c => c.StartsWith("repo view") ? "develop\n" : "https://github.com/me/app/pull/5\n" };
        var git = new Fake();

        var r = new IssueActions(gh, git).CreatePullRequest("me/app", "C:/work", "task/login", " Add login ", "Body");

        Assert.True(r.Ok);
        Assert.Equal("Pull request created: https://github.com/me/app/pull/5", r.Message);
        Assert.Equal("push -u origin HEAD", git.Calls.Single());
        Assert.StartsWith("pr create -R me/app --head task/login --base develop --title Add login --body-file ", gh.Calls[1]);
        Assert.Equal("Body", gh.BodiesSeen.Single());
    }

    [Fact]
    public void CreatePullRequest_falls_back_to_main_and_refuses_on_the_default_branch()
    {
        var gh = new Fake("");
        var git = new Fake();
        var r = new IssueActions(gh, git).CreatePullRequest("me/app", "C:/work", "main", "T", "");
        Assert.False(r.Ok);
        Assert.Contains("main", r.Message);
        Assert.Empty(git.Calls);
        Assert.False(new IssueActions(gh, git).CreatePullRequest("me/app", "C:/work", "(no branch)", "T", "").Ok);
        Assert.False(new IssueActions(gh, git).CreatePullRequest("me/app", "C:/work", "task/a", " ", "").Ok);
        Assert.Empty(git.Calls);
    }

    [Fact]
    public void CreatePullRequest_stops_when_the_push_fails()
    {
        var gh = new Fake("main");
        var git = new Fake("", 1, "rejected");
        var r = new IssueActions(gh, git).CreatePullRequest("me/app", "C:/work", "task/a", "T", "");
        Assert.False(r.Ok);
        Assert.Contains("rejected", r.Message);
        Assert.Single(gh.Calls);
    }

    [Theory]
    [InlineData(IssueKind.Issue, "issue comment 4 -R me/app --body-file ")]
    [InlineData(IssueKind.PullRequest, "pr comment 4 -R me/app --body-file ")]
    public void Comment_uses_the_right_command(IssueKind kind, string start)
    {
        var gh = new Fake();
        var r = new IssueActions(gh).Comment("me/app", kind, 4, "Thanks");
        Assert.True(r.Ok);
        Assert.StartsWith(start, gh.Calls.Single());
        Assert.Equal("Thanks", gh.BodiesSeen.Single());
        Assert.False(new IssueActions(gh).Comment("me/app", kind, 4, " ").Ok);
        Assert.Single(gh.Calls);
    }

    [Theory]
    [InlineData(MergeMethod.Squash, false, "pr merge 6 -R me/app --squash")]
    [InlineData(MergeMethod.Merge, true, "pr merge 6 -R me/app --merge --delete-branch")]
    [InlineData(MergeMethod.Rebase, true, "pr merge 6 -R me/app --rebase --delete-branch")]
    public void Merge_builds_the_command(MergeMethod method, bool delete, string expected)
    {
        var gh = new Fake();
        var r = new IssueActions(gh).Merge("me/app", 6, method, delete);
        Assert.True(r.Ok);
        Assert.Equal("Pull request #6 merged.", r.Message);
        Assert.Equal(expected, gh.Calls.Single());
    }

    [Fact]
    public void Merge_gives_back_what_github_refused()
    {
        var r = new IssueActions(new Fake("", 1, "Pull request is not mergeable: approval needed")).Merge("me/app", 6, MergeMethod.Squash, false);
        Assert.False(r.Ok);
        Assert.Contains("approval needed", r.Message);
        Assert.StartsWith("Could not merge #6", r.Message);
    }

    [Fact]
    public void Merge_texts_match_the_methods_and_only_open_pull_requests_can_be_merged()
    {
        Assert.Equal(Enum.GetValues<MergeMethod>().Length, IssueActions.MergeMethodTexts.Count);
        var open = new IssueRow(1, "A", "open", "x", "b");
        Assert.True(IssueActions.CanMerge(IssueKind.PullRequest, open));
        Assert.False(IssueActions.CanMerge(IssueKind.PullRequest, open with { State = "draft" }));
        Assert.False(IssueActions.CanMerge(IssueKind.PullRequest, open with { State = "merged" }));
        Assert.False(IssueActions.CanMerge(IssueKind.Issue, open));
        Assert.False(IssueActions.CanMerge(IssueKind.PullRequest, null));
    }

    [Fact]
    public void AddLabels_cleans_the_list_and_AssignToMe_names_me()
    {
        var gh = new Fake();
        var actions = new IssueActions(gh);
        Assert.Equal("Added to #4: bug, help wanted.", actions.AddLabels("me/app", IssueKind.Issue, 4, " bug, ,help wanted,BUG ").Message);
        Assert.True(actions.AssignToMe("me/app", IssueKind.PullRequest, 5).Ok);
        Assert.Equal(new[] { "issue edit 4 -R me/app --add-label bug,help wanted", "pr edit 5 -R me/app --add-assignee @me" }, gh.Calls);
        Assert.False(actions.AddLabels("me/app", IssueKind.Issue, 4, " , ").Ok);
        Assert.Equal(2, gh.Calls.Count);
    }

    [Fact]
    public void Approve_and_RequestChanges_send_reviews()
    {
        var gh = new Fake();
        var actions = new IssueActions(gh);
        Assert.Equal("Approved #7.", actions.Approve("me/app", 7).Message);
        Assert.True(actions.RequestChanges("me/app", 7, "Add a test").Ok);
        Assert.Equal("pr review 7 -R me/app --approve", gh.Calls[0]);
        Assert.StartsWith("pr review 7 -R me/app --request-changes --body-file ", gh.Calls[1]);
        Assert.Equal("Add a test", gh.BodiesSeen.Single());
        Assert.False(actions.RequestChanges("me/app", 7, "  ").Ok);
        Assert.Equal(2, gh.Calls.Count);
        var own = new IssueActions(new Fake("", 1, "Can not approve your own pull request")).Approve("me/app", 7);
        Assert.False(own.Ok);
        Assert.Contains("your own", own.Message);
    }

    [Fact]
    public void Diff_returns_the_text_and_cuts_a_long_one()
    {
        var gh = new Fake("+a\r\n-b");
        var diff = new IssueActions(gh).Diff("me/app", 3);
        Assert.True(diff.Ok);
        Assert.Equal("+a\n-b", diff.Text);
        Assert.Equal("pr diff 3 -R me/app --color never", gh.Calls.Single());

        var big = new IssueActions(new Fake(string.Join('\n', Enumerable.Repeat("+x", IssueActions.MaxDiffLines + 10)))).Diff("me/app", 3);
        Assert.Equal(IssueActions.MaxDiffLines + 1, big.Text.Split('\n').Length);
        Assert.Contains("cut here", big.Text);

        Assert.Equal("", new IssueActions(new Fake("")).Diff("me/app", 3).Text);
        Assert.False(new IssueActions(new Fake("", 1, "nope")).Diff("me/app", 3).Ok);
    }

    [Fact]
    public void Checkout_asks_gh_for_the_pull_request()
    {
        var gh = new Fake();
        Assert.True(new IssueActions(gh).Checkout("me/app", 9, "C:/work").Ok);
        Assert.Equal("pr checkout 9 -R me/app", gh.Calls.Single());
        var bad = new IssueActions(new Fake("", 1, "local changes would be overwritten")).Checkout("me/app", 9, "C:/work");
        Assert.False(bad.Ok);
        Assert.Contains("overwritten", bad.Message);
    }

    [Fact]
    public void Close_and_Reopen_name_the_item()
    {
        var gh = new Fake();
        var actions = new IssueActions(gh);
        Assert.Equal("#4 closed.", actions.Close("me/app", IssueKind.Issue, 4).Message);
        Assert.Equal("#5 reopened.", actions.Reopen("me/app", IssueKind.PullRequest, 5).Message);
        Assert.Equal(new[] { "issue close 4 -R me/app", "pr reopen 5 -R me/app" }, gh.Calls);
        var bad = new IssueActions(new Fake("", 1, "nope")).Close("me/app", IssueKind.Issue, 4);
        Assert.False(bad.Ok);
        Assert.Contains("nope", bad.Message);
    }
}
