using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>A pretend GitHub: answers "METHOD address" from a table (404 otherwise) and records every call with its body.</summary>
internal sealed class GitHubScript
{
    public Dictionary<string, GitResult> Routes { get; } = new();

    public List<(string Call, string? Body)> Calls { get; } = new();

    public FakeToolRunner Runner => new(args =>
    {
        var list = args.ToList();
        var key = list[2] + " " + list[3];
        string? body = null;
        var input = list.IndexOf("--input");
        if (input >= 0) body = File.ReadAllText(list[input + 1]);
        Calls.Add((key, body));
        return Routes.TryGetValue(key, out var answer) ? answer : FakeToolRunner.Fail("HTTP 404: Not Found");
    });

    public GitHubScript Answer(string key, string json)
    {
        Routes[key] = FakeToolRunner.Ok(json);
        return this;
    }

    public GitHubScript AllTeamsExist(string org)
    {
        var id = 1;
        foreach (var team in ClubRules.Teams) Answer($"GET orgs/{org}/teams/{team.Slug}", "{\"id\":" + id++ + "}");
        return this;
    }

    public IEnumerable<string> Keys => Calls.Select(c => c.Call);

    public JsonElement BodyOf(string key) => JsonDocument.Parse(Calls.Single(c => c.Call == key).Body!).RootElement;
}

public class ClubClientTests
{
    private static ClubClient Client(GitHubScript script, List<string>? log = null)
        => new(new GhClient(script.Runner), log is null ? null : new Action<string>(log.Add));

    // ---- EnsureTeams ----

    [Fact]
    public void EnsureTeams_creates_nothing_when_all_teams_exist_and_returns_their_ids()
    {
        var script = new GitHubScript().AllTeamsExist("club");

        var ids = Client(script).EnsureTeams("club");

        Assert.Equal(new Dictionary<string, long> { ["club-interns"] = 1, ["club-developers"] = 2, ["club-leads"] = 3 }, ids);
        Assert.DoesNotContain(script.Keys, k => k.StartsWith("POST"));
    }

    [Fact]
    public void EnsureTeams_creates_a_missing_team_as_a_closed_team_and_says_so()
    {
        var script = new GitHubScript()
            .Answer("GET orgs/club/teams/club-interns", "{\"id\":1}")
            .Answer("GET orgs/club/teams/club-leads", "{\"id\":3}")
            .Answer("POST orgs/club/teams", "{\"id\":22}");
        var log = new List<string>();

        var ids = Client(script, log).EnsureTeams("club");

        Assert.Equal(22, ids["club-developers"]);
        Assert.Equal(new[] { "Creating the team \"club-developers\"..." }, log);

        var body = script.BodyOf("POST orgs/club/teams");
        Assert.Equal("club-developers", body.GetProperty("name").GetString());
        Assert.Equal("GitDock club role: Developer", body.GetProperty("description").GetString());
        Assert.Equal("closed", body.GetProperty("privacy").GetString());
    }

    [Fact]
    public void EnsureTeams_throws_when_a_team_cannot_be_created()
    {
        var script = new GitHubScript();
        script.Routes["POST orgs/club/teams"] = FakeToolRunner.Fail("HTTP 403: Must have admin rights");

        Assert.Throws<GitException>(() => Client(script).EnsureTeams("club"));
    }

    // ---- GrantTeams ----

    [Fact]
    public void GrantTeams_gives_each_team_its_permission()
    {
        var script = new GitHubScript();
        foreach (var team in ClubRules.Teams) script.Answer($"PUT orgs/club/teams/{team.Slug}/repos/club/app", "");

        Client(script).GrantTeams("club", "app");

        Assert.Equal("push", script.BodyOf("PUT orgs/club/teams/club-interns/repos/club/app").GetProperty("permission").GetString());
        Assert.Equal("push", script.BodyOf("PUT orgs/club/teams/club-developers/repos/club/app").GetProperty("permission").GetString());
        Assert.Equal("maintain", script.BodyOf("PUT orgs/club/teams/club-leads/repos/club/app").GetProperty("permission").GetString());
    }

