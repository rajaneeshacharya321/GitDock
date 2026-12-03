using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ClubRulesTests
{
    // ---- Teams ----

    [Fact]
    public void Teams_are_interns_developers_and_leads_with_the_right_permissions()
    {
        Assert.Equal(
            new[] { ("club-interns", "push"), ("club-developers", "push"), ("club-leads", "maintain") },
            ClubRules.Teams.Select(t => (t.Slug, t.Permission)));
        Assert.Equal(new[] { ClubRole.Intern, ClubRole.Developer, ClubRole.Lead }, ClubRules.Teams.Select(t => t.Role));
    }

    [Fact]
    public void Team_names_match_the_role_policy()
        => Assert.All(ClubRules.Teams, t => Assert.Equal(t.Slug, RolePolicy.TeamFor(t.Role)));

    // ---- CodeOwners ----

    [Fact]
    public void CodeOwners_lets_only_developers_and_leads_approve()
        => Assert.Equal(
            "# Written by GitDock. Only these teams can approve changes.\n* @club-x/club-developers @club-x/club-leads\n",
            ClubRules.CodeOwners("club-x"));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void CodeOwners_needs_an_organization(string org)
        => Assert.ThrowsAny<ArgumentException>(() => ClubRules.CodeOwners(org));

    // ---- ShouldProtect ----

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void A_branch_is_left_alone_only_when_no_rule_is_chosen(bool review, bool force, bool expected)
        => Assert.Equal(expected, ClubRules.ShouldProtect(new ProtectionChoice(review, force, false, false)));

    // ---- ProtectionBody ----

    private static JsonElement Body(ProtectionChoice choice)
        => JsonDocument.Parse(ClubRules.ProtectionBody(choice)).RootElement;

    [Fact]
    public void ProtectionBody_with_everything_on()
    {
        var b = Body(new ProtectionChoice(true, true, true, true));

        Assert.Equal(JsonValueKind.Null, b.GetProperty("required_status_checks").ValueKind);
        Assert.Equal(JsonValueKind.Null, b.GetProperty("restrictions").ValueKind);
        Assert.True(b.GetProperty("enforce_admins").GetBoolean());
        Assert.False(b.GetProperty("allow_force_pushes").GetBoolean());
        Assert.False(b.GetProperty("allow_deletions").GetBoolean());
        Assert.True(b.GetProperty("required_conversation_resolution").GetBoolean());

        var rv = b.GetProperty("required_pull_request_reviews");
        Assert.Equal(1, rv.GetProperty("required_approving_review_count").GetInt32());
        Assert.True(rv.GetProperty("dismiss_stale_reviews").GetBoolean());
        Assert.True(rv.GetProperty("require_code_owner_reviews").GetBoolean());
    }

    [Fact]
    public void ProtectionBody_without_reviews_has_no_review_rule_and_no_conversation_rule()
    {
        var b = Body(new ProtectionChoice(false, true, false, true));

        Assert.Equal(JsonValueKind.Null, b.GetProperty("required_pull_request_reviews").ValueKind);
        Assert.False(b.GetProperty("required_conversation_resolution").GetBoolean());
        Assert.False(b.GetProperty("enforce_admins").GetBoolean());
        Assert.False(b.GetProperty("allow_force_pushes").GetBoolean());
    }

    [Fact]
    public void ProtectionBody_without_blocking_allows_force_push_and_deletion()
    {
        var b = Body(new ProtectionChoice(true, false, false, false));

        Assert.True(b.GetProperty("allow_force_pushes").GetBoolean());
        Assert.True(b.GetProperty("allow_deletions").GetBoolean());
        Assert.False(b.GetProperty("required_pull_request_reviews").GetProperty("require_code_owner_reviews").GetBoolean());
    }

    // ---- Explain ----

    [Theory]
    [InlineData("Upgrade to GitHub Pro or make this repository public to enable this feature.")]
    [InlineData("please upgrade your plan")]
    [InlineData("You can make this repository public")]
    public void Explain_names_the_paid_plan_limit(string github)
    {
        var text = ClubRules.Explain(github);

        Assert.StartsWith("GitHub only allows protection rules on PRIVATE projects", text);
        Assert.EndsWith("Details: " + github, text);
    }

    [Theory]
    [InlineData("HTTP 403: Resource not accessible by integration")]
    [InlineData("Must have admin rights to Repository.")]
    [InlineData("needs the admin:org scope")]
    public void Explain_names_the_missing_ownership_or_permission(string github)
    {
        var text = ClubRules.Explain(github);

        Assert.StartsWith("GitHub said no. You must be an OWNER", text);
        Assert.EndsWith("Details: " + github, text);
    }

    [Fact]
    public void Explain_puts_the_plan_limit_before_the_403()
        => Assert.StartsWith("GitHub only allows", ClubRules.Explain("HTTP 403: Upgrade to GitHub Pro"));

    [Fact]
    public void Explain_leaves_other_messages_and_null_alone()
    {
        Assert.Equal("Not Found", ClubRules.Explain("Not Found"));
        Assert.Equal("", ClubRules.Explain(null));
    }

    // ---- ParseProtection ----

    private const string Full = @"{
      ""required_pull_request_reviews"": { ""required_approving_review_count"": 2, ""require_code_owner_reviews"": true, ""dismiss_stale_reviews"": true },
      ""enforce_admins"": { ""url"": ""x"", ""enabled"": true },
      ""allow_force_pushes"": { ""enabled"": false },
      ""allow_deletions"": { ""enabled"": false }
    }";

    [Fact]
    public void ParseProtection_reads_every_rule()
    {
        var p = ClubRules.ParseProtection(Full);

        Assert.Equal(new BranchProtection(true, 2, true, false, false, true), p);
    }

    [Fact]
    public void ParseProtection_without_review_rule_and_with_open_doors()
    {
        var p = ClubRules.ParseProtection(@"{ ""allow_force_pushes"": { ""enabled"": true }, ""allow_deletions"": { ""enabled"": true } }");

        Assert.Equal(new BranchProtection(false, 0, false, true, true, false), p);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("[]")]
    public void ParseProtection_gives_null_when_there_is_nothing_to_read(string? json)
        => Assert.Null(ClubRules.ParseProtection(json));

    // ---- Describe ----

    [Fact]
    public void Describe_not_protected()
    {
        var line = Assert.Single(ClubRules.Describe("main", null));

        Assert.Equal(RuleKind.Fail, line.Kind);
        Assert.StartsWith("main: NOT protected", line.Text);
    }

    [Fact]
    public void Describe_a_fully_protected_branch_is_all_ok()
    {
        var lines = ClubRules.Describe("staging", new BranchProtection(true, 1, true, false, false, true));

        Assert.Equal(5, lines.Count);
        Assert.All(lines, l => Assert.Equal(RuleKind.Ok, l.Kind));
        Assert.Equal("staging: needs 1 approval(s) before a change goes in", lines[0].Text);
        Assert.Equal("staging: approvals must come from the code owners (Developers / Leads)", lines[1].Text);
        Assert.Equal("staging: force-push is blocked", lines[2].Text);
        Assert.Equal("staging: the branch cannot be deleted", lines[3].Text);
        Assert.Equal("staging: rules apply to admins too", lines[4].Text);
    }

    [Fact]
    public void Describe_an_open_branch_lists_every_weakness()
    {
        var lines = ClubRules.Describe("main", new BranchProtection(false, 0, false, true, true, false));

        Assert.Equal(
            new[]
            {
                new RuleLine(RuleKind.Fail, "main: changes can go in without an approval"),
                new RuleLine(RuleKind.Fail, "main: force-push is ALLOWED"),
                new RuleLine(RuleKind.Fail, "main: the branch can be deleted"),
                new RuleLine(RuleKind.Skip, "main: admins can override the rules"),
            },
            lines);
    }

    [Fact]
    public void Describe_reviews_without_code_owners_warns_that_anyone_can_approve()
    {
        var lines = ClubRules.Describe("main", new BranchProtection(true, 1, false, false, false, false));

        Assert.Equal(new RuleLine(RuleKind.Fail, "main: anyone with write access can approve"), lines[1]);
    }

    [Fact]
    public void Describe_team_access_and_code_owners()
    {
        Assert.Equal(new RuleLine(RuleKind.Ok, "Team club-leads has access (maintain)"), ClubRules.DescribeTeamAccess("club-leads", "maintain"));
        Assert.Equal(new RuleLine(RuleKind.Fail, "Team club-leads has no access to this project yet"), ClubRules.DescribeTeamAccess("club-leads", null));
        Assert.Equal(new RuleLine(RuleKind.Ok, "CODEOWNERS file exists on main"), ClubRules.DescribeCodeOwners(true, "main"));
        Assert.Equal(new RuleLine(RuleKind.Fail, "No CODEOWNERS file on main (Interns could approve changes)"), ClubRules.DescribeCodeOwners(false, "main"));
    }
}
