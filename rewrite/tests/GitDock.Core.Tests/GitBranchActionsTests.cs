using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitBranchActionsTests
{
    private static GitBranchActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    [Theory]
    [InlineData("feature/menu", true)]
    [InlineData("v1.2.0", true)]
    [InlineData("my_branch-2", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("has space", false)]
    [InlineData("-D", false)]
    [InlineData("a..b", false)]
    [InlineData("ends.", false)]
    [InlineData("x.lock", false)]
    [InlineData("a//b", false)]
    [InlineData("semi;colon", false)]
    public void IsValidName_follows_the_powershell_rule(string name, bool expected)
        => Assert.Equal(expected, GitBranchActions.IsValidName(name));

    [Fact]
    public void StatusText_shows_the_branch_and_changed_files()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Write("b.txt", "new\n");

        var text = Actions(t).StatusText();

        Assert.Contains("main", text);
        Assert.Contains("b.txt", text);
    }

    [Fact]
    public void NewBranch_creates_and_switches_and_refuses_bad_or_existing_names()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Actions(t);

        Assert.True(a.NewBranch("feature/menu").Ok);
        Assert.Equal("feature/menu", t.Repo.CurrentBranch());
        Assert.False(a.NewBranch("feature/menu").Ok);
        Assert.False(a.NewBranch("bad name").Ok);
        Assert.False(a.NewBranch("-D").Ok);
        Assert.Equal("feature/menu", t.Repo.CurrentBranch());
    }

    [Fact]
    public void Checkout_switches_to_an_existing_branch_and_reports_a_missing_one()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("branch", "other");
        var a = Actions(t);

        Assert.True(a.Checkout("other").Ok);
        Assert.Equal("other", t.Repo.CurrentBranch());
        Assert.False(a.Checkout("nope").Ok);
        Assert.False(a.Checkout("").Ok);
    }

    [Fact]
    public void Merge_brings_in_the_other_branch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("checkout", "-b", "other");
        t.Commit("b.txt", "two\n", "add b");
        t.Git("checkout", "main");

        var r = Actions(t).Merge("other");

        Assert.True(r.Ok);
        Assert.True(File.Exists(Path.Combine(t.Path, "b.txt")));
    }

    [Fact]
    public void Merge_with_a_conflict_is_cancelled_and_leaves_the_project_as_it_was()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("checkout", "-b", "other");
        t.Commit("a.txt", "from other\n", "other edit");
        t.Git("checkout", "main");
        t.Commit("a.txt", "from main\n", "main edit");
        var before = t.Repo.HeadCommit();

        var r = Actions(t).Merge("other");

        Assert.False(r.Ok);
        Assert.Contains("cancelled", r.Message);
        Assert.False(t.Repo.RefExists("MERGE_HEAD"));
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Equal("from main\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
        Assert.Empty(t.Repo.Status());
    }

    [Fact]
    public void Merge_refuses_the_branch_you_are_on_and_an_empty_choice()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Actions(t);

        Assert.False(a.Merge("main").Ok);
        Assert.False(a.Merge("").Ok);
    }

    [Fact]
    public void DeleteBranch_removes_a_merged_branch_but_not_the_current_or_an_unmerged_one()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("branch", "merged");
        t.Git("checkout", "-b", "unmerged");
        t.Commit("b.txt", "two\n", "only here");
        t.Git("checkout", "main");
        var a = Actions(t);

        Assert.True(a.DeleteBranch("merged").Ok);
        Assert.False(t.Repo.RefExists("refs/heads/merged"));
        Assert.False(a.DeleteBranch("unmerged").Ok);
        Assert.True(t.Repo.RefExists("refs/heads/unmerged"));
        Assert.False(a.DeleteBranch("main").Ok);
    }

    [Fact]
    public void UndoLastCommit_keeps_the_file_changes_collected()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Commit("b.txt", "two\n", "second");

        var r = Actions(t).UndoLastCommit();

        Assert.True(r.Ok);
        Assert.True(File.Exists(Path.Combine(t.Path, "b.txt")));
        Assert.Equal(new[] { "b.txt" }, new GitActions(t.Runner, t.Repo).StagedPaths());
        Assert.Equal(1, int.Parse(t.Git("rev-list", "--count", "HEAD").Trim()));
    }

    [Fact]
    public void UndoLastCommit_refuses_when_there_is_no_commit_or_only_one()
    {
        using var t = new TempRepo();
        Assert.False(Actions(t).UndoLastCommit().Ok);

        t.Commit("a.txt", "one\n");
        var r = Actions(t).UndoLastCommit();

        Assert.False(r.Ok);
        Assert.True(t.Repo.HasCommits());
    }

    [Fact]
    public void Fetch_and_Push_and_Pull_work_with_origin()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.ConnectOrigin("main");
        var a = Actions(t);

        Assert.True(a.Fetch().Ok);

        t.Commit("b.txt", "two\n", "second");
        Assert.True(a.Push().Ok);
        Assert.Equal(t.Repo.HeadCommit(), t.GitIn(t.RemotePath, "rev-parse", "main").Trim());
        Assert.True(a.Pull().Ok);
    }

    [Fact]
    public void Fetch_fails_with_a_message_when_there_is_no_origin_to_reach()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("remote", "add", "origin", Path.Combine(t.Path, "missing.git"));

        var r = Actions(t).Fetch();

        Assert.False(r.Ok);
        Assert.NotEmpty(r.Message);
    }

    [Fact]
    public void Pull_that_cannot_rebase_is_cancelled_and_leaves_the_project_as_it_was()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.ConnectOrigin("main");
        t.Git("branch", "--set-upstream-to=origin/main", "main");

        // GitHub gets a change to a.txt from a second clone; the local copy changes the same line.
        var other = Path.Combine(Path.GetDirectoryName(t.Path)!, "other");
        t.GitIn(Path.GetDirectoryName(t.Path)!, "clone", "-b", "main", t.RemotePath, "other");
        t.GitIn(other, "config", "user.name", "Other");
        t.GitIn(other, "config", "user.email", "other@example.com");
        File.WriteAllText(Path.Combine(other, "a.txt"), "from github\n");
        t.GitIn(other, "commit", "-am", "github edit");
        t.GitIn(other, "push", "origin", "HEAD:main");
        t.Commit("a.txt", "from local\n", "local edit");
        var before = t.Repo.HeadCommit();

        var r = Actions(t).Pull();

        Assert.False(r.Ok);
        Assert.Contains("nothing was changed", r.Message);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Equal("main", t.Repo.CurrentBranch());
        Assert.Equal("from local\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
    }

    [Fact]
    public void Push_refuses_when_not_on_a_branch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("checkout", "--detach");

        Assert.False(Actions(t).Push().Ok);
    }

    [Fact]
    public void Tags_can_be_listed_sent_and_deleted_here_and_on_github()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.ConnectOrigin("main");
        t.Git("tag", "-a", "v1.0.0", "-m", "first release");
        var a = Actions(t);

        Assert.Contains("v1.0.0", a.TagsText());
        Assert.Contains("first release", a.TagsText());
        Assert.True(a.PushAllTags().Ok);
        Assert.Contains("v1.0.0", t.GitIn(t.RemotePath, "tag"));

        var r = a.DeleteTag("v1.0.0");

        Assert.True(r.Ok);
        Assert.Contains("GitHub", r.Message);
        Assert.DoesNotContain("v1.0.0", t.Git("tag"));
        Assert.DoesNotContain("v1.0.0", t.GitIn(t.RemotePath, "tag"));
    }

    [Fact]
    public void DeleteTag_reports_a_tag_that_exists_nowhere_and_a_bad_name()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.ConnectOrigin("main");
        var a = Actions(t);

        Assert.False(a.DeleteTag("nope").Ok);
        Assert.False(a.DeleteTag("").Ok);
        Assert.False(a.DeleteTag("-d").Ok);
    }
}