    // ---- EnsureStagingBranch ----

    [Fact]
    public void EnsureStagingBranch_does_nothing_when_it_exists()
    {
        var script = new GitHubScript().Answer("GET repos/club/app/git/ref/heads/staging", "{\"ref\":\"refs/heads/staging\"}");

        Assert.False(Client(script).EnsureStagingBranch("club", "app", "main"));
        Assert.Equal(new[] { "GET repos/club/app/git/ref/heads/staging" }, script.Keys);
    }

    [Fact]
    public void EnsureStagingBranch_creates_it_from_the_default_branch()
    {
        var script = new GitHubScript()
            .Answer("GET repos/club/app/git/ref/heads/main", "{\"object\":{\"sha\":\"abc123\"}}")
            .Answer("POST repos/club/app/git/refs", "{}");

        Assert.True(Client(script).EnsureStagingBranch("club", "app", "main"));

        var body = script.BodyOf("POST repos/club/app/git/refs");
        Assert.Equal("refs/heads/staging", body.GetProperty("ref").GetString());
        Assert.Equal("abc123", body.GetProperty("sha").GetString());
    }

    [Fact]
    public void EnsureStagingBranch_fails_clearly_when_the_default_branch_has_no_commit()
    {
        var script = new GitHubScript().Answer("GET repos/club/app/git/ref/heads/main", "{}");

        Assert.Throws<InvalidOperationException>(() => Client(script).EnsureStagingBranch("club", "app", "main"));
    }

    // ---- SetFile ----

    private static string B64(string text) => Convert.ToBase64String(new System.Text.UTF8Encoding(false).GetBytes(text));

    [Fact]
    public void SetFile_creates_a_new_file_without_a_sha()
    {
        var script = new GitHubScript().Answer("PUT repos/club/app/contents/.github/CODEOWNERS", "{}");

        var changed = Client(script).SetFile("club", "app", "main", ".github/CODEOWNERS", "* @club/a\n", "GitDock: owners");

        Assert.True(changed);
        var body = script.BodyOf("PUT repos/club/app/contents/.github/CODEOWNERS");
        Assert.Equal(B64("* @club/a\n"), body.GetProperty("content").GetString());
        Assert.Equal("main", body.GetProperty("branch").GetString());
        Assert.Equal("GitDock: owners", body.GetProperty("message").GetString());
        Assert.False(body.TryGetProperty("sha", out _));
    }

    [Fact]
    public void SetFile_leaves_a_file_alone_that_already_has_this_text_even_with_wrapped_lines()
    {
        var b64 = B64("* @club/a\n");
        var wrapped = b64.Insert(4, "\\n");
        var script = new GitHubScript().Answer(
            "GET repos/club/app/contents/.github/CODEOWNERS?ref=main",
            "{\"sha\":\"s1\",\"content\":\"" + wrapped + "\\n\"}");

        var changed = Client(script).SetFile("club", "app", "main", ".github/CODEOWNERS", "* @club/a\n", "m");

        Assert.False(changed);
        Assert.DoesNotContain(script.Keys, k => k.StartsWith("PUT"));
    }

    [Fact]
    public void SetFile_replaces_a_file_with_other_text_and_passes_its_sha()
    {
        var script = new GitHubScript()
            .Answer("GET repos/club/app/contents/.github/CODEOWNERS?ref=main", "{\"sha\":\"s1\",\"content\":\"" + B64("old\n") + "\"}")
            .Answer("PUT repos/club/app/contents/.github/CODEOWNERS", "{}");

        var changed = Client(script).SetFile("club", "app", "main", ".github/CODEOWNERS", "new\n", "m");

        Assert.True(changed);
        var body = script.BodyOf("PUT repos/club/app/contents/.github/CODEOWNERS");
        Assert.Equal("s1", body.GetProperty("sha").GetString());
        Assert.Equal(B64("new\n"), body.GetProperty("content").GetString());
    }

