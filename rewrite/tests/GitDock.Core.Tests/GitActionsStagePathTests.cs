using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitActionsStagePathTests
{
    private static GitActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    [Fact]
    public void Stage_collects_only_the_named_file()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Write("a.txt", "edited\n");
        t.Write("b.txt", "new\n");

        Actions(t).Stage("b.txt");

        Assert.Equal(new[] { "b.txt" }, Actions(t).StagedPaths());
    }

    [Fact]
    public void Stage_collects_a_removed_file()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        File.Delete(Path.Combine(t.Path, "a.txt"));

        Actions(t).Stage("a.txt");

        Assert.Equal(new[] { "a.txt" }, Actions(t).StagedPaths());
    }

    [Fact]
    public void Unstage_takes_one_file_out_and_keeps_the_others()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Write("a.txt", "edited\n");
        t.Write("b.txt", "new\n");
        Actions(t).StageAll();

        Actions(t).Unstage("a.txt");

        Assert.Equal(new[] { "b.txt" }, Actions(t).StagedPaths());
        Assert.Equal("edited\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
    }

    [Fact]
    public void Unstage_works_before_the_first_commit()
    {
        using var t = new TempRepo();
        t.Write("a.txt", "one\n");
        t.Write("b.txt", "two\n");
        Actions(t).StageAll();

        Actions(t).Unstage("a.txt");

        Assert.Equal(new[] { "b.txt" }, Actions(t).StagedPaths());
        Assert.True(File.Exists(Path.Combine(t.Path, "a.txt")));
    }
}
