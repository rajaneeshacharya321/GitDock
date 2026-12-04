using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>A pretend GitHub for the pipeline: "GET address" for gh api, "LIST address" for paged lists, "pr list" / "pr create".</summary>
internal sealed class PipelineScript
{
    public Dictionary<string, string> Api { get; } = new();
    public string? PrList { get; set; } = "[]";
    public string? ReleaseList { get; set; } = "[]";
    public List<IReadOnlyList<string>> Calls { get; } = new();
    public List<string> Bodies { get; } = new();

    public FakeToolRunner Runner => new(args =>
    {
        Calls.Add(args);
        if (args[0] == "api")
        {
            var input = args.ToList().IndexOf("--input");
            if (input >= 0) Bodies.Add(File.ReadAllText(args[input + 1]));
            var paged = args.Contains("--paginate");
            var endpoint = paged ? args[args.ToList().IndexOf("--slurp") + 1] : args[3];
            var key = (paged ? "LIST " : args[2] + " ") + endpoint;
            return Api.TryGetValue(key, out var json) ? FakeToolRunner.Ok(json) : FakeToolRunner.Fail("HTTP 404: Not Found");
        }
        if (args[0] == "pr" && args[1] == "list")
        {
            var list = args.Contains("--head") ? ReleaseList : PrList;
            return list is null ? FakeToolRunner.Fail("HTTP 502") : FakeToolRunner.Ok(list);
        }
        if (args[0] == "pr" && args[1] == "create") return FakeToolRunner.Ok("https://github.com/club/app/pull/30\n");
        return FakeToolRunner.Fail("unexpected: " + string.Join(' ', args));
    });

    public bool Created => Calls.Any(c => c[0] == "pr" && c[1] == "create");
    public IReadOnlyList<string> CreateArgs => Calls.Single(c => c[0] == "pr" && c[1] == "create");
}

public class PipelineTests
{
    private const string Repo = "club/app";

    private static PipelineScript FullProject()
    {
        var s = new PipelineScript();
        s.Api["GET repos/club/app"] = "{\"default_branch\":\"main\",\"owner\":{\"type\":\"Organization\"}}";
        s.Api["GET repos/club/app/git/ref/heads/staging"] = "{\"ref\":\"refs/heads/staging\"}";
        s.Api["LIST repos/club/app/branches?per_page=100"] =
            "[[{\"name\":\"main\"},{\"name\":\"staging\"},{\"name\":\"task/a\"},{\"name\":\"task/b\"},{\"name\":\"Task/C\"},{\"name\":\"task/in-review\"}]]";
        s.PrList = "[{\"number\":1,\"headRefName\":\"task/in-review\",\"isDraft\":false},"
                 + "{\"number\":2,\"headRefName\":\"task/draft\",\"isDraft\":true},"
                 + "{\"number\":3,\"headRefName\":\"task/other\",\"isDraft\":false}]";
        s.Api["GET repos/club/app/compare/main...staging"] = "{\"ahead_by\":4}";
        s.Api["GET repos/club/app/actions/runs?branch=staging&per_page=1"] =
            "{\"workflow_runs\":[{\"name\":\"Build\",\"status\":\"completed\",\"conclusion\":\"success\",\"created_at\":\"2026-12-03T10:20:00Z\"}]}";
        s.Api["GET repos/club/app/releases/latest"] = "{\"tag_name\":\"v1.2\",\"published_at\":\"2026-12-01T08:00:00Z\"}";
        s.Api["GET repos/club/app/commits/main"] = "{\"sha\":\"abcdef1234567\",\"commit\":{\"message\":\"Fix login\\r\\n\\nmore text\"}}";
        return s;
    }

    private static Pipeline Make(PipelineScript s) => new(new GhClient(s.Runner), TimeZoneInfo.Utc);

    private static PipelineStage Stage(PipelineBoard b, string name) => b.Stages.Single(x => x.Name == name);

    // ---- Read ----

    [Fact]
    public void Read_fills_all_five_stages_in_order()
    {
        var board = Make(FullProject()).Read(Repo);

        Assert.Equal(new[] { "Working", "In review", "Staging", "Testing", "Production" }, board.Stages.Select(x => x.Name));
        Assert.Equal("main", board.DefaultBranch);
        Assert.True(board.HasStaging);
        Assert.Empty(board.Notes);

        // task/a, task/b, Task/C (case ignored) have no request; task/in-review has one; plus one draft.
        Assert.Equal(new PipelineStage("Working", "4", "task(s) started, not sent for review yet"), Stage(board, "Working"));
        Assert.Equal(new PipelineStage("In review", "2", "request(s) waiting for approval"), Stage(board, "In review"));
        Assert.Equal(new PipelineStage("Staging", "4", "approved change(s) on staging, not in main yet"), Stage(board, "Staging"));
        Assert.Equal(new PipelineStage("Testing", "Passing", "Build on staging, 2026-12-03 10:20", StageTone.Good), Stage(board, "Testing"));
        Assert.Equal(new PipelineStage("Production", "v1.2", "latest release, 2026-12-01 08:00. On main: Fix login"), Stage(board, "Production"));
    }

