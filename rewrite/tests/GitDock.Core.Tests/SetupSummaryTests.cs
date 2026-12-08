using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>ACC-04: the setup card text, which button it offers, and the permission-grant arguments.</summary>
public class SetupSummaryTests
{
    private const string Everyday = "'delete_repo', 'gist', 'read:org', 'repo', 'user:follow', 'workflow'";

    private static GhAccount Account(string scopes)
        => new("alice", "1", true, scopes, GhScopes.Missing(scopes));

    [Fact]
    public void Everything_ready_offers_sign_in_again_and_no_install()
    {
        var s = SetupSummary.Describe("2.45.0", "2.48.1", Account(Everyday + ", 'admin:org'"));

        Assert.Equal("✓  2.45.0", s.GitLine);
        Assert.Equal("✓  2.48.1", s.GhLine);
        Assert.Equal("alice", s.AccountLine);
        Assert.Equal("everything GitDock needs is granted", s.PermissionsLine);
        Assert.False(s.CanInstallTools);
        Assert.Equal(SetupAction.SignInAgain, s.Action);
        Assert.True(s.CanSignIn);
    }

    [Fact]
    public void Missing_permissions_are_named_and_the_grant_button_is_offered()
    {
        var s = SetupSummary.Describe("2.45.0", "2.48.1", Account("'repo'"));

        Assert.Equal("missing workflow, gist, read:org, delete_repo, user:follow  - click Grant permissions", s.PermissionsLine);
        Assert.Equal(SetupAction.GrantPermissions, s.Action);
    }

    [Fact]
    public void Missing_team_permission_is_mentioned_but_does_not_change_the_button()
    {
        var s = SetupSummary.Describe("2.45.0", "2.48.1", Account(Everyday));

        Assert.Equal("everything GitDock needs is granted  (team permission for Club setup: not granted)", s.PermissionsLine);
        Assert.Equal(SetupAction.SignInAgain, s.Action);
    }

    [Fact]
    public void Not_signed_in_offers_sign_in_and_shows_a_dash_for_permissions()
    {
        var s = SetupSummary.Describe("2.45.0", "2.48.1", null);

        Assert.Equal("not signed in", s.AccountLine);
        Assert.Equal("-", s.PermissionsLine);
        Assert.Equal(SetupAction.SignIn, s.Action);
    }

    [Fact]
    public void Missing_tools_offer_install_and_block_sign_in()
    {
        var s = SetupSummary.Describe(null, null, null);

        Assert.Equal("✗", s.GitLine);
        Assert.Equal("✗", s.GhLine);
        Assert.True(s.CanInstallTools);
        Assert.False(s.CanSignIn);
    }

    [Fact]
    public void Only_gh_missing_still_offers_install()
    {
        var s = SetupSummary.Describe("2.45.0", null, null);

        Assert.True(s.CanInstallTools);
        Assert.False(s.CanSignIn);
    }

    [Fact]
    public void Tools_line_is_the_short_form_of_the_status_bar()
    {
        Assert.Equal("Git ✓     GitHub CLI ✓     signed in as alice  (some permissions missing - see Accounts)",
            SetupSummary.Describe("2.45.0", "2.48.1", Account("'repo'")).ToolsLine);
        Assert.Equal("Git ✗     GitHub CLI ✗     not signed in", SetupSummary.Describe(null, null, null).ToolsLine);
    }

    [Fact]
    public void RefreshArguments_default_to_the_everyday_permissions()
    {
        Assert.Equal(
            new[] { "auth", "refresh", "--hostname", "github.com", "--scopes", "repo,workflow,gist,read:org,delete_repo,user:follow" },
            GhClient.RefreshArguments());
    }

    [Fact]
    public void RefreshArguments_can_ask_for_one_extra_permission_only()
    {
        Assert.Equal(
            new[] { "auth", "refresh", "--hostname", "github.com", "--scopes", "admin:org" },
            GhClient.RefreshArguments("admin:org"));
    }
}
