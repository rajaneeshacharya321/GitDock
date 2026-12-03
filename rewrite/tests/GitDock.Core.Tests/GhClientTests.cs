using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>A stand-in for the gh program: records every call and answers from a function.</summary>
internal sealed class FakeToolRunner : IToolRunner
{
    private readonly Func<IReadOnlyList<string>, GitResult> _answer;

    public FakeToolRunner(Func<IReadOnlyList<string>, GitResult> answer) => _answer = answer;

    public List<(string Directory, IReadOnlyList<string> Args)> Calls { get; } = new();

    public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
    {
        var args = arguments.ToList();
        Calls.Add((workingDirectory, args));
        return _answer(args);
    }

    public static GitResult Ok(string output = "") => new(0, output, "");

    public static GitResult Fail(string error, int code = 1) => new(code, "", error);
}

public class GhClientTests
{
    private const string TwoAccounts = @"github.com
  ✓ Logged in to github.com account alice (keyring)
  - Active account: false
  - Token scopes: 'delete_repo', 'gist', 'read:org', 'repo', 'workflow'

  ✓ Logged in to github.com account bob (keyring)
  - Active account: true
  - Token scopes: 'admin:org', 'gist', 'repo'
";

    // ---- GetAccount ----

    private static FakeToolRunner SignedIn(string login, string id, string statusText)
        => new(args =>
        {
            if (args[0] == "api" && args.Contains(".login")) return FakeToolRunner.Ok(login + "\n");
            if (args[0] == "api" && args.Contains(".id")) return FakeToolRunner.Ok(id + "\n");
            if (args[0] == "auth" && args[1] == "status") return FakeToolRunner.Ok(statusText);
            return FakeToolRunner.Fail("unexpected: " + string.Join(' ', args));
        });

    [Fact]
    public void GetAccount_reads_login_id_and_the_scopes_of_that_login()
    {
        var gh = new GhClient(SignedIn("bob", "4711", TwoAccounts));

        var account = gh.GetAccount(out var note);

        Assert.NotNull(account);
        Assert.Equal("", note);
        Assert.Equal("bob", account!.Login);
        Assert.Equal("4711", account.Id);
        Assert.Contains("admin:org", account.Scopes);
        Assert.DoesNotContain("workflow", account.Scopes);
        Assert.False(account.HasWorkflow);
        Assert.True(account.HasTeamScope);
        Assert.Contains("workflow", account.Missing);
        Assert.Contains("delete_repo", account.Missing);
    }

    [Fact]
    public void GetAccount_gives_the_other_account_its_own_scopes()
    {
        var account = new GhClient(SignedIn("alice", "1", TwoAccounts)).GetAccount(out _);

        Assert.NotNull(account);
        Assert.True(account!.HasWorkflow);
        Assert.False(account.HasTeamScope);
        Assert.DoesNotContain("admin:org", account.Scopes);
    }

    [Fact]
    public void GetAccount_asks_github_not_the_status_text_who_is_signed_in()
    {
        var runner = SignedIn("bob", "4711", TwoAccounts);

        new GhClient(runner).GetAccount(out _);

        var first = runner.Calls[0].Args;
        Assert.Equal(new[] { "api", "user", "--hostname", "github.com", "--jq", ".login" }, first);
    }

