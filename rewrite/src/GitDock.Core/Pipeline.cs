using System.Globalization;
using System.Text.Json;

namespace GitDock.Core;

/// <summary>How a pipeline stage should be coloured.</summary>
public enum StageTone { Neutral, Good, Warning, Bad }

/// <summary>One box of the pipeline board: a big value ("3", "Passing", "v1.2") and a line under it.</summary>
public sealed record PipelineStage(string Name, string Big, string Sub, StageTone Tone = StageTone.Neutral);

/// <summary>
/// The pipeline board of a project: Working, In review, Staging, Testing, Production (in that order).
/// <paramref name="Notes"/> holds things that could not be read; the board still shows the rest.
/// </summary>
public sealed record PipelineBoard(
    string Repo, string DefaultBranch, bool HasStaging, IReadOnlyList<PipelineStage> Stages, IReadOnlyList<string> Notes);

/// <summary>How "Promote to production" ended.</summary>
public enum PromoteOutcome { Opened, AlreadyOpen, Cancelled }

public sealed record PromoteResult(PromoteOutcome Outcome, string Url);

/// <summary>How "Undo release" ended.</summary>
public enum UndoOutcome { Opened, AlreadyOpen, Cancelled }

public sealed record UndoResult(UndoOutcome Outcome, string Url);

/// <summary>
/// Reads the pipeline board and opens release requests, ported from Refresh-Pipeline and the Promote button
/// of the PowerShell app (Phase 4). Everything goes through <see cref="GhClient"/>, so tests need no network.
/// </summary>
public sealed class Pipeline
{
    public const string Staging = "staging";

    private readonly GhClient _gh;
    private readonly TimeZoneInfo _zone;

    /// <param name="zone">Dates are shown in this time zone (the computer's own when null).</param>
    public Pipeline(GhClient gh, TimeZoneInfo? zone = null)
    {
        _gh = gh;
        _zone = zone ?? TimeZoneInfo.Local;
    }

    /// <summary>Reads the five stages of <paramref name="repo"/> ("owner/name").</summary>
    public PipelineBoard Read(string repo)
    {
        var info = Object(_gh.TryApi("GET", $"repos/{repo}"))
            ?? throw new InvalidOperationException($"Could not read {repo} on GitHub. Check that you are signed in and have access.");
        var def = Str(info, "default_branch");
        var hasStaging = StagingExists(repo);
        var notes = new List<string>();
        var stages = new List<PipelineStage>();

        // Working and In review
        IReadOnlyList<PullRequestInfo> open = Array.Empty<PullRequestInfo>();
        try { open = _gh.ListPullRequests(repo, "open", limit: 100); }
        catch (GitException ex) { notes.Add("Could not list requests: " + ex.Message); }

        var heads = new HashSet<string>(open.Select(p => p.HeadBranch), StringComparer.OrdinalIgnoreCase);
        var tasks = 0;
        try
        {
            tasks = _gh.ApiList($"repos/{repo}/branches?per_page=100")
                .Select(b => Str(b, "name"))
                .Count(n => n.StartsWith(TaskRules.TaskPrefix, StringComparison.OrdinalIgnoreCase) && !heads.Contains(n));
        }
        catch (GitException ex) { notes.Add("Could not list branches: " + ex.Message); }

        var drafts = open.Count(p => p.IsDraft);
        stages.Add(new("Working", Count(tasks + drafts), "task(s) started, not sent for review yet"));
        stages.Add(new("In review", Count(open.Count - drafts), "request(s) waiting for approval"));

        // Staging
        if (!hasStaging)
        {
            stages.Add(new("Staging", "-", "No staging branch yet. Create it on the Club setup page."));
        }
        else
        {
            var ahead = AheadOfDefault(repo, def);
            stages.Add(ahead is null
                ? new("Staging", "-", $"Could not compare staging with {def}.")
                : new("Staging", Count(ahead.Value), $"approved change(s) on staging, not in {def} yet"));
        }

        // Testing: newest automatic test run on staging (or the default branch when there is no staging)
        var testBranch = hasStaging ? Staging : def;
        var runs = Object(_gh.TryApi("GET", $"repos/{repo}/actions/runs?branch={Uri.EscapeDataString(testBranch)}&per_page=1"));
        if (runs is { } r && r.TryGetProperty("workflow_runs", out var list)
            && list.ValueKind == JsonValueKind.Array && list.GetArrayLength() > 0)
        {
            var run = list[0];
            var (big, tone) = Str(run, "status") != "completed"
                ? ("Running", StageTone.Warning)
                : Str(run, "conclusion") switch
                {
                    "success" => ("Passing", StageTone.Good),
                    "failure" => ("Failing", StageTone.Bad),
                    var other => (other, StageTone.Warning),
                };
            stages.Add(new("Testing", big, $"{Str(run, "name")} on {testBranch}, {Date(Str(run, "created_at"))}", tone));
        }
        else
        {
            stages.Add(new("Testing", "No tests", $"No automatic test run found on {testBranch}."));
        }

        // Production: newest release, else newest change on the default branch
        var release = Object(_gh.TryApi("GET", $"repos/{repo}/releases/latest"));
        var commit = Object(_gh.TryApi("GET", $"repos/{repo}/commits/{def}"));
        var message = commit is { } c && c.TryGetProperty("commit", out var inner) && inner.ValueKind == JsonValueKind.Object
            ? Str(inner, "message").Split('\n')[0].TrimEnd('\r')
            : string.Empty;
        var tag = release is { } rel ? Str(rel, "tag_name") : string.Empty;

        if (tag.Length > 0)
            stages.Add(new("Production", tag, $"latest release, {Date(Str(release!.Value, "published_at"))}. On {def}: {message}"));
        else if (commit is { } cm && Str(cm, "sha").Length >= 7)
            stages.Add(new("Production", Str(cm, "sha")[..7], $"On {def}: {message}"));
        else
            stages.Add(new("Production", "-", $"Could not read {def}."));

        return new PipelineBoard(repo, def, hasStaging, stages, notes);
    }

