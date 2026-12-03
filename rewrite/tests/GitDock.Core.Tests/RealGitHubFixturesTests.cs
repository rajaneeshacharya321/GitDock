using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>
/// Answers copied from a real GitHub run on 2026-12-04 (throwaway organization GitDock-Team-Manager, free
/// plan, owner account). They check that what the fakes assume is what GitHub really says.
/// </summary>
public class RealGitHubFixturesTests
{
    // Answer to "update branch protection" on a PUBLIC project, after sending ClubRules.ProtectionBody(...).
    private const string ProtectionAnswer = """
        {"url":"https://api.github.com/repos/GitDock-Team-Manager/club-demo-public/branches/main/protection","required_pull_request_reviews":{"url":"https://api.github.com/repos/GitDock-Team-Manager/club-demo-public/branches/main/protection/required_pull_request_reviews","dismiss_stale_reviews":true,"require_code_owner_reviews":true,"require_last_push_approval":false,"required_approving_review_count":1},"required_signatures":{"url":"https://api.github.com/repos/GitDock-Team-Manager/club-demo-public/branches/main/protection/required_signatures","enabled":false},"enforce_admins":{"url":"https://api.github.com/repos/GitDock-Team-Manager/club-demo-public/branches/main/protection/enforce_admins","enabled":true},"required_linear_history":{"enabled":false},"allow_force_pushes":{"enabled":false},"allow_deletions":{"enabled":false},"block_creations":{"enabled":false},"required_conversation_resolution":{"enabled":true},"lock_branch":{"enabled":false},"allow_fork_syncing":{"enabled":false}}
        """;

    // The body that GitHub accepted for that call.
    private const string AcceptedBody =
        """{"required_status_checks":null,"enforce_admins":true,"required_pull_request_reviews":{"required_approving_review_count":1,"dismiss_stale_reviews":true,"require_code_owner_reviews":true},"restrictions":null,"allow_force_pushes":false,"allow_deletions":false,"required_conversation_resolution":true}""";

    // What GitHub said to the same call on a PRIVATE project of a free organization (HTTP 403).
    private const string PrivateRepoRefusal =
        "gh: Upgrade to GitHub Pro or make this repository public to enable this feature. (HTTP 403)";

    [Fact]
    public void Our_protection_body_is_exactly_what_GitHub_accepted()
    {
        var body = ClubRules.ProtectionBody(new ProtectionChoice(
            RequireReview: true, BlockForcePushAndDelete: true, EnforceAdmins: true, RequireCodeOwners: true));

        Assert.Equal(AcceptedBody, body);
    }

    [Fact]
    public void The_real_protection_answer_is_read_correctly()
    {
        var protection = ClubRules.ParseProtection(ProtectionAnswer);

        Assert.NotNull(protection);
        Assert.True(protection!.RequiresReview);
        Assert.Equal(1, protection.ApprovalCount);
        Assert.True(protection.RequiresCodeOwners);
        Assert.False(protection.ForcePushAllowed);
        Assert.False(protection.DeletionAllowed);
        Assert.True(protection.EnforceAdmins);
    }

    [Fact]
    public void The_real_protection_answer_gives_a_report_without_a_single_failure()
    {
        var lines = ClubRules.Describe("main", ClubRules.ParseProtection(ProtectionAnswer));

        Assert.DoesNotContain(lines, l => l.Kind == RuleKind.Fail);
        Assert.Contains(lines, l => l.Text.Contains("needs 1 approval"));
    }

    [Fact]
    public void The_real_refusal_for_a_private_project_is_explained_as_a_plan_limit()
    {
        var text = ClubRules.Explain(PrivateRepoRefusal);

        Assert.Contains("PRIVATE projects with a paid plan", text);
        Assert.Contains("Make the project public", text);
    }
}
