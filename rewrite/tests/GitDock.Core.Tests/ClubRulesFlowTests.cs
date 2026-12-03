using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ClubRulesFlowTests
{
    private static ClubClient Client(GitHubScript script) => new(new GhClient(script.Runner));

    private static readonly ApplyOptions Everything = new(true, true, true, true, true);

    /// <summary>A project with one commit, all teams existing, and room for every write of a full apply.</summary>
    private static GitHubScript ReadyProject()
    {
        var script = new GitHubScript().AllTeamsExist("club");
        script.Answer("GET repos/club/app", "{\"default_branch\":\"main\"}");
        script.Answer("GET repos/club/app/git/ref/heads/main", "{\"object\":{\"sha\":\"abc\"}}");
        script.Answer("POST repos/club/app/git/refs", "{}");
        script.Answer("PUT orgs/club/teams/club-leads/memberships/boss", "{}");
        foreach (var team in ClubRules.Teams) script.Answer($"PUT orgs/club/teams/{team.Slug}/repos/club/app", "");
        script.Answer("PUT repos/club/app/contents/.github/CODEOWNERS", "{}");
        script.Answer("PUT repos/club/app/branches/main/protection", "{}");
        script.Answer("PUT repos/club/app/branches/staging/protection", "{}");
        return script;
    }

    // ---- ApplyRules ----

    [Fact]
    public void ApplyRules_does_everything_and_reports_each_step()
    {
        var script = ReadyProject();

        var report = Client(script).ApplyRules("club", "app", Everything, "boss");

        Assert.All(report, l => Assert.Equal(RuleKind.Ok, l.Kind));
        Assert.StartsWith("Roles ready.", report[0].Text);
        Assert.Equal("CODEOWNERS written on main.", report[1].Text);
        Assert.Equal("Created the staging branch from main.", report[2].Text);
        Assert.Equal("main is protected: needs 1 approval, no force-push, no delete, applies to admins.", report[3].Text);
        Assert.Equal("staging is protected: needs 1 approval, no force-push, no delete, applies to admins.", report[4].Text);
        Assert.Equal(5, report.Count);

        var main = script.BodyOf("PUT repos/club/app/branches/main/protection");
        Assert.True(main.GetProperty("required_pull_request_reviews").GetProperty("require_code_owner_reviews").GetBoolean());
        Assert.True(main.GetProperty("enforce_admins").GetBoolean());
        Assert.Contains("PUT orgs/club/teams/club-leads/memberships/boss", script.Keys);
    }

    [Fact]
    public void ApplyRules_stops_before_changing_anything_when_the_project_has_no_commit()
    {
        var script = new GitHubScript().Answer("GET repos/club/app", "{\"default_branch\":\"main\"}");

        var ex = Assert.Throws<InvalidOperationException>(() => Client(script).ApplyRules("club", "app", Everything, "boss"));

        Assert.Contains("no commits yet", ex.Message);
        Assert.Equal(new[] { "GET repos/club/app", "GET repos/club/app/git/ref/heads/main" }, script.Keys);
    }

    [Fact]
    public void ApplyRules_with_nothing_ticked_leaves_both_branches_alone()
    {
        var script = ReadyProject();

        var report = Client(script).ApplyRules("club", "app", new ApplyOptions(false, false, false, false, false), "boss");

        Assert.Contains(report, l => l == new RuleLine(RuleKind.Skip, "main: no rule selected, left as it is."));
        Assert.Contains(report, l => l == new RuleLine(RuleKind.Skip, "staging: no rule selected, left as it is."));
        Assert.DoesNotContain(script.Keys, k => k.Contains("/protection"));
        Assert.DoesNotContain(script.Keys, k => k.Contains("CODEOWNERS"));
    }

    [Fact]
    public void ApplyRules_blocking_alone_protects_a_branch_without_a_review_rule()
    {
        var script = ReadyProject();

        var report = Client(script).ApplyRules("club", "app", new ApplyOptions(false, false, true, false, false), "boss");

        Assert.Contains(report, l => l.Text == "main is protected: no force-push, no delete.");
        var body = script.BodyOf("PUT repos/club/app/branches/main/protection");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, body.GetProperty("required_pull_request_reviews").ValueKind);
    }

    [Fact]
    public void ApplyRules_explains_a_paid_plan_refusal_and_still_tries_the_next_branch()
    {
        var script = ReadyProject();
        script.Routes["PUT repos/club/app/branches/main/protection"] = FakeToolRunner.Fail("Upgrade to GitHub Pro or make this repository public");

        var report = Client(script).ApplyRules("club", "app", Everything, "boss");

        var failure = Assert.Single(report, l => l.Kind == RuleKind.Fail);
        Assert.StartsWith("main: GitHub only allows protection rules on PRIVATE projects", failure.Text);
        Assert.Contains(report, l => l.Text.StartsWith("staging is protected"));
    }

    [Fact]
    public void ApplyRules_reports_a_failed_codeowners_write_and_carries_on()
    {
        var script = ReadyProject();
        script.Routes["PUT repos/club/app/contents/.github/CODEOWNERS"] = FakeToolRunner.Fail("HTTP 403: Resource not accessible");

        var report = Client(script).ApplyRules("club", "app", Everything, "boss");

        var failure = Assert.Single(report, l => l.Kind == RuleKind.Fail && l.Text.StartsWith("Could not write CODEOWNERS on main"));
        Assert.Contains("You must be an OWNER", failure.Text);
        Assert.Contains(report, l => l.Text.StartsWith("main is protected"));
    }

    [Fact]
    public void ApplyRules_updates_codeowners_on_an_existing_staging_branch()
    {
        var script = ReadyProject();
        script.Answer("GET repos/club/app/git/ref/heads/staging", "{\"ref\":\"refs/heads/staging\"}");
        script.Answer("PUT repos/club/app/contents/.github/CODEOWNERS", "{}");

        var report = Client(script).ApplyRules("club", "app", Everything, "boss");

        Assert.Contains(report, l => l.Text == "The staging branch already exists.");
        Assert.Equal(2, script.Calls.Count(c => c.Call == "PUT repos/club/app/contents/.github/CODEOWNERS"));
        Assert.DoesNotContain(script.Keys, k => k == "POST repos/club/app/git/refs");
    }

    // ---- CheckRules ----

    [Fact]
    public void CheckRules_reports_a_fully_set_up_project_as_all_good()
    {
        var script = new GitHubScript();
        script.Answer("GET repos/club/app", "{\"default_branch\":\"main\"}");
        script.Answer("GET orgs/club/teams/club-interns/repos/club/app", "{\"role_name\":\"write\"}");
        script.Answer("GET orgs/club/teams/club-developers/repos/club/app", "{\"role_name\":\"write\"}");
        script.Answer("GET orgs/club/teams/club-leads/repos/club/app", "{\"role_name\":\"maintain\"}");
        script.Answer("GET repos/club/app/contents/.github/CODEOWNERS?ref=main", "{\"sha\":\"s\"}");
        const string protection = "{\"required_pull_request_reviews\":{\"required_approving_review_count\":1,\"require_code_owner_reviews\":true},"
                                  + "\"enforce_admins\":{\"enabled\":true},\"allow_force_pushes\":{\"enabled\":false},\"allow_deletions\":{\"enabled\":false}}";
        script.Answer("GET repos/club/app/branches/main/protection", protection);
        script.Answer("GET repos/club/app/branches/staging/protection", protection);

        var report = Client(script).CheckRules("club", "app");

        Assert.All(report, l => Assert.Equal(RuleKind.Ok, l.Kind));
        Assert.Equal("Team club-leads has access (maintain)", report[2].Text);
        Assert.Equal("CODEOWNERS file exists on main", report[3].Text);
        Assert.Equal(3 + 1 + 5 + 5, report.Count);
    }

    [Fact]
    public void CheckRules_reports_a_bare_project_with_every_gap()
    {
        var script = new GitHubScript().Answer("GET repos/club/app", "{\"default_branch\":\"main\"}");

        var report = Client(script).CheckRules("club", "app");

        Assert.Equal(3, report.Count(l => l.Text.EndsWith("has no access to this project yet")));
        Assert.Contains(report, l => l.Text == "No CODEOWNERS file on main (Interns could approve changes)");
        Assert.Equal(2, report.Count(l => l.Text.Contains("NOT protected")));
        Assert.All(report, l => Assert.Equal(RuleKind.Fail, l.Kind));
    }
}