    /// <summary>
    /// Opens a release request from staging into the default branch ("Release yyyy-MM-dd"). Only for club
    /// projects and only for Leads (active members of club-leads). Refusals throw
    /// <see cref="InvalidOperationException"/>. An already open release request is reported, not doubled.
    /// <paramref name="confirm"/> is asked with the default branch's name before anything is opened.
    /// </summary>
    public PromoteResult Promote(string repo, string login, DateTime now, Func<string, bool> confirm)
    {
        var info = Object(_gh.TryApi("GET", $"repos/{repo}"))
            ?? throw new InvalidOperationException($"Could not read {repo} on GitHub. Check that you are signed in and have access.");
        var ownerType = info.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.Object
            ? Str(owner, "type") : string.Empty;
        if (ownerType != "Organization")
            throw new InvalidOperationException(
                "Promote works for club projects (inside an organization). Set the club up on the Club setup page first.");
        if (!IsLead(repo, login))
            throw new InvalidOperationException(
                "Only Leads can promote to production. Ask a Lead (or an admin of the club) to do this step.");

        var def = Str(info, "default_branch");
        if (!StagingExists(repo))
            throw new InvalidOperationException("There is no staging branch yet. Create it on the Club setup page.");
        if (AheadOfDefault(repo, def) is < 1)
            throw new InvalidOperationException($"Nothing to promote: staging has no new changes compared with {def}.");

        var existing = _gh.ListPullRequests(repo, "open", head: Staging, baseBranch: def, limit: 5).FirstOrDefault();
        if (existing is not null) return new PromoteResult(PromoteOutcome.AlreadyOpen, existing.Url);

        if (!confirm(def)) return new PromoteResult(PromoteOutcome.Cancelled, string.Empty);

        var url = _gh.CreatePullRequest(repo, Staging, def,
            "Release " + now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            $"Promote staging to production. Opened with GitDock by {login}.");
        return new PromoteResult(PromoteOutcome.Opened, url);
    }

    /// <summary>
    /// Opens a request that reverses the newest release (the newest merged request from staging into the default
    /// branch), titled "Undo &lt;its title&gt;". Only for club projects and only for Leads. Refusals throw
    /// <see cref="InvalidOperationException"/>. An already open undo request is reported, not doubled. Nothing is
    /// deleted, merged or force-pushed: the usual approvals still apply. <paramref name="confirm"/> is asked with the
    /// release and the default branch's name before anything is opened.
    /// </summary>
    public UndoResult UndoRelease(string repo, string login, Func<MergedPullRequest, string, bool> confirm)
    {
        var info = Object(_gh.TryApi("GET", $"repos/{repo}"))
            ?? throw new InvalidOperationException($"Could not read {repo} on GitHub. Check that you are signed in and have access.");
        var ownerType = info.TryGetProperty("owner", out var owner) && owner.ValueKind == JsonValueKind.Object
            ? Str(owner, "type") : string.Empty;
        if (ownerType != "Organization")
            throw new InvalidOperationException(
                "Undo release works for club projects (inside an organization). Set the club up on the Club setup page first.");
        if (!IsLead(repo, login))
            throw new InvalidOperationException(
                "Only Leads can undo a release. Ask a Lead (or an admin of the club) to do this step.");

        var def = Str(info, "default_branch");
        var release = _gh.ListMergedPullRequests(repo, Staging, def).FirstOrDefault()
            ?? throw new InvalidOperationException($"Nothing to undo: no release request from staging into {def} has been merged yet.");

        var title = "Undo " + release.Title;
        var existing = _gh.ListPullRequests(repo, "open", baseBranch: def, limit: 100)
            .FirstOrDefault(p => string.Equals(p.Title, title, StringComparison.Ordinal));
        if (existing is not null) return new UndoResult(UndoOutcome.AlreadyOpen, existing.Url);

        if (!confirm(release, def)) return new UndoResult(UndoOutcome.Cancelled, string.Empty);

        var url = _gh.RevertPullRequest(release.NodeId, title,
            $"Reverses release #{release.Number}. Opened with GitDock by {login}.");
        return new UndoResult(UndoOutcome.Opened, url);
    }

    /// <summary>True when <paramref name="login"/> is an active member of the Leads team of the project's organization.</summary>
    public bool IsLead(string repo, string login)
    {
        var org = repo.Split('/')[0];
        var m = Object(_gh.TryApi("GET", $"orgs/{org}/teams/{RolePolicy.LeadsTeam}/memberships/{login}"));
        return m is { } membership && Str(membership, "state") == "active";
    }

    private bool StagingExists(string repo)
        => !string.IsNullOrWhiteSpace(_gh.TryApi("GET", $"repos/{repo}/git/ref/heads/{Staging}"));

    /// <summary>How many commits staging has that the default branch does not; null when GitHub cannot compare.</summary>
    private int? AheadOfDefault(string repo, string def)
    {
        var cmp = Object(_gh.TryApi("GET", $"repos/{repo}/compare/{def}...{Staging}"));
        return cmp is { } c && c.TryGetProperty("ahead_by", out var a) && a.TryGetInt32(out var n) ? n : null;
    }

    private string Date(string iso)
        => DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d)
            ? TimeZoneInfo.ConvertTime(d, _zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : iso;

    private static string Count(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static JsonElement? Object(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException) { return null; }
    }

    private static string Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() ?? string.Empty
            : string.Empty;
}
