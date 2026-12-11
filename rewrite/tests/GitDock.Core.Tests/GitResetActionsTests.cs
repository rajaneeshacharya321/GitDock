using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitResetActionsTests
{
    private static GitResetActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    private static string Backups(TempRepo t) => t.Git("branch", "--list", "gitdock-backup-*").Trim();

    [Fact]
    public void ResetHard_goes_back_and_keeps_the_old_commits_on_a_safety_branch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        var first = t.Repo.HeadCommit();
        t.Commit("b.txt", "two\n", "add b");
        var second = t.Repo.HeadCommit();

        var r = Actions(t).ResetHard(first[..7], "RESET");

        Assert.True(r.Ok);
        Assert.Equal(first, t.Repo.HeadCommit());
        Assert.False(File.Exists(Path.Combine(t.Path, "b.txt")));
        var backup = Backups(t).TrimStart('*', ' ');
        Assert.Contains(backup, r.Message);
        Assert.Equal(second, t.Git("rev-parse", backup).Trim());
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("RESET ")]
    [InlineData("")]
    [InlineData(null)]
    public void ResetHard_does_nothing_without_the_exact_word(string? word)
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        var first = t.Repo.HeadCommit();
        t.Commit("b.txt", "two\n", "add b");
        var second = t.Repo.HeadCommit();

        Assert.False(Actions(t).ResetHard(first, word).Ok);
        Assert.Equal(second, t.Repo.HeadCommit());
        Assert.Equal("", Backups(t));
    }

    [Theory]
    [InlineData("--soft")]
    [InlineData("deadbeef")]
    public void ResetHard_leaves_no_safety_branch_for_a_commit_that_does_not_exist(string id)
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");

        Assert.False(Actions(t).ResetHard(id, "RESET").Ok);
        Assert.Equal("", Backups(t));
    }
}
