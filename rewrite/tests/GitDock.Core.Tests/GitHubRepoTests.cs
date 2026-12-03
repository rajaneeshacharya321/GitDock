using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitHubRepoTests
{
    [Theory]
    [InlineData("https://github.com/club/app.git", "club/app")]
    [InlineData("https://github.com/club/app", "club/app")]
    [InlineData("https://github.com/club/app/", "club/app")]
    [InlineData("git@github.com:club/my.app.git", "club/my.app")]
    [InlineData("ssh://git@github.com/club/app.git", "club/app")]
    [InlineData("https://user@GitHub.com/Club/App.git\n", "Club/App")]
    [InlineData("https://gitlab.com/club/app.git", null)]
    [InlineData("C:/repos/origin.git", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseGitHubRepo_reads_owner_and_name(string? url, string? expected)
        => Assert.Equal(expected, GitRepo.ParseGitHubRepo(url));

    [Fact]
    public void GitHubRepo_is_null_without_a_github_origin()
    {
        using var t = new TempRepo();
        t.Commit("f.txt", "one");
        Assert.Null(t.Repo.GitHubRepo());

        t.ConnectOrigin("main");
        Assert.Null(t.Repo.GitHubRepo()); // a local folder, not GitHub

        t.Git("remote", "set-url", "origin", "https://github.com/club/app.git");
        Assert.Equal("club/app", t.Repo.GitHubRepo());
    }
}
