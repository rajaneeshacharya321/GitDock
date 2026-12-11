using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitStashActionsTests
{
    private static GitStashActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    [Fact]
    public void Stash_puts_changed_and_new_files_aside_and_Pop_brings_them_back()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Path.Combine(t.Path, "a.txt");
        var b = Path.Combine(t.Path, "b.txt");
        File.WriteAllText(a, "changed\n");
        File.WriteAllText(b, "new\n");

        Assert.True(Actions(t).Stash().Ok);
        Assert.DoesNotContain("changed", File.ReadAllText(a));
        Assert.False(File.Exists(b));

        Assert.True(Actions(t).Pop().Ok);
        Assert.Contains("changed", File.ReadAllText(a));
        Assert.True(File.Exists(b));
    }

    [Fact]
    public void Stash_with_nothing_changed_says_so()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");

        var r = Actions(t).Stash();

        Assert.True(r.Ok);
        Assert.Equal("There are no changes to put aside.", r.Message);
    }

    [Fact]
    public void Stash_needs_a_first_commit()
    {
        using var t = new TempRepo();

        Assert.False(Actions(t).Stash().Ok);
    }

    [Fact]
    public void Pop_with_nothing_set_aside_says_so()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");

        var r = Actions(t).Pop();

        Assert.False(r.Ok);
        Assert.Equal("There is nothing set aside.", r.Message);
    }

    [Fact]
    public void Pop_that_clashes_keeps_the_changes_aside()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        var a = Path.Combine(t.Path, "a.txt");
        File.WriteAllText(a, "mine\n");
        Actions(t).Stash();
        t.Commit("a.txt", "theirs\n", "other change");

        var r = Actions(t).Pop();

        Assert.False(r.Ok);
        Assert.NotEqual("", t.Git("stash", "list").Trim());
    }
}