    [Fact]
    public void GetAccount_when_not_signed_in_returns_null_and_says_why()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("You are not logged into any GitHub hosts.", 4)));

        var account = gh.GetAccount(out var note);

        Assert.Null(account);
        Assert.Contains("not logged into", note);
    }

    [Fact]
    public void GetAccount_when_gh_prints_nothing_still_explains()
    {
        var gh = new GhClient(new FakeToolRunner(_ => new GitResult(2, "", "")));

        Assert.Null(gh.GetAccount(out var note));
        Assert.Contains("code 2", note);
    }

    [Fact]
    public void GetAccount_treats_a_login_of_only_spaces_as_not_signed_in()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("  \n")));

        Assert.Null(gh.GetAccount(out _));
    }

    [Fact]
    public void GetAccount_without_a_scopes_line_keeps_the_unknown_rule()
    {
        var gh = new GhClient(SignedIn("erin", "9", "github.com\n  ✓ Logged in to github.com account erin (keyring)\n  - Token: gho_****\n"));

        var account = gh.GetAccount(out _);

        Assert.NotNull(account);
        Assert.Equal("", account!.Scopes);
        Assert.True(account.HasWorkflow);
        Assert.True(account.HasTeamScope);
        Assert.Empty(account.Missing);
    }

    [Fact]
    public void GetAccount_reads_the_status_from_the_error_stream_too()
    {
        // Some gh versions print "auth status" to standard error.
        var runner = new FakeToolRunner(args =>
        {
            if (args[0] == "api" && args.Contains(".login")) return FakeToolRunner.Ok("bob");
            if (args[0] == "api") return FakeToolRunner.Ok("4711");
            return new GitResult(0, "", TwoAccounts);
        });

        var account = new GhClient(runner).GetAccount(out _);

        Assert.NotNull(account);
        Assert.Contains("admin:org", account!.Scopes);
    }

    // ---- ListPullRequests / FindOpenPullRequest ----

    private const string TwoRequestsJson = @"[
      {""number"":12,""title"":""Fix login"",""state"":""OPEN"",""author"":{""login"":""sam""},""headRefName"":""task/fix-login"",""isDraft"":false,""url"":""https://github.com/club/app/pull/12""},
      {""number"":13,""title"":""Draft idea"",""state"":""OPEN"",""author"":{""login"":""kim""},""headRefName"":""task/idea"",""isDraft"":true,""url"":""https://github.com/club/app/pull/13""}
    ]";

    [Fact]
    public void ListPullRequests_parses_the_answer()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok(TwoRequestsJson)));

        var list = gh.ListPullRequests("club/app");

        Assert.Equal(2, list.Count);
        Assert.Equal(new PullRequestInfo(12, "Fix login", "OPEN", "sam", "task/fix-login", false, "https://github.com/club/app/pull/12"), list[0]);
        Assert.True(list[1].IsDraft);
        Assert.Equal("kim", list[1].Author);
    }

    [Fact]
    public void ListPullRequests_sends_only_the_filters_that_were_given()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("[]"));
        var gh = new GhClient(runner);

        gh.ListPullRequests("club/app");
        gh.ListPullRequests("club/app", "merged", head: "task/x", baseBranch: "staging", author: "sam", limit: 5);

        var plain = runner.Calls[0].Args;
        Assert.Equal(new[] { "pr", "list", "-R", "club/app", "--state", "open", "--limit", "60" }, plain.Take(8));
        Assert.DoesNotContain("--head", plain);
        Assert.DoesNotContain("--base", plain);
        Assert.DoesNotContain("--author", plain);

        var filtered = runner.Calls[1].Args.ToList();
        Assert.Equal("merged", filtered[filtered.IndexOf("--state") + 1]);
        Assert.Equal("task/x", filtered[filtered.IndexOf("--head") + 1]);
        Assert.Equal("staging", filtered[filtered.IndexOf("--base") + 1]);
        Assert.Equal("sam", filtered[filtered.IndexOf("--author") + 1]);
        Assert.Equal("5", filtered[filtered.IndexOf("--limit") + 1]);
    }

    [Fact]
    public void ListPullRequests_runs_in_the_given_folder_or_the_temp_folder()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("[]"));

        new GhClient(runner).ListPullRequests("club/app");
        new GhClient(runner, @"C:\work").ListPullRequests("club/app");

        Assert.Equal(Path.GetTempPath(), runner.Calls[0].Directory);
        Assert.Equal(@"C:\work", runner.Calls[1].Directory);
    }

    [Fact]
    public void ListPullRequests_throws_a_readable_error_when_gh_fails()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 404: Not Found")));

        var ex = Assert.Throws<GitException>(() => gh.ListPullRequests("club/missing"));

        Assert.Contains("Listing review requests failed", ex.Message);
        Assert.Contains("404", ex.Message);
    }

    [Fact]
    public void FindOpenPullRequest_returns_the_first_or_null()
    {
        var found = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok(TwoRequestsJson)));
        var none = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("[]")));

        Assert.Equal(12, found.FindOpenPullRequest("club/app", "task/fix-login")!.Number);
        Assert.Null(none.FindOpenPullRequest("club/app", "task/none"));
    }

    // ---- ParsePullRequests ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n")]
    [InlineData("[]")]
    [InlineData("{\"number\":1}")]
    public void ParsePullRequests_gives_an_empty_list_when_there_is_nothing_to_read(string? json)
        => Assert.Empty(GhClient.ParsePullRequests(json));

    [Fact]
    public void ParsePullRequests_turns_missing_fields_into_empty_values()
    {
        var list = GhClient.ParsePullRequests("[{\"number\":7}]");

        var item = Assert.Single(list);
        Assert.Equal(new PullRequestInfo(7, "", "", "", "", false, ""), item);
    }

    [Fact]
    public void ParsePullRequests_skips_entries_that_are_not_objects()
    {
        var list = GhClient.ParsePullRequests("[1, \"x\", {\"number\":3,\"title\":\"ok\"}]");

        Assert.Equal(3, Assert.Single(list).Number);
    }

    [Fact]
    public void ParsePullRequests_copes_with_a_null_author()
    {
        // A deleted GitHub account comes back as null.
        var list = GhClient.ParsePullRequests("[{\"number\":4,\"title\":\"t\",\"author\":null}]");

        Assert.Equal("", Assert.Single(list).Author);
    }

    // ---- CreatePullRequest ----

    [Fact]
    public void CreatePullRequest_returns_the_address_gh_printed()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("\nhttps://github.com/club/app/pull/21\n")));

        Assert.Equal("https://github.com/club/app/pull/21", gh.CreatePullRequest("club/app", "task/x", "staging", "Fix", "Body"));
    }

    [Fact]
    public void CreatePullRequest_returns_empty_when_gh_printed_no_address()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("done")));

        Assert.Equal("", gh.CreatePullRequest("club/app", "task/x", "staging", "Fix", "Body"));
    }

    [Fact]
    public void CreatePullRequest_hands_the_body_over_as_a_file_and_removes_it_afterwards()
    {
        string? bodyFile = null;
        string? seen = null;
        var runner = new FakeToolRunner(args =>
        {
            bodyFile = args[args.ToList().IndexOf("--body-file") + 1];
            seen = File.ReadAllText(bodyFile);
            return FakeToolRunner.Ok("https://github.com/club/app/pull/1");
        });

        new GhClient(runner).CreatePullRequest("club/app", "task/x", "staging", "  Fix login  ", "Line one\nLine two \"quoted\" & more");

        Assert.Equal("Line one\nLine two \"quoted\" & more", seen);
        Assert.NotNull(bodyFile);
        Assert.False(File.Exists(bodyFile));

        var args2 = runner.Calls[0].Args.ToList();
        Assert.Equal(new[] { "pr", "create", "-R", "club/app" }, args2.Take(4));
        Assert.Equal("task/x", args2[args2.IndexOf("--head") + 1]);
        Assert.Equal("staging", args2[args2.IndexOf("--base") + 1]);
        Assert.Equal("Fix login", args2[args2.IndexOf("--title") + 1]);
    }

    [Fact]
    public void CreatePullRequest_writes_the_body_without_a_byte_order_mark()
    {
        byte[]? bytes = null;
        var runner = new FakeToolRunner(args =>
        {
            bytes = File.ReadAllBytes(args[args.ToList().IndexOf("--body-file") + 1]);
            return FakeToolRunner.Ok("");
        });

        new GhClient(runner).CreatePullRequest("club/app", "task/x", "staging", "T", "é");

        Assert.Equal(new byte[] { 0xC3, 0xA9 }, bytes);
    }

    [Fact]
    public void CreatePullRequest_removes_the_body_file_and_throws_when_gh_fails()
    {
        string? bodyFile = null;
        var runner = new FakeToolRunner(args =>
        {
            bodyFile = args[args.ToList().IndexOf("--body-file") + 1];
            return FakeToolRunner.Fail("a pull request for branch already exists");
        });
        var gh = new GhClient(runner);

        var ex = Assert.Throws<GitException>(() => gh.CreatePullRequest("club/app", "task/x", "staging", "T", "B"));

        Assert.Contains("Opening the review request failed", ex.Message);
        Assert.Contains("already exists", ex.Message);
        Assert.False(File.Exists(bodyFile));
    }

    [Fact]
    public void CreatePullRequest_accepts_a_null_body()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("https://github.com/club/app/pull/2")));

        Assert.Equal("https://github.com/club/app/pull/2", gh.CreatePullRequest("club/app", "task/x", "staging", "T", null!));
    }

    // ---- GetPullRequestDiff ----

    [Fact]
    public void GetPullRequestDiff_asks_for_an_uncoloured_diff_and_returns_it()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("diff --git a/x b/x\n+hello"));

        var text = new GhClient(runner).GetPullRequestDiff("club/app", 7);

        Assert.Equal(new[] { "pr", "diff", "7", "-R", "club/app", "--color", "never" }, runner.Calls.Single().Args);
        Assert.Contains("+hello", text);
    }

    [Fact]
    public void GetPullRequestDiff_throws_when_github_refuses()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("no such pull request")));

        var ex = Assert.Throws<GitException>(() => gh.GetPullRequestDiff("club/app", 7));

        Assert.Contains("Reading the changes failed", ex.Message);
    }

    // ---- ApprovePullRequest / RequestChanges / CommentOnPullRequest ----

    [Fact]
    public void ApprovePullRequest_sends_the_review_command()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());

        new GhClient(runner).ApprovePullRequest("club/app", 12);

        Assert.Equal(new[] { "pr", "review", "12", "-R", "club/app", "--approve" }, runner.Calls.Single().Args);
    }

    [Fact]
    public void ApprovePullRequest_throws_with_gits_own_words_when_github_refuses()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("Can not approve your own pull request")));

        var ex = Assert.Throws<GitException>(() => gh.ApprovePullRequest("club/app", 12));

        Assert.Contains("Approving failed", ex.Message);
        Assert.Contains("your own pull request", ex.Message);
    }

    [Fact]
    public void RequestChanges_hands_the_note_over_as_a_file_and_removes_it_afterwards()
    {
        string? bodyFile = null;
        string? seen = null;
        var runner = new FakeToolRunner(args =>
        {
            bodyFile = args[args.ToList().IndexOf("--body-file") + 1];
            seen = File.ReadAllText(bodyFile);
            return FakeToolRunner.Ok();
        });

        new GhClient(runner).RequestChanges("club/app", 7, "Please rename \"foo\"\nand add a test");

        Assert.Equal("Please rename \"foo\"\nand add a test", seen);
        Assert.False(File.Exists(bodyFile));
        var args2 = runner.Calls.Single().Args;
        Assert.Equal(new[] { "pr", "review", "7", "-R", "club/app", "--request-changes", "--body-file" }, args2.Take(7));
    }

    [Fact]
    public void CommentOnPullRequest_hands_the_note_over_as_a_file_and_removes_it_afterwards()
    {
        string? bodyFile = null;
        string? seen = null;
        var runner = new FakeToolRunner(args =>
        {
            bodyFile = args[args.ToList().IndexOf("--body-file") + 1];
            seen = File.ReadAllText(bodyFile);
            return FakeToolRunner.Ok();
        });

        new GhClient(runner).CommentOnPullRequest("club/app", 7, "Looks good to me");

        Assert.Equal("Looks good to me", seen);
        Assert.False(File.Exists(bodyFile));
        Assert.Equal(new[] { "pr", "comment", "7", "-R", "club/app", "--body-file" }, runner.Calls.Single().Args.Take(6));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void A_blank_note_is_refused_before_gh_is_run(string? note)
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());
        var gh = new GhClient(runner);

        Assert.Throws<ArgumentException>(() => gh.RequestChanges("club/app", 7, note!));
        Assert.Throws<ArgumentException>(() => gh.CommentOnPullRequest("club/app", 7, note!));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public void RequestChanges_and_Comment_remove_the_file_and_throw_when_gh_fails()
    {
        var files = new List<string>();
        var runner = new FakeToolRunner(args =>
        {
            files.Add(args[args.ToList().IndexOf("--body-file") + 1]);
            return FakeToolRunner.Fail("HTTP 403");
        });
        var gh = new GhClient(runner);

        var first = Assert.Throws<GitException>(() => gh.RequestChanges("club/app", 7, "note"));
        var second = Assert.Throws<GitException>(() => gh.CommentOnPullRequest("club/app", 7, "note"));

        Assert.Contains("Asking for changes failed", first.Message);
        Assert.Contains("Commenting failed", second.Message);
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.False(File.Exists(f)));
    }

    // ---- CreateRunner ----

    [Fact]
    public void CreateRunner_makes_a_runner_for_the_given_program()
    {
        var runner = GhClient.CreateRunner("gh-test");

        Assert.Equal("gh-test", runner.GitExe);
    }
}
