using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>ACC-04: finding out which Git and GitHub CLI versions are installed.</summary>
public class ToolVersionsTests
{
    [Theory]
    [InlineData("git version 2.45.0.windows.1\n", "2.45.0")]
    [InlineData("git version 2.39.5 (Apple Git-154)", "2.39.5")]
    [InlineData("git version 2.43\r\n", "2.43")]
    public void ParseGit_takes_the_number_after_git_version(string text, string expected)
        => Assert.Equal(expected, ToolVersions.ParseGit(text));

    [Theory]
    [InlineData("gh version 2.48.1 (2024-06-05)\nhttps://github.com/cli/cli/releases/tag/v2.48.1\n", "2.48.1")]
    [InlineData("gh version 2.60.0", "2.60.0")]
    public void ParseGh_takes_the_number_after_gh_version(string text, string expected)
        => Assert.Equal(expected, ToolVersions.ParseGh(text));

    [Theory]
    [InlineData("")]
    [InlineData("command not found")]
    [InlineData("git version")]
    public void Parsers_return_null_for_text_without_a_version(string text)
    {
        Assert.Null(ToolVersions.ParseGit(text));
        Assert.Null(ToolVersions.ParseGh(text));
    }

    [Fact]
    public void Read_runs_the_version_command_and_parses_it()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("gh version 2.48.1 (2024-06-05)\n"));

        Assert.Equal("2.48.1", ToolVersions.ReadGh(runner));
        Assert.Equal(new[] { "--version" }, Assert.Single(runner.Calls).Args);
    }

    [Fact]
    public void Read_returns_null_when_the_program_cannot_be_started()
    {
        var runner = new FakeToolRunner(_ => new GitResult(-1, "", "Could not start git."));

        Assert.Null(ToolVersions.ReadGit(runner));
    }

    [Fact]
    public void Read_returns_null_when_the_command_fails()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Fail("boom"));

        Assert.Null(ToolVersions.ReadGh(runner));
    }
}
