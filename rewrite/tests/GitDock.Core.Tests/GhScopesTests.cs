using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Ports of scopetest.ps1 (Get-ScopesFor) plus the permission rules around it.</summary>
public class GhScopesTests
{
    private const string TwoFailedFirst = @"github.com
  X Failed to log in to github.com account alice (keyring)
  - Active account: false
  - Token scopes: 'delete_repo', 'gist', 'read:org', 'repo', 'workflow'
  ✓ Logged in to github.com account bob (keyring)
  - Active account: true
  - Git operations protocol: https
  - Token: gho_************************************
  - Token scopes: 'admin:org', 'delete_repo', 'gist', 'repo', 'workflow'
";

    private const string TwoOtherOrder = @"github.com
  ✓ Logged in to github.com account alice (keyring)
  - Active account: true
  - Token scopes: 'delete_repo', 'gist', 'read:org', 'repo', 'workflow'

  ✓ Logged in to github.com account bob (keyring)
  - Active account: false
  - Token scopes: 'admin:org', 'gist', 'repo'
";

    private const string OldFormat = @"github.com
  ✓ Logged in to github.com as carol (keyring)
  - Token scopes: 'gist', 'repo'
";

    private const string OneAccount = @"github.com
  ✓ Logged in to github.com account dave (keyring)
  - Active account: true
  - Token scopes: 'gist', 'repo', 'workflow'
";

    private const string NoScopesLine = @"github.com
  ✓ Logged in to github.com account erin (keyring)
  - Active account: true
  - Token: gho_****
";

    // ---- For ----

    [Fact]
    public void Two_accounts_alice_gets_her_own_scopes()
    {
        var scopes = GhScopes.For(TwoFailedFirst, "alice");
        Assert.DoesNotContain("admin:org", scopes);
        Assert.Contains("workflow", scopes);
    }

    [Fact]
    public void Two_accounts_bob_gets_his_own_scopes()
        => Assert.Contains("admin:org", GhScopes.For(TwoFailedFirst, "bob"));

    [Fact]
    public void Two_accounts_other_order_alice_has_no_admin_org()
        => Assert.DoesNotContain("admin:org", GhScopes.For(TwoOtherOrder, "alice"));

    [Fact]
    public void Two_accounts_other_order_bob_has_admin_org_but_no_workflow()
    {
        var scopes = GhScopes.For(TwoOtherOrder, "bob");
        Assert.Contains("admin:org", scopes);
        Assert.DoesNotContain("workflow", scopes);
    }

    [Fact]
    public void Unknown_login_among_several_accounts_gets_nothing()
        => Assert.Equal("", GhScopes.For(TwoFailedFirst, "zed"));

    [Fact]
    public void Login_is_matched_without_regard_to_case()
        => Assert.Contains("admin:org", GhScopes.For(TwoFailedFirst, "BOB"));

    [Fact]
    public void Old_format_with_as_NAME_is_understood()
        => Assert.Contains("repo", GhScopes.For(OldFormat, "carol"));

    [Fact]
    public void One_account_is_used_even_if_the_login_differs_in_case()
        => Assert.Contains("workflow", GhScopes.For(OneAccount, "Dave"));

    [Fact]
    public void One_account_is_used_even_if_the_login_is_unknown()
        => Assert.Contains("workflow", GhScopes.For(OneAccount, null));

    [Fact]
    public void No_scopes_line_gives_empty()
        => Assert.Equal("", GhScopes.For(NoScopesLine, "erin"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Empty_text_gives_empty(string? text)
        => Assert.Equal("", GhScopes.For(text, "x"));

    [Fact]
    public void Windows_line_endings_do_not_matter()
        => Assert.Contains("admin:org", GhScopes.For(TwoFailedFirst.Replace("\n", "\r\n"), "bob"));

    // ---- Split ----

    [Theory]
    [InlineData("'repo', 'gist'")]
    [InlineData("repo, gist")]
    [InlineData("repo gist")]
    [InlineData("  'repo','gist'  ")]
    public void Split_finds_the_names(string text)
        => Assert.Equal(new[] { "repo", "gist" }, GhScopes.Split(text));

    [Fact]
    public void Split_of_null_is_empty()
        => Assert.Empty(GhScopes.Split(null));

    // ---- Missing ----

    [Fact]
    public void Missing_lists_the_everyday_permissions_that_are_absent_in_a_fixed_order()
        => Assert.Equal(
            new[] { "workflow", "read:org", "delete_repo", "user:follow" },
            GhScopes.Missing("'gist', 'repo'"));

    [Fact]
    public void Missing_is_empty_when_everything_is_there()
        => Assert.Empty(GhScopes.Missing("'repo', 'workflow', 'gist', 'read:org', 'delete_repo', 'user:follow'"));

    [Fact]
    public void Unknown_scopes_report_nothing_missing()
    {
        Assert.Empty(GhScopes.Missing(""));
        Assert.Empty(GhScopes.Missing(null));
    }

    [Theory]
    [InlineData("write:org")]
    [InlineData("admin:org")]
    public void A_wider_org_permission_counts_for_read_org(string wider)
        => Assert.DoesNotContain("read:org",
            GhScopes.Missing($"'repo', 'workflow', 'gist', '{wider}', 'delete_repo', 'user:follow'"));

    [Fact]
    public void The_user_permission_counts_for_user_follow()
        => Assert.DoesNotContain("user:follow",
            GhScopes.Missing("'repo', 'workflow', 'gist', 'read:org', 'delete_repo', 'user'"));

    [Fact]
    public void A_narrower_org_permission_does_not_count_for_a_wider_one()
        => Assert.Contains("read:org", GhScopes.Missing("'repo', 'workflow', 'gist', 'delete_repo', 'user:follow'"));

    // ---- HasTeamScope ----

    [Fact]
    public void Team_scope_present() => Assert.True(GhScopes.HasTeamScope("'admin:org', 'repo'"));

    [Fact]
    public void Team_scope_absent() => Assert.False(GhScopes.HasTeamScope("'repo', 'read:org'"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_scopes_count_as_team_scope_granted(string? text)
        => Assert.True(GhScopes.HasTeamScope(text));
}