    [Fact]
    public void Read_shows_dates_in_the_chosen_time_zone()
    {
        var nepal = TimeZoneInfo.CreateCustomTimeZone("NPT", TimeSpan.FromMinutes(345), "NPT", "NPT");

        var board = new Pipeline(new GhClient(FullProject().Runner), nepal).Read(Repo);

        Assert.EndsWith("2026-12-03 16:05", Stage(board, "Testing").Sub);
    }

    [Fact]
    public void Read_without_staging_tests_the_default_branch()
    {
        var s = FullProject();
        s.Api.Remove("GET repos/club/app/git/ref/heads/staging");
        s.Api["GET repos/club/app/actions/runs?branch=main&per_page=1"] =
            "{\"workflow_runs\":[{\"name\":\"CI\",\"status\":\"in_progress\",\"created_at\":\"2026-12-03T10:20:00Z\"}]}";

        var board = Make(s).Read(Repo);

        Assert.False(board.HasStaging);
        Assert.Equal(new PipelineStage("Staging", "-", "No staging branch yet. Create it on the Club setup page."), Stage(board, "Staging"));
        Assert.Equal(new PipelineStage("Testing", "Running", "CI on main, 2026-12-03 10:20", StageTone.Warning), Stage(board, "Testing"));
    }

    [Theory]
    [InlineData("failure", "Failing", StageTone.Bad)]
    [InlineData("cancelled", "cancelled", StageTone.Warning)]
    public void Read_names_a_finished_run_by_its_conclusion(string conclusion, string big, StageTone tone)
    {
        var s = FullProject();
        s.Api["GET repos/club/app/actions/runs?branch=staging&per_page=1"] =
            "{\"workflow_runs\":[{\"name\":\"Build\",\"status\":\"completed\",\"conclusion\":\"" + conclusion + "\",\"created_at\":\"2026-12-03T10:20:00Z\"}]}";

        var testing = Stage(Make(s).Read(Repo), "Testing");

        Assert.Equal(big, testing.Big);
        Assert.Equal(tone, testing.Tone);
    }

    [Fact]
    public void Read_falls_back_to_the_newest_commit_and_says_when_nothing_is_known()
    {
        var s = FullProject();
        s.Api.Remove("GET repos/club/app/releases/latest");
        s.Api.Remove("GET repos/club/app/actions/runs?branch=staging&per_page=1");
        s.Api.Remove("GET repos/club/app/compare/main...staging");

        var board = Make(s).Read(Repo);

        Assert.Equal(new PipelineStage("Production", "abcdef1", "On main: Fix login"), Stage(board, "Production"));
        Assert.Equal(new PipelineStage("Testing", "No tests", "No automatic test run found on staging."), Stage(board, "Testing"));
        Assert.Equal(new PipelineStage("Staging", "-", "Could not compare staging with main."), Stage(board, "Staging"));

        s.Api.Remove("GET repos/club/app/commits/main");
        Assert.Equal(new PipelineStage("Production", "-", "Could not read main."), Stage(Make(s).Read(Repo), "Production"));
    }

    [Fact]
    public void Read_carries_on_when_requests_and_branches_cannot_be_listed()
    {
        var s = FullProject();
        s.PrList = null;
        s.Api.Remove("LIST repos/club/app/branches?per_page=100");

        var board = Make(s).Read(Repo);

        Assert.Equal("0", Stage(board, "Working").Big);
        Assert.Equal("0", Stage(board, "In review").Big);
        Assert.Equal(2, board.Notes.Count);
        Assert.StartsWith("Could not list requests", board.Notes[0]);
        Assert.StartsWith("Could not list branches", board.Notes[1]);
        Assert.Equal("Passing", Stage(board, "Testing").Big);
    }

