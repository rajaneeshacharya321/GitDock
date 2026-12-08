using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>ACC-01: one row per signed-in account, each with its own permissions (never another account's).</summary>
public class GhAccountOverviewTests
{
    private const string AllEveryday = "'delete_repo', 'gist', 'read:org', 'repo', 'user:follow', 'workflow'";

    private static string Block(string login, bool? active, string? scopes, bool failed = false)
    {
        var text = "  " + (failed ? "X Failed to log in" : "✓ Logged in") + " to github.com account " + login + " (keyring)\n";
        if (active is bool a) text += "  - Active account: " + (a ? "true" : "false") + "\n";
        text += "  - Git operations protocol: https\n  - Token: gho_************************************\n";
        if (scopes is not null) text += "  - Token scopes: " + scopes + "\n";
        return text + "\n";
    }

    private static string Status(params string[] blocks) => "github.com\n" + string.Concat(blocks);

    [Fact]
    public void Each_account_gets_its_own_scopes_and_the_active_flag()
    {
        var text = Status(
            Block("alice", true, AllEveryday),
            Block("bob", false, "'repo', 'admin:org'"));

        var rows = GhScopes.Overview(text);

        Assert.Equal(new[] { "alice", "bob" }, rows.Select(r => r.Login));
        Assert.Equal(new[] { true, false }, rows.Select(r => r.IsActive));
        Assert.Equal(AllEveryday, rows[0].Scopes);
        Assert.Equal("'repo', 'admin:org'", rows[1].Scopes);
    }

    [Fact]
    public void Missing_and_team_permission_are_worked_out_per_account()
    {
        var text = Status(
            Block("alice", true, AllEveryday),
            Block("bob", false, "'repo', 'admin:org'"));

        var rows = GhScopes.Overview(text);

        Assert.Empty(rows[0].Missing);
        Assert.False(rows[0].HasTeamScope);
        Assert.Equal(new[] { "workflow", "gist", "delete_repo", "user:follow" }.OrderBy(x => x),
            rows[1].Missing.OrderBy(x => x));
        Assert.True(rows[1].HasTeamScope);
        Assert.All(rows, r => Assert.True(r.ScopesKnown));
    }

    [Fact]
    public void An_account_with_a_stale_sign_in_has_unknown_scopes_and_never_borrows_another_list()
    {
        var text = Status(
            Block("alice", true, AllEveryday),
            Block("bob", false, null, failed: true));

        var bob = GhScopes.Overview(text).Single(r => r.Login == "bob");

        Assert.False(bob.ScopesKnown);
        Assert.Equal(string.Empty, bob.Scopes);
        Assert.Empty(bob.Missing);
    }

    [Fact]
    public void The_old_one_account_format_without_an_active_line_counts_as_active()
    {
        var text = "github.com\n  ✓ Logged in to github.com as alice (keyring)\n  ✓ Token scopes: 'repo', 'workflow'\n";

        var row = Assert.Single(GhScopes.Overview(text));

        Assert.Equal("alice", row.Login);
        Assert.True(row.IsActive);
        Assert.Equal("'repo', 'workflow'", row.Scopes);
    }

    [Fact]
    public void With_several_accounts_and_no_active_line_the_fallback_login_decides_ignoring_case()
    {
        var text = Status(Block("alice", null, "'repo'"), Block("Bob", null, "'repo'"));

        Assert.DoesNotContain(GhScopes.Overview(text), r => r.IsActive);
        Assert.Equal("Bob", Assert.Single(GhScopes.Overview(text, "bob"), r => r.IsActive).Login);
    }

    [Fact]
    public void An_account_listed_twice_appears_once_with_the_first_block()
    {
        var text = Status(Block("alice", true, "'repo'"), Block("alice", false, "'gist'"));

        var row = Assert.Single(GhScopes.Overview(text));

        Assert.Equal("'repo'", row.Scopes);
        Assert.True(row.IsActive);
    }

    [Fact]
    public void Nothing_signed_in_gives_no_rows()
    {
        Assert.Empty(GhScopes.Overview("You are not logged into any GitHub hosts."));
        Assert.Empty(GhScopes.Overview(null));
    }

    [Fact]
    public void Client_reads_one_status_call_even_when_gh_reports_failure()
    {
        var runner = new FakeToolRunner(_ => new GitResult(1, "", Status(
            Block("alice", true, AllEveryday),
            Block("bob", false, null, failed: true))));

        var rows = new GhClient(runner).ListAccountRows();

        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "auth", "status", "--hostname", "github.com" }, Assert.Single(runner.Calls).Args);
    }

    [Fact]
    public void Client_gives_no_rows_when_not_signed_in()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("You are not logged into any GitHub hosts.")));

        Assert.Empty(gh.ListAccountRows());
    }
}
