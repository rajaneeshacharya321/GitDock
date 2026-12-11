using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class PreCommandTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "gd-pre-" + Guid.NewGuid().ToString("N"));

    public PreCommandTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_command_runs_nothing(string command)
    {
        var shell = new FakeToolRunner(_ => FakeToolRunner.Ok());

        var r = new PreCommand(shell).Run(command, _folder);

        Assert.True(r.Ok);
        Assert.Empty(shell.Calls);
    }

    [Fact]
    public void The_command_runs_in_the_project_folder_and_its_first_lines_are_kept()
    {
        var many = string.Join("\n", Enumerable.Range(1, 30).Select(i => "line " + i));
        var shell = new FakeToolRunner(_ => FakeToolRunner.Ok(many));

        var r = new PreCommand(shell).Run("npm run build", _folder);

        Assert.True(r.Ok);
        Assert.Equal(_folder, shell.Calls.Single().Directory);
        Assert.Equal(PreCommand.MaxLines, r.Lines.Count);
        Assert.Equal("line 1", r.Lines[0]);
    }

    [Fact]
    public void A_failing_command_is_a_failure_with_what_it_said()
    {
        var shell = new FakeToolRunner(_ => FakeToolRunner.Fail("tests failed", 2));

        var r = new PreCommand(shell).Run("make test", _folder);

        Assert.False(r.Ok);
        Assert.Contains("Your command failed", r.Message);
        Assert.Contains("tests failed", r.Message);
    }

    [Fact]
    public void A_missing_folder_is_reported_without_running_anything()
    {
        var shell = new FakeToolRunner(_ => FakeToolRunner.Ok());

        var r = new PreCommand(shell).Run("echo hi", Path.Combine(_folder, "nope"));

        Assert.False(r.Ok);
        Assert.Empty(shell.Calls);
    }

    [Fact]
    public void A_real_shell_runs_the_command_and_leaves_no_script_behind()
    {
        var before = Directory.GetFiles(Path.GetTempPath(), "gitdock-pre-*").Length;

        var r = new PreCommand(PreCommand.CreateShell()).Run("echo hello-gitdock", _folder);

        Assert.True(r.Ok);
        Assert.Contains("hello-gitdock", r.Lines);
        Assert.Equal(before, Directory.GetFiles(Path.GetTempPath(), "gitdock-pre-*").Length);
    }
}