    // ---- SetRole ----

    private static GitHubScript RoleScript(string login)
    {
        var script = new GitHubScript().AllTeamsExist("club");
        script.Answer($"PUT orgs/club/memberships/{login}", "{}");
        foreach (var team in ClubRules.Teams)
        {
            script.Answer($"PUT orgs/club/teams/{team.Slug}/memberships/{login}", "{}");
            script.Answer($"DELETE orgs/club/teams/{team.Slug}/memberships/{login}", "");
        }
        return script;
    }

    [Fact]
    public void SetRole_developer_joins_the_developers_team_and_leaves_the_others()
    {
        var script = RoleScript("sam");

        Client(script).SetRole("club", "sam", ClubRole.Developer);

        Assert.Equal("member", script.BodyOf("PUT orgs/club/memberships/sam").GetProperty("role").GetString());
        Assert.Equal("member", script.BodyOf("PUT orgs/club/teams/club-developers/memberships/sam").GetProperty("role").GetString());
        Assert.Contains("DELETE orgs/club/teams/club-interns/memberships/sam", script.Keys);
        Assert.Contains("DELETE orgs/club/teams/club-leads/memberships/sam", script.Keys);
        Assert.DoesNotContain("DELETE orgs/club/teams/club-developers/memberships/sam", script.Keys);
        Assert.DoesNotContain(script.Keys, k => k.Contains("/repos/"));
    }

    [Fact]
    public void SetRole_admin_becomes_owner_and_is_placed_in_the_leads_team()
    {
        var script = RoleScript("kim");

        Client(script).SetRole("club", "kim", ClubRole.Admin);

        Assert.Equal("admin", script.BodyOf("PUT orgs/club/memberships/kim").GetProperty("role").GetString());
        Assert.Contains("PUT orgs/club/teams/club-leads/memberships/kim", script.Keys);
        Assert.Contains("DELETE orgs/club/teams/club-interns/memberships/kim", script.Keys);
        Assert.Contains("DELETE orgs/club/teams/club-developers/memberships/kim", script.Keys);
        Assert.DoesNotContain("DELETE orgs/club/teams/club-leads/memberships/kim", script.Keys);
    }

    [Fact]
    public void SetRole_with_a_project_also_grants_the_teams_access()
    {
        var script = RoleScript("sam");
        foreach (var team in ClubRules.Teams) script.Answer($"PUT orgs/club/teams/{team.Slug}/repos/club/app", "");

        Client(script).SetRole("club", "sam", ClubRole.Intern, "app");

        Assert.Equal(3, script.Keys.Count(k => k.StartsWith("PUT orgs/club/teams/") && k.Contains("/repos/club/app")));
    }

    [Fact]
    public void SetRole_ignores_a_failed_removal_from_a_team_the_person_was_never_in()
    {
        var script = RoleScript("sam");
        script.Routes["DELETE orgs/club/teams/club-interns/memberships/sam"] = FakeToolRunner.Fail("HTTP 404");

        Client(script).SetRole("club", "sam", ClubRole.Lead);

        Assert.Contains("PUT orgs/club/teams/club-leads/memberships/sam", script.Keys);
    }

    [Fact]
    public void SetRole_stops_when_the_membership_is_refused()
    {
        var script = RoleScript("sam");
        script.Routes["PUT orgs/club/memberships/sam"] = FakeToolRunner.Fail("HTTP 403: Must have admin rights");

        Assert.Throws<GitException>(() => Client(script).SetRole("club", "sam", ClubRole.Developer));
        Assert.DoesNotContain(script.Keys, k => k.StartsWith("PUT orgs/club/teams/"));
    }
}
