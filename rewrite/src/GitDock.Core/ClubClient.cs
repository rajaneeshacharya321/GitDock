using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>A person in the club's organization: their club role (null when they are in none of the club teams) and whether they were only invited so far.</summary>
public sealed record ClubPerson(string Login, ClubRole? Role, bool Pending)
{
    /// <summary>The role in plain words, for a list.</summary>
    public string RoleText => Pending ? "Invitation pending" : Role switch
    {
        ClubRole.Admin => "Admin (organization owner)",
        ClubRole.Lead => "Lead",
        ClubRole.Developer => "Developer",
        ClubRole.Intern => "Intern",
        _ => "No club role yet",
    };
}

/// <summary>
/// The GitHub calls of Club setup: the three teams, their access to a project, the staging branch, a file
/// kept in the project (CODEOWNERS) and a person's role. Thin on purpose: the rules and the wording live
/// in <see cref="ClubRules"/>, the transport in <see cref="GhClient"/>. Ported from Ensure-ClubTeams,
/// Grant-ClubTeams, Ensure-StagingBranch, Set-ClubFile and Set-ClubRole of the PowerShell app.
/// A refusal by GitHub throws <see cref="GitException"/>; the caller turns it into words with
/// <see cref="ClubRules.Explain"/>.
/// </summary>
public sealed class ClubClient
{
    private readonly GhClient _gh;
    private readonly Action<string> _log;

    /// <param name="gh">The GitHub client.</param>
    /// <param name="log">Where progress lines go (the activity log); nothing happens when null.</param>
    public ClubClient(GhClient gh, Action<string>? log = null)
    {
        _gh = gh;
        _log = log ?? (_ => { });
    }