    [Fact]
    public void Read_explains_a_project_it_cannot_see()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Make(new PipelineScript()).Read(Repo));

        Assert.Equal("Could not read club/app on GitHub. Check that you are signed in and have access.", ex.Message);
    }

    // ---- Promote ----

    private static PipelineScript LeadProject()
    {
        var s = FullProject();
        s.Api["GET orgs/club/teams/club-leads/memberships/boss"] = "{\"state\":\"active\"}";
        return s;
    }

    [Fact]
    public void Promote_asks_then_opens_a_dated_release_request()
    {
        var s = LeadProject();
        string? asked = null;

        var result = Make(s).Promote(Repo, "boss", new DateTime(2026, 12, 4), def => { asked = def; return true; });

        Assert.Equal(new PromoteResult(PromoteOutcome.Opened, "https://github.com/club/app/pull/30"), result);
        Assert.Equal("main", asked);
        var args = s.CreateArgs.ToList();
        Assert.Equal("staging", args[args.IndexOf("--head") + 1]);
        Assert.Equal("main", args[args.IndexOf("--base") + 1]);
        Assert.Equal("Release 2026-12-04", args[args.IndexOf("--title") + 1]);
    }

    [Fact]
    public void Promote_reports_an_open_release_request_instead_of_a_second_one()
    {
        var s = LeadProject();
        s.ReleaseList = "[{\"number\":29,\"url\":\"https://github.com/club/app/pull/29\"}]";

        var result = Make(s).Promote(Repo, "boss", DateTime.Now, _ => throw new Exception("must not ask"));

        Assert.Equal(new PromoteResult(PromoteOutcome.AlreadyOpen, "https://github.com/club/app/pull/29"), result);
        Assert.False(s.Created);
    }

    [Fact]
    public void Promote_does_nothing_when_the_person_says_no()
    {
        var s = LeadProject();

        var result = Make(s).Promote(Repo, "boss", DateTime.Now, _ => false);

        Assert.Equal(PromoteOutcome.Cancelled, result.Outcome);
        Assert.False(s.Created);
    }

    [Fact]
    public void Promote_refuses_a_personal_project()
    {
        var s = LeadProject();
        s.Api["GET repos/club/app"] = "{\"default_branch\":\"main\",\"owner\":{\"type\":\"User\"}}";

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).Promote(Repo, "boss", DateTime.Now, _ => true));

        Assert.StartsWith("Promote works for club projects", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{\"state\":\"pending\"}")]
    public void Promote_refuses_someone_who_is_not_an_active_lead(string? membership)
    {
        var s = FullProject();
        if (membership is not null) s.Api["GET orgs/club/teams/club-leads/memberships/dev"] = membership;

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).Promote(Repo, "dev", DateTime.Now, _ => true));

        Assert.StartsWith("Only Leads can promote", ex.Message);
        Assert.False(s.Created);
    }

    [Fact]
    public void Promote_refuses_without_staging_or_without_new_changes()
    {
        var s = LeadProject();
        s.Api["GET repos/club/app/compare/main...staging"] = "{\"ahead_by\":0}";
        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).Promote(Repo, "boss", DateTime.Now, _ => true));
        Assert.Equal("Nothing to promote: staging has no new changes compared with main.", ex.Message);

        s.Api.Remove("GET repos/club/app/git/ref/heads/staging");
        ex = Assert.Throws<InvalidOperationException>(() => Make(s).Promote(Repo, "boss", DateTime.Now, _ => true));
        Assert.Equal("There is no staging branch yet. Create it on the Club setup page.", ex.Message);
    }

    [Fact]
    public void Promote_goes_ahead_when_github_cannot_compare()
    {
        var s = LeadProject();
        s.Api.Remove("GET repos/club/app/compare/main...staging");

        Assert.Equal(PromoteOutcome.Opened, Make(s).Promote(Repo, "boss", DateTime.Now, _ => true).Outcome);
    }

    // ---- Undo release ----

    private const string RevertAnswer =
        "{\"data\":{\"revertPullRequest\":{\"revertPullRequest\":{\"number\":31,\"url\":\"https://github.com/club/app/pull/31\"}}}}";

    private static PipelineScript MergedReleases()
    {
        var s = LeadProject();
        s.ReleaseList =
            "[{\"number\":20,\"title\":\"Release 2026-11-20\",\"url\":\"u20\",\"id\":\"PR_old\",\"mergedAt\":\"2026-11-20T09:00:00Z\"},"
          + "{\"number\":29,\"title\":\"Release 2026-12-03\",\"url\":\"u29\",\"id\":\"PR_new\",\"mergedAt\":\"2026-12-03T09:00:00Z\"}]";
        s.Api["POST graphql"] = RevertAnswer;
        return s;
    }

    [Fact]
    public void Undo_asks_then_reverts_the_newest_release()
    {
        var s = MergedReleases();
        MergedPullRequest? asked = null;
        string? askedDef = null;

        var result = Make(s).UndoRelease(Repo, "boss", (release, def) => { asked = release; askedDef = def; return true; });

        Assert.Equal(new UndoResult(UndoOutcome.Opened, "https://github.com/club/app/pull/31"), result);
        Assert.Equal(29, asked!.Number);
        Assert.Equal("main", askedDef);

        var body = System.Text.Json.JsonDocument.Parse(Assert.Single(s.Bodies)).RootElement;
        Assert.Contains("revertPullRequest", body.GetProperty("query").GetString());
        var vars = body.GetProperty("variables");
        Assert.Equal("PR_new", vars.GetProperty("id").GetString());
        Assert.Equal("Undo Release 2026-12-03", vars.GetProperty("t").GetString());
        Assert.Equal("Reverses release #29. Opened with GitDock by boss.", vars.GetProperty("b").GetString());
    }

    [Fact]
    public void Undo_looks_for_merged_requests_from_staging_into_the_default_branch()
    {
        var s = MergedReleases();

        Make(s).UndoRelease(Repo, "boss", (_, _) => false);

        var args = s.Calls.First(c => c[0] == "pr" && c.Contains("merged")).ToList();
        Assert.Equal("staging", args[args.IndexOf("--head") + 1]);
        Assert.Equal("main", args[args.IndexOf("--base") + 1]);
    }

    [Fact]
    public void Undo_reports_an_open_undo_request_instead_of_a_second_one()
    {
        var s = MergedReleases();
        s.PrList = "[{\"number\":30,\"title\":\"Undo Release 2026-12-03\",\"url\":\"https://github.com/club/app/pull/30\"}]";

        var result = Make(s).UndoRelease(Repo, "boss", (_, _) => throw new Exception("must not ask"));

        Assert.Equal(new UndoResult(UndoOutcome.AlreadyOpen, "https://github.com/club/app/pull/30"), result);
        Assert.Empty(s.Bodies);
    }

    [Fact]
    public void Undo_does_nothing_when_the_person_says_no()
    {
        var s = MergedReleases();

        var result = Make(s).UndoRelease(Repo, "boss", (_, _) => false);

        Assert.Equal(UndoOutcome.Cancelled, result.Outcome);
        Assert.Empty(s.Bodies);
    }

    [Fact]
    public void Undo_refuses_a_personal_project()
    {
        var s = MergedReleases();
        s.Api["GET repos/club/app"] = "{\"default_branch\":\"main\",\"owner\":{\"type\":\"User\"}}";

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).UndoRelease(Repo, "boss", (_, _) => true));

        Assert.StartsWith("Undo release works for club projects", ex.Message);
    }

    [Fact]
    public void Undo_refuses_someone_who_is_not_a_lead()
    {
        var s = MergedReleases();

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).UndoRelease(Repo, "dev", (_, _) => true));

        Assert.StartsWith("Only Leads can undo a release", ex.Message);
        Assert.Empty(s.Bodies);
    }

    [Fact]
    public void Undo_refuses_when_nothing_was_released()
    {
        var s = MergedReleases();
        s.ReleaseList = "[]";

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).UndoRelease(Repo, "boss", (_, _) => true));

        Assert.Equal("Nothing to undo: no release request from staging into main has been merged yet.", ex.Message);
    }

    [Fact]
    public void Undo_passes_on_what_github_says_when_it_refuses_the_revert()
    {
        var s = MergedReleases();
        s.Api["POST graphql"] = "{\"errors\":[{\"message\":\"Pull request is not mergeable\"}]}";

        var ex = Assert.Throws<InvalidOperationException>(() => Make(s).UndoRelease(Repo, "boss", (_, _) => true));

        Assert.Equal("GitHub did not open the undo request: Pull request is not mergeable", ex.Message);
    }

    [Fact]
    public void ParseMergedPullRequests_puts_the_newest_merge_first_and_unknown_times_last()
    {
        var list = GhClient.ParseMergedPullRequests(
            "[{\"number\":1,\"title\":\"a\",\"url\":\"u1\",\"id\":\"I1\",\"mergedAt\":\"2026-01-01T00:00:00Z\"},"
          + "{\"number\":2,\"title\":\"b\",\"url\":\"u2\",\"id\":\"I2\"},"
          + "{\"number\":3,\"title\":\"c\",\"url\":\"u3\",\"id\":\"I3\",\"mergedAt\":\"2026-02-01T00:00:00Z\"}]");

        Assert.Equal(new[] { 3, 1, 2 }, list.Select(p => p.Number));
        Assert.Equal("I3", list[0].NodeId);
        Assert.Empty(GhClient.ParseMergedPullRequests(""));
        Assert.Empty(GhClient.ParseMergedPullRequests("{}"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("{\"data\":null}", "")]
    [InlineData(RevertAnswer, "https://github.com/club/app/pull/31")]
    public void ParseRevertUrl_reads_the_new_request_address(string json, string expected)
        => Assert.Equal(expected, GhClient.ParseRevertUrl(json));
}
