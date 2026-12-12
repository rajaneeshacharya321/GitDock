using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ProjectOriginTests
{
    [Fact]
    public void Use_adds_then_replaces_origin()
    {
        var git = new GitRunner("git", new Dictionary<string, string>());
        var folder = Path.Combine(Path.GetTempPath(), "gitdock-po-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.False(ProjectOrigin.Use(git, folder, "me", "-x").Ok);
            git.Run(folder, "init");
            Assert.True(ProjectOrigin.Use(git, folder, "me", "one").Ok);
            Assert.True(ProjectOrigin.Use(git, folder, "me", "two").Ok);
            Assert.Equal("me/two", new GitRepo(git, folder).GitHubRepo());
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }
    }
}
