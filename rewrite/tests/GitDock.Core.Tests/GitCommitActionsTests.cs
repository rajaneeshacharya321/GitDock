using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitCommitActionsTests
{
    private static GitCommitActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    [Theory]
    [InlineData("abc1234", true)]
    [InlineData("ABCDEF0123456789abcdef0123456789abcdef01", true)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("--help", false)]
    [InlineData("HEAD", false)]
    [InlineData("abc1234; rm", false)]
    public void IsValidCommitId_accepts_only_hex_ids(string id, bool expected)
        => Assert.Equal(expected, GitCommitActions.IsValidCommitId(id));

    [Fact]
    public void ShowCommit_has_the_message_the_file_and_the_patch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "add a");
        var id = t.Repo.HeadCommit();

        var text = Actions(t).ShowCommit(id[..7]);

        Assert.Contains("add a", text);
        Assert.Contains("a.txt", text);
        Assert.Contains("+one", text);
    }

    [Fact]
    public void ShowCommit_refuses_something_that_is_not_a_commit_id()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");

        Assert.Throws<ArgumentException>(() => Actions(t).ShowCommit("--output=x"));
    }

    [Fact]
    public void Revert_adds_a_new_commit_that_undoes_the_picked_one()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        t.Commit("b.txt", "two\n", "add b");
        var id = t.Repo.HeadCommit();

        var r = Actions(t).Revert(id[..7]);

        Assert.True(r.Ok);
        Assert.False(File.Exists(Path.Combine(t.Path, "b.txt")));
        Assert.Equal(3, int.Parse(t.Git("rev-list", "--count", "HEAD").Trim()));
    }

    [Fact]
    public void Revert_with_a_conflict_is_cancelled_and_leaves_the_project_as_it_was()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        t.Commit("a.txt", "two\n", "second");
        var second = t.Repo.HeadCommit();
        t.Commit("a.txt", "three\n", "third");
        var before = t.Repo.HeadCommit();

        var r = Actions(t).Revert(second);

        Assert.False(r.Ok);
        Assert.Contains("cancelled", r.Message);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Equal("three\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
        Assert.Empty(t.Repo.Status());
    }

    [Fact]
    public void CherryPick_copies_a_commit_from_another_branch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("checkout", "-b", "other");
        t.Commit("b.txt", "two\n", "add b");
        var id = t.Repo.HeadCommit();
        t.Git("checkout", "main");

        var r = Actions(t).CherryPick(id[..7]);

        Assert.True(r.Ok);
        Assert.True(File.Exists(Path.Combine(t.Path, "b.txt")));
        Assert.Equal("main", t.Repo.CurrentBranch());
    }

    [Fact]
    public void CherryPick_with_a_conflict_is_cancelled_and_leaves_the_project_as_it_was()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("checkout", "-b", "other");
        t.Commit("a.txt", "from other\n", "other edit");
        var id = t.Repo.HeadCommit();
        t.Git("checkout", "main");
        t.Commit("a.txt", "from main\n", "main edit");
        var before = t.Repo.HeadCommit();

        var r = Actions(t).CherryPick(id);

        Assert.False(r.Ok);
        Assert.Contains("cancelled", r.Message);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Equal("from main\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
        Assert.Empty(t.Repo.Status());
    }

    [Fact]
    public void Revert_and_CherryPick_refuse_a_missing_or_bad_id()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Actions(t);

        Assert.False(a.Revert("").Ok);
        Assert.False(a.Revert("--abort").Ok);
        Assert.False(a.CherryPick("").Ok);
        Assert.False(a.CherryPick("-x").Ok);
    }

    [Fact]
    public void CreateTag_makes_an_annotated_tag_on_the_picked_commit_with_the_name_as_default_message()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        var first = t.Repo.HeadCommit();
        t.Commit("b.txt", "two\n", "second");

        var r = Actions(t).CreateTag("v1.0.0", "", first[..7], push: false);

        Assert.True(r.Ok);
        Assert.Equal(first, t.Git("rev-list", "-n", "1", "v1.0.0").Trim());
        Assert.Equal("tag", t.Git("for-each-ref", "--format=%(objecttype)", "refs/tags/v1.0.0").Trim());
        Assert.Contains("v1.0.0", t.Git("tag", "-n"));
    }

    [Fact]
    public void CreateTag_without_a_commit_tags_where_you_are_and_can_send_it_to_github()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.ConnectOrigin("main");

        var r = Actions(t).CreateTag("v2.0.0", "second release", null, push: true);

        Assert.True(r.Ok);
        Assert.Contains("GitHub", r.Message);
        Assert.Contains("v2.0.0", t.GitIn(t.RemotePath, "tag"));
        Assert.Contains("second release", t.Git("tag", "-n"));
    }

    [Fact]
    public void CreateTag_reports_a_failed_send_but_keeps_the_local_tag()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("remote", "add", "origin", Path.Combine(t.Path, "missing.git"));

        var r = Actions(t).CreateTag("v3.0.0", null, null, push: true);

        Assert.False(r.Ok);
        Assert.Contains("created here", r.Message);
        Assert.Contains("v3.0.0", t.Git("tag"));
    }

    [Fact]
    public void CreateTag_refuses_bad_names_bad_ids_and_existing_tags()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Actions(t);

        Assert.False(a.CreateTag("bad name", null, null, false).Ok);
        Assert.False(a.CreateTag("-d", null, null, false).Ok);
        Assert.False(a.CreateTag("v1", null, "--all", false).Ok);
        Assert.True(a.CreateTag("v1", null, null, false).Ok);
        Assert.False(a.CreateTag("v1", null, null, false).Ok);
    }
}
