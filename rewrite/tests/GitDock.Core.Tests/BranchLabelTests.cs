using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class BranchLabelTests
{
    [Fact]
    public void Shows_the_branch_of_a_project_folder()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");

        var label = BuildSource.BranchLabel(t.Runner, t.Repo.Directory);

        Assert.Equal("branch: " + t.Repo.CurrentBranch(), label);
    }

    [Fact]
    public void Names_folders_without_git_zips_and_missing_paths()
    {
        using var t = new TempRepo();
        var root = Path.Combine(Path.GetTempPath(), "gitdock-bl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var zip = Path.Combine(root, "app.zip");
            File.WriteAllText(zip, "x");

            Assert.Equal("new repository", BuildSource.BranchLabel(t.Runner, root));
            Assert.Equal("branch: main", BuildSource.BranchLabel(t.Runner, zip));
            Assert.Equal("", BuildSource.BranchLabel(t.Runner, Path.Combine(root, "gone")));
            Assert.Equal("", BuildSource.BranchLabel(t.Runner, "  "));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
