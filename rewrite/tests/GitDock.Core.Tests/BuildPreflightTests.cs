using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class BuildPreflightTests
{
    private static GhAccount Account(bool workflow = true, string id = "42")
        => new("me", id, workflow, "repo", Array.Empty<string>());

    private static PreflightResult Check(bool build = true, string? git = "2.45.0", string? gh = "2.60.0",
        GhAccount? account = null, string note = "", int setupExit = 0, Action? onSetup = null)
        => BuildPreflight.Check(build, () => git, () => gh, () => (account, note),
            () => { onSetup?.Invoke(); return new GitResult(setupExit, "", setupExit == 0 ? "" : "boom"); });

    [Fact]
    public void Ready_gives_the_login_and_number()
    {
        var result = Check(account: Account());
        Assert.True(result.Ok);
        Assert.Equal("me", result.Login);
        Assert.Equal(42, result.UserId);
    }

    [Theory]
    [InlineData(null, "2.60.0", "Git is needed")]
    [InlineData("2.45.0", null, "GitHub CLI")]
    public void Missing_tool_stops(string? git, string? gh, string expected)
        => Assert.Contains(expected, Check(git: git, gh: gh, account: Account()).Message);

    [Fact]
    public void Not_signed_in_stops_before_setup()
    {
        var ran = false;
        var result = Check(account: null, onSetup: () => ran = true);
        Assert.False(result.Ok);
        Assert.False(ran);
    }

    [Fact]
    public void Build_needs_the_workflow_permission_but_upload_alone_does_not()
    {
        Assert.False(Check(build: true, account: Account(workflow: false)).Ok);
        Assert.True(Check(build: false, account: Account(workflow: false)).Ok);
    }

    [Fact]
    public void Failed_credential_setup_stops()
    {
        var result = Check(account: Account(), setupExit: 1);
        Assert.False(result.Ok);
        Assert.Contains("boom", result.Message);
    }
}
