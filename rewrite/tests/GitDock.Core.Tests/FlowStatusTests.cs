using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class FlowStatusTests
{
    // ---- wording (pure) ----

    [Fact]
    public void A_task_branch_with_changes_and_sync_numbers()
    {
        var s = new FlowStatus("task/fix-menu", "staging", 3, new SyncCount(2, 5));

        Assert.False(s.OnSharedVersion);
        Assert.True(s.CanGoBack);
        Assert.Equal("Your task: task/fix-menu", s.BranchLine);
        Assert.Equal("Reviewed work is collected in: staging", s.BaseLine);
        Assert.Equal("3 file(s) changed and not sent yet.", s.ChangesLine);
        Assert.Equal("Compared with staging: 2 of yours not in it yet, 5 new from others.", s.SyncLine);
    }

    [Fact]
    public void On_the_base_branch_it_is_the_shared_version_and_back_is_off()
    {
        var s = new FlowStatus("staging", "staging", 0, null);

        Assert.True(s.OnSharedVersion);
        Assert.False(s.CanGoBack);
        Assert.Equal("You are on: staging  (the shared version)", s.BranchLine);
        Assert.Equal("No unsent changes.", s.ChangesLine);
        Assert.Equal(string.Empty, s.SyncLine);
    }

    [Fact]
    public void Main_counts_as_shared_even_when_the_base_is_staging()
    {
        var s = new FlowStatus("main", "staging", 0, null);

        Assert.True(s.OnSharedVersion);
        Assert.True(s.CanGoBack);
    }

    [Fact]
    public void A_detached_head_says_so()
    {
        var s = new FlowStatus(null, "main", 0, null);

        Assert.False(s.OnSharedVersion);
        Assert.Equal("You are not on any branch right now.", s.BranchLine);
    }

    // ---- reading a real repository ----

    [Fact]
    public void Read_counts_unsent_files_and_how_far_task_and_staging_moved_apart()
    {
        using var t = new TempRepo();
        t.Commit("f.txt", "one");
        t.Git("branch", "staging");
        t.ConnectOrigin("main", "staging");

        t.Git("checkout", "-b", "task/fix-menu");
        t.Commit("mine.txt", "my work");

        t.Git("checkout", "staging");
        t.Commit("theirs.txt", "a colleague's work");
        t.Git("push", "origin", "staging");
        t.Git("checkout", "task/fix-menu");

        t.Write("wip.txt", "not committed");

        var s = FlowStatus.Read(t.Repo);

        Assert.Equal("task/fix-menu", s.Branch);
        Assert.Equal("staging", s.BaseBranch);
        Assert.Equal(1, s.Changes);
        Assert.Equal(new SyncCount(1, 1), s.Sync);
    }

    [Fact]
    public void Read_without_github_has_no_sync_numbers()
    {
        using var t = new TempRepo();
        t.Commit("f.txt", "one");

        var s = FlowStatus.Read(t.Repo);

        Assert.Equal("main", s.Branch);
        Assert.Equal("main", s.BaseBranch);
        Assert.Null(s.Sync);
        Assert.Equal(string.Empty, s.SyncLine);
    }

    [Fact]
    public void CompareWithBase_is_null_for_a_branch_github_does_not_have()
    {
        using var t = new TempRepo();
        t.Commit("f.txt", "one");
        t.ConnectOrigin("main");

        Assert.Null(t.Repo.CompareWithBase("staging"));
        Assert.Equal(new SyncCount(0, 0), t.Repo.CompareWithBase("main"));
    }
}
