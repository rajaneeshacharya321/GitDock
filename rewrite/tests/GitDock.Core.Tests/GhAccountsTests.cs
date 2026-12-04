using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GhAccountsTests
{
    private const string Two = "github.com\r\n  ✓ Logged in to github.com account alice (keyring)\r\n  - Active account: false\r\n\r\n  ✓ Logged in to github.com account bob (keyring)\r\n";

    [Fact]
    public void ListAccounts_returns_every_account_in_order()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok(Two)));

        Assert.Equal(new[] { "alice", "bob" }, gh.ListAccounts());
    }

    [Fact]
    public void ListAccounts_still_reads_the_list_when_gh_reports_failure()
    {
        var gh = new GhClient(new FakeToolRunner(_ => new GitResult(1, "", Two)));

        Assert.Equal(2, gh.ListAccounts().Count);
    }

    [Fact]
    public void ListAccounts_is_empty_when_not_signed_in()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("You are not logged into any GitHub hosts.")));

        Assert.Empty(gh.ListAccounts());
    }

    [Fact]
    public void SwitchAccount_asks_gh_for_that_user()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());

        new GhClient(runner).SwitchAccount("bob");

        Assert.Equal(new[] { "auth", "switch", "--hostname", "github.com", "--user", "bob" }, Assert.Single(runner.Calls).Args);
    }

    [Fact]
    public void SwitchAccount_throws_when_gh_refuses()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("no account found")));

        Assert.Throws<GitException>(() => gh.SwitchAccount("bob"));
    }

    [Fact]
    public void SwitchAccount_refuses_a_bad_name_without_calling_gh()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok());

        Assert.Throws<ArgumentException>(() => new GhClient(runner).SwitchAccount("--not a name"));
        Assert.Empty(runner.Calls);
    }
}
