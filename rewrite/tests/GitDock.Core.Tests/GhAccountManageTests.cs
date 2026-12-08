using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>ACC-03: sign out of one account, and the arguments for adding another one.</summary>
public class GhAccountManageTests
{
    [Fact]
    public void SignOut_asks_gh_to_log_out_exactly_that_user()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());

        new GhClient(runner).SignOut("bob");

        Assert.Equal(new[] { "auth", "logout", "--hostname", "github.com", "--user", "bob" }, Assert.Single(runner.Calls).Args);
    }

    [Fact]
    public void SignOut_throws_when_gh_refuses()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("not logged in")));

        Assert.Throws<GitException>(() => gh.SignOut("bob"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("--not a name")]
    [InlineData("a b")]
    public void SignOut_refuses_a_bad_name_without_calling_gh(string login)
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());

        Assert.Throws<ArgumentException>(() => new GhClient(runner).SignOut(login));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public void LoginArguments_ask_for_the_browser_sign_in_with_the_everyday_permissions()
    {
        var args = GhClient.LoginArguments();

        Assert.Equal(
            new[] { "auth", "login", "--hostname", "github.com", "--git-protocol", "https", "--web",
                    "--scopes", "repo,workflow,gist,read:org,delete_repo,user:follow" },
            args);
    }

    [Fact]
    public void LoginArguments_add_extra_permissions_once()
    {
        var args = GhClient.LoginArguments(new[] { "admin:org", "repo" });

        Assert.Equal("repo,workflow,gist,read:org,delete_repo,user:follow,admin:org", args[^1]);
    }
}