    /// <summary>
    /// Makes sure the three club teams exist in the organization (creating missing ones as "closed"
    /// teams). Returns each team's GitHub id by name.
    /// </summary>
    public IReadOnlyDictionary<string, long> EnsureTeams(string org)
    {
        var ids = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var team in ClubRules.Teams)
        {
            var existing = _gh.TryApi("GET", $"orgs/{org}/teams/{team.Slug}");
            string answer;
            if (!string.IsNullOrWhiteSpace(existing))
            {
                answer = existing;
            }
            else
            {
                _log($"Creating the team \"{team.Slug}\"...");
                answer = _gh.Api("POST", $"orgs/{org}/teams", Json(new Dictionary<string, object>
                {
                    ["name"] = team.Slug,
                    ["description"] = "GitDock club role: " + team.Role,
                    ["privacy"] = "closed",
                }));
            }
            ids[team.Slug] = ReadId(answer);
        }
        return ids;
    }

    /// <summary>Gives each club team its access (Interns and Developers write, Leads maintain) to a project.</summary>
    public void GrantTeams(string org, string repo)
    {
        foreach (var team in ClubRules.Teams)
        {
            _gh.Api("PUT", $"orgs/{org}/teams/{team.Slug}/repos/{org}/{repo}",
                Json(new Dictionary<string, object> { ["permission"] = team.Permission }));
        }
    }

    /// <summary>
    /// Makes sure the project has a <c>staging</c> branch, created from <paramref name="defaultBranch"/>.
    /// Returns true when it had to be created.
    /// </summary>
    public bool EnsureStagingBranch(string org, string repo, string defaultBranch)
    {
        var have = _gh.TryApi("GET", $"repos/{org}/{repo}/git/ref/heads/{ClubRules.StagingBranch}");
        if (!string.IsNullOrWhiteSpace(have)) return false;

        var baseRef = _gh.Api("GET", $"repos/{org}/{repo}/git/ref/heads/{defaultBranch}");
        var sha = ReadObjectSha(baseRef);
        _gh.Api("POST", $"repos/{org}/{repo}/git/refs", Json(new Dictionary<string, object>
        {
            ["ref"] = "refs/heads/" + ClubRules.StagingBranch,
            ["sha"] = sha,
        }));
        return true;
    }

    /// <summary>
    /// Writes a text file on a branch of the project (UTF-8, no byte order mark). Does nothing and returns
    /// false when the file already has exactly this text; returns true when it was created or changed.
    /// </summary>
    public bool SetFile(string org, string repo, string branch, string path, string text, string message)
    {
        var endpoint = $"repos/{org}/{repo}/contents/{path}";
        var current = _gh.TryApi("GET", $"{endpoint}?ref={branch}");
        var existing = string.IsNullOrWhiteSpace(current) ? null : ReadFile(current);

        var b64 = Convert.ToBase64String(new UTF8Encoding(false).GetBytes(text));
        if (existing is not null && existing.Content == b64) return false;

        var body = new Dictionary<string, object>
        {
            ["message"] = message,
            ["content"] = b64,
            ["branch"] = branch,
        };
        if (existing is not null) body["sha"] = existing.Sha;

        _gh.Api("PUT", endpoint, Json(body));
        return true;
    }

    /// <summary>
    /// Gives a person a club role: makes sure the teams exist, gives them access to the project (when one
    /// is named), puts the person in the right team and takes them out of the other club teams. Admins
    /// become organization owners and are also placed in the Leads team, so their approvals count.
    /// </summary>
    public void SetRole(string org, string login, ClubRole role, string? repo = null)
    {
        RequireLogin(login);
        EnsureTeams(org);
        if (!string.IsNullOrEmpty(repo)) GrantTeams(org, repo);

        var keep = RolePolicy.TeamFor(role);
        var orgRole = role == ClubRole.Admin ? "admin" : "member";

        _gh.Api("PUT", $"orgs/{org}/memberships/{login}", Json(new Dictionary<string, object> { ["role"] = orgRole }));
        _gh.Api("PUT", $"orgs/{org}/teams/{keep}/memberships/{login}", Json(new Dictionary<string, object> { ["role"] = "member" }));

        foreach (var team in ClubRules.Teams)
        {
            if (team.Slug != keep) _gh.TryApi("DELETE", $"orgs/{org}/teams/{team.Slug}/memberships/{login}");
        }
    }

    /// <summary>
    /// A person's club role in an organization, or null when they are not an active member or belong to
    /// none of the club teams. Organization owners are Admins. Reads only; changes nothing.
    /// </summary>
    public ClubRole? GetRole(string org, string login)
    {
        var membership = _gh.TryApi("GET", $"orgs/{org}/memberships/{login}");
        if (string.IsNullOrWhiteSpace(membership) || ReadString(membership, "state") != "active") return null;

        var isOwner = ReadString(membership, "role") == "admin";
        var teams = new List<string>();
        foreach (var team in ClubRules.Teams)
        {
            var m = _gh.TryApi("GET", $"orgs/{org}/teams/{team.Slug}/memberships/{login}");
            if (!string.IsNullOrWhiteSpace(m) && ReadString(m, "state") == "active") teams.Add(team.Slug);
        }
        return RolePolicy.FromTeams(teams, isOwner);
    }

    /// <summary>
    /// Everyone in the organization with their club role, plus people who were invited and have not joined
    /// yet. Highest role first, then people without a club role, then pending invitations; each group by
    /// name. Reads only (about five GitHub calls, however many people there are). A refusal while reading
    /// the member list throws <see cref="GitException"/>; teams or invitations that cannot be read count as empty.
    /// </summary>
    public IReadOnlyList<ClubPerson> ListPeople(string org)
    {
        var owners = Logins(_gh.ApiList($"orgs/{org}/members?role=admin&per_page=100"));
        var everyone = Logins(_gh.ApiList($"orgs/{org}/members?per_page=100"));

        var teamsOf = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var team in ClubRules.Teams)
        {
            foreach (var login in Logins(_gh.TryApiList($"orgs/{org}/teams/{team.Slug}/members?per_page=100")))
            {
                if (!teamsOf.TryGetValue(login, out var list)) teamsOf[login] = list = new List<string>();
                list.Add(team.Slug);
            }
        }

        var people = new List<ClubPerson>();
        foreach (var login in everyone)
        {
            teamsOf.TryGetValue(login, out var teams);
            people.Add(new ClubPerson(login, RolePolicy.FromTeams(teams ?? new List<string>(), owners.Contains(login)), false));
        }
        foreach (var login in Logins(_gh.TryApiList($"orgs/{org}/invitations?per_page=100")))
        {
            if (!everyone.Contains(login)) people.Add(new ClubPerson(login, null, true));
        }

        return people
            .OrderByDescending(p => p.Role.HasValue ? (int)p.Role.Value : -1)
            .ThenBy(p => p.Pending)
            .ThenBy(p => p.Login, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Takes a person out of the organization (which removes them from every club team too), or cancels
    /// their invitation when they have not joined yet. GitHub refuses to remove the last owner.
    /// </summary>
    public void RemovePerson(string org, string login)
    {
        RequireLogin(login);
        _gh.Api("DELETE", $"orgs/{org}/memberships/{login}");
    }

    /// <summary>True when <paramref name="login"/> looks like a GitHub user name (letters, digits and single hyphens, up to 39 characters).</summary>
    public static bool IsValidLogin(string? login)
        => !string.IsNullOrEmpty(login) && Regex.IsMatch(login, "^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\\z");

    private static void RequireLogin(string? login)
    {
        if (!IsValidLogin(login))
            throw new InvalidOperationException($"\"{login}\" is not a GitHub user name. Use the name that appears after github.com/ on their profile.");
    }

    private static HashSet<string> Logins(IEnumerable<JsonElement> items)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.String
                && !string.IsNullOrEmpty(l.GetString()))
                set.Add(l.GetString()!);
        }
        return set;
    }

    /// <summary>
    /// Sets up everything a club project needs and reports each step: roles ready, CODEOWNERS, the staging
    /// branch and the protection rules of the default branch and of staging. A step that GitHub refuses is
    /// reported as a failure (with <see cref="ClubRules.Explain"/> wording) and the next step still runs.
    /// Throws <see cref="InvalidOperationException"/> when the project has no commit yet. The signed-in
    /// person is put in the Leads team so their own approvals count.
    /// </summary>
    public IReadOnlyList<RuleLine> ApplyRules(string org, string repo, ApplyOptions options, string signedInLogin)
    {
        var report = new List<RuleLine>();
        var info = _gh.Api("GET", $"repos/{org}/{repo}");
        var def = ReadString(info, "default_branch");

        var head = _gh.TryApi("GET", $"repos/{org}/{repo}/git/ref/heads/{def}");
        if (string.IsNullOrWhiteSpace(head))
            throw new InvalidOperationException("This project has no commits yet. Make a first commit (Commit & Build page), then apply the safety rules.");

        _log("Setting up the roles...");
        EnsureTeams(org);
        GrantTeams(org, repo);
        _gh.TryApi("PUT", $"orgs/{org}/teams/{RolePolicy.LeadsTeam}/memberships/{signedInLogin}",
            Json(new Dictionary<string, object> { ["role"] = "member" }));
        report.Add(new(RuleKind.Ok, "Roles ready. Interns and Developers can write, Leads can maintain (teams club-interns, club-developers, club-leads). Admins are also put in club-leads so their approvals count."));

        var owners = ClubRules.CodeOwners(org);
        const string ownersMessage = "GitDock: only Developers and Leads approve changes";
        if (options.CodeOwners)
        {
            try
            {
                var changed = SetFile(org, repo, def, ClubRules.CodeOwnersPath, owners, ownersMessage);
                report.Add(new(RuleKind.Ok, changed ? $"CODEOWNERS written on {def}." : $"CODEOWNERS already up to date on {def}."));
            }
            catch (GitException ex)
            {
                report.Add(new(RuleKind.Fail, $"Could not write CODEOWNERS on {def}: {ClubRules.Explain(ex.Message)}"));
            }
        }

        var created = EnsureStagingBranch(org, repo, def);
        report.Add(new(RuleKind.Ok, created ? $"Created the staging branch from {def}." : "The staging branch already exists."));

        if (options.CodeOwners && !created)
        {
            try { SetFile(org, repo, ClubRules.StagingBranch, ClubRules.CodeOwnersPath, owners, ownersMessage); }
            catch (GitException ex)
            {
                report.Add(new(RuleKind.Fail, $"Could not update CODEOWNERS on staging: {ClubRules.Explain(ex.Message)}"));
            }
        }

        foreach (var (branch, review) in new[] { (def, options.ProtectDefaultBranch), (ClubRules.StagingBranch, options.ProtectStaging) })
        {
            var choice = new ProtectionChoice(review, options.BlockForcePushAndDelete, options.EnforceAdmins, options.CodeOwners);
            if (!ClubRules.ShouldProtect(choice))
            {
                report.Add(new(RuleKind.Skip, $"{branch}: no rule selected, left as it is."));
                continue;
            }

            try
            {
                _gh.Api("PUT", $"repos/{org}/{repo}/branches/{branch}/protection", ClubRules.ProtectionBody(choice));
                var what = new List<string>();
                if (review) what.Add("needs 1 approval");
                if (options.BlockForcePushAndDelete) what.Add("no force-push, no delete");
                if (options.EnforceAdmins) what.Add("applies to admins");
                report.Add(new(RuleKind.Ok, $"{branch} is protected: {string.Join(", ", what)}."));
            }
            catch (GitException ex)
            {
                report.Add(new(RuleKind.Fail, $"{branch}: {ClubRules.Explain(ex.Message)}"));
            }
        }
        return report;
    }

    /// <summary>
    /// Reads what is switched on right now: each team's access, the CODEOWNERS file and the protection of
    /// the default branch and of staging, as report lines.
    /// </summary>
    public IReadOnlyList<RuleLine> CheckRules(string org, string repo)
    {
        var report = new List<RuleLine>();
        var def = ReadString(_gh.Api("GET", $"repos/{org}/{repo}"), "default_branch");

        foreach (var team in ClubRules.Teams)
        {
            var answer = _gh.TryApi("GET", $"orgs/{org}/teams/{team.Slug}/repos/{org}/{repo}");
            report.Add(ClubRules.DescribeTeamAccess(team.Slug, answer is null ? null : ReadString(answer, "role_name")));
        }

        var owners = _gh.TryApi("GET", $"repos/{org}/{repo}/contents/{ClubRules.CodeOwnersPath}?ref={def}");
        report.Add(ClubRules.DescribeCodeOwners(!string.IsNullOrWhiteSpace(owners), def));

        foreach (var branch in new[] { def, ClubRules.StagingBranch })
        {
            var protection = ClubRules.ParseProtection(_gh.TryApi("GET", $"repos/{org}/{repo}/branches/{branch}/protection"));
            report.AddRange(ClubRules.Describe(branch, protection));
        }
        return report;
    }

    private static string ReadString(string json, string name)
    {
        if (string.IsNullOrWhiteSpace(json)) return string.Empty;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Object
               && doc.RootElement.TryGetProperty(name, out var p)
               && p.ValueKind == JsonValueKind.String
            ? p.GetString() ?? string.Empty
            : string.Empty;
    }

    private sealed record RemoteFile(string Sha, string Content);

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static long ReadId(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Object
               && doc.RootElement.TryGetProperty("id", out var id)
               && id.ValueKind == JsonValueKind.Number
               && id.TryGetInt64(out var n)
            ? n
            : 0;
    }

    private static string ReadObjectSha(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("object", out var obj)
            && obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty("sha", out var sha)
            && sha.ValueKind == JsonValueKind.String
            && !string.IsNullOrEmpty(sha.GetString()))
            return sha.GetString()!;
        throw new InvalidOperationException("GitHub did not say where the default branch points.");
    }

    private static RemoteFile? ReadFile(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
        var sha = doc.RootElement.TryGetProperty("sha", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() ?? "" : "";
        var content = doc.RootElement.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() ?? "" : "";
        // GitHub wraps the base64 text in line breaks.
        return new RemoteFile(sha, string.Concat(content.Where(ch => !char.IsWhiteSpace(ch))));
    }
}
