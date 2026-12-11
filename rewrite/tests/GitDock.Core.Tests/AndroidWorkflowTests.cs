using System.Runtime.CompilerServices;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class AndroidWorkflowTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "gd-workflow-" + Guid.NewGuid().ToString("N"));

    public AndroidWorkflowTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { /* temp folder, best effort */ }
    }

    private void Put(string relative, string text = "x")
    {
        var path = Path.Combine(dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(dir, ".github", "workflows", name));

    // The Golden files were written by Ensure-Workflow in GitDock.ps1.
    private static string Golden(string name, [CallerFilePath] string here = "")
        => File.ReadAllText(Path.Combine(Path.GetDirectoryName(here)!, "Golden", name)).Replace("\r\n", "\n");

    [Theory]
    [InlineData("release-nowrapper.yml", true, false)]
    [InlineData("norelease-wrapper.yml", false, true)]
    public void Yaml_matches_the_PowerShell_app(string golden, bool release, bool wrapper)
        => Assert.Equal(Golden(golden),
            AndroidWorkflow.Yaml(new(Repo: "alexis/my-app", Release: release), wrapper));

    [Fact]
    public void Chosen_values_are_used()
    {
        var yaml = AndroidWorkflow.Yaml(new("21", "8.10.2", "app:assembleRelease", "tool"), false);
        Assert.Contains("java-version: '21'", yaml);
        Assert.Contains("gradle-version: '8.10.2'", yaml);
        Assert.Contains("run: gradle app:assembleRelease --no-daemon", yaml);
        Assert.Contains("name: tool-apk", yaml);
    }

    [Theory]
    [InlineData("17'\n  evil: x")]
    [InlineData("assemble && rm")]
    [InlineData("17\n")]
    [InlineData("")]
    public void Values_that_could_change_the_file_fall_back(string bad)
        => Assert.Equal(AndroidWorkflow.Yaml(new(), false), AndroidWorkflow.Yaml(new(bad, bad, bad, bad), false));

    [Fact]
    public void Android_project_without_a_workflow_gets_one()
    {
        Put("settings.gradle.kts");
        var plan = AndroidWorkflow.Prepare(dir, BuildType.AndroidApk, "", new(Repo: "me/app"));
        Assert.True(plan.Ok);
        Assert.Equal((BuildType.AndroidApk, "build.yml"), (plan.Type, plan.FileName));
        Assert.Contains("name: app-apk", Read("build.yml"));
        Assert.Contains("Created", plan.Message);
    }

    [Theory]
    [InlineData(BuildType.AndroidApk)]
    [InlineData(BuildType.ExistingWorkflow)]
    public void An_existing_file_is_kept(BuildType type)
    {
        Put("settings.gradle");
        Put(".github/workflows/build.yml", "mine");
        var plan = AndroidWorkflow.Prepare(dir, type, "build.yml", new());
        Assert.Equal(new WorkflowPlan(true, type, "build.yml"), plan);
        Assert.Equal("mine", Read("build.yml"));
    }

    [Theory]
    [InlineData(BuildType.AndroidApk)]
    [InlineData(BuildType.ExistingWorkflow)]
    public void Without_the_named_file_the_project_workflow_is_used(BuildType type)
    {
        Put(".github/workflows/a-lint.yml");
        Put(".github/workflows/z-Release.yaml");
        Put(".github/workflows/notes.txt");
        var plan = AndroidWorkflow.Prepare(dir, type, "build.yml", new());
        Assert.True(plan.Ok);
        Assert.Equal((BuildType.ExistingWorkflow, "z-Release.yaml"), (plan.Type, plan.FileName));
    }

    [Theory]
    [InlineData(BuildType.AndroidApk, "no settings.gradle")]
    [InlineData(BuildType.ExistingWorkflow, "no workflow file")]
    public void Nothing_to_run_is_an_error(BuildType type, string reason)
    {
        var plan = AndroidWorkflow.Prepare(dir, type, "build.yml", new());
        Assert.False(plan.Ok);
        Assert.Contains(reason, plan.Message);
        Assert.False(Directory.Exists(Path.Combine(dir, ".github")));
    }

    [Theory]
    [InlineData("../build.yml")]
    [InlineData("sub\\build.yml")]
    [InlineData("build.txt")]
    public void A_bad_file_name_is_refused(string name)
    {
        Put("settings.gradle");
        Assert.False(AndroidWorkflow.Prepare(dir, BuildType.AndroidApk, name, new()).Ok);
        Assert.False(Directory.Exists(Path.Combine(dir, ".github")));
    }

    [Fact]
    public void Commit_only_writes_nothing()
    {
        Put("settings.gradle");
        Assert.True(AndroidWorkflow.Prepare(dir, BuildType.CommitOnly, "build.yml", new()).Ok);
        Assert.False(Directory.Exists(Path.Combine(dir, ".github")));
    }
}
