using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoActionsTests
{
    private sealed class Fake : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return new GitResult(0, "", "");
        }
    }

    [Theory]
    [InlineData("my-app_1.0", true)]
    [InlineData("-x", false)]
    [InlineData("..", false)]
    [InlineData("a b", false)]
    [InlineData("a/b", false)]
    public void IsValidName_follows_the_old_rule(string name, bool ok)
        => Assert.Equal(ok, RepoActions.IsValidName(name));

    [Fact]
    public void Create_asks_gh_for_the_chosen_visibility()
    {
        var gh = new Fake();

        Assert.True(new RepoActions(gh).Create("me", "app", true).Ok);
        Assert.False(new RepoActions(gh).Create("me", "bad name", true).Ok);
        Assert.Equal(new[] { "repo create me/app --private" }, gh.Calls);
    }

    [Fact]
    public void Backup_clones_a_mirror_into_name_dot_git()
    {
        var gh = new Fake();
        var root = Path.Combine(Path.GetTempPath(), "gitdock-bk-" + Guid.NewGuid().ToString("N"));
        var folder = Path.Combine(root, "app.git");

        Assert.Equal(folder, new RepoActions(gh).Backup("me", "app", root).Folder);
        Assert.False(new RepoActions(gh).Backup("me", "-x", root).Ok);
        Assert.Equal(new[] { $"repo clone me/app {folder} -- --mirror" }, gh.Calls);
    }

    [Fact]
    public void Clone_refuses_a_folder_that_has_files()
    {
        var gh = new Fake();
        var root = Path.Combine(Path.GetTempPath(), "gitdock-rc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "app"));
        File.WriteAllText(Path.Combine(root, "app", "a.txt"), "x");
        try
        {
            Assert.False(new RepoActions(gh).Clone("me", "app", root).Ok);
            Assert.Empty(gh.Calls);
            Assert.Equal(Path.Combine(root, "other"), new RepoActions(gh).Clone("me", "other", root).Folder);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
