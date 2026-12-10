using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>The GitHub account GitHub CLI is signed in with.</summary>
/// <param name="Login">The user name.</param>
/// <param name="Id">The numeric GitHub id (used for the no-reply commit e-mail).</param>
/// <param name="HasWorkflow">False only when the permission list is known and lacks "workflow".</param>
/// <param name="Scopes">The permission list as gh prints it; empty when it could not be read.</param>
/// <param name="Missing">Everyday permissions that are missing (empty when unknown).</param>
public sealed record GhAccount(string Login, string Id, bool HasWorkflow, string Scopes, IReadOnlyList<string> Missing)
{
    /// <summary>True when managing a club is allowed (unknown counts as allowed, see <see cref="GhScopes"/>).</summary>
    public bool HasTeamScope => GhScopes.HasTeamScope(Scopes);
}

/// <summary>
/// One signed-in account as listed on the Accounts page (ACC-01).
/// </summary>
/// <param name="Login">The user name.</param>
/// <param name="IsActive">True for the account GitHub CLI uses right now.</param>
/// <param name="Scopes">This account's own permission list as gh prints it; empty when it could not be read.</param>
/// <param name="ScopesKnown">False when gh printed no permission list for this account (for example a stale sign-in).</param>
/// <param name="Missing">Everyday permissions that are missing (empty when unknown).</param>
/// <param name="HasTeamScope">True when managing a club is allowed (unknown counts as allowed).</param>
public sealed record GhAccountRow(
    string Login, bool IsActive, string Scopes, bool ScopesKnown, IReadOnlyList<string> Missing, bool HasTeamScope);

/// <summary>One review request (pull request) as GitHub reports it.</summary>
public sealed record PullRequestInfo(
    int Number, string Title, string State, string Author, string HeadBranch, bool IsDraft, string Url);

/// <summary>A review request that was merged. <paramref name="NodeId"/> is GitHub's own id (needed to revert it).</summary>
public sealed record MergedPullRequest(int Number, string Title, string Url, string NodeId, DateTimeOffset? MergedAt);

/// <summary>
/// Talks to GitHub through GitHub CLI (<c>gh</c>), like the PowerShell app does today; later this can
/// be replaced by direct API calls without changing the callers. Works on top of
/// <see cref="IToolRunner"/>, so tests use a fake runner and need no sign-in or network.
/// Questions with a natural "no" return null; a command that should simply work but does not throws
/// <see cref="GitException"/>.
/// </summary>
public sealed class GhClient
{
    private const string Host = "github.com";
    private static readonly Regex Url = new(@"https://\S+", RegexOptions.Compiled);

    private readonly IToolRunner _gh;
    private readonly string _workingDirectory;

    /// <param name="gh">The runner for the gh program (see <see cref="CreateRunner"/>).</param>
    /// <param name="workingDirectory">Where gh runs; commands that name the repository with -R need no
    /// project folder, so the temp folder is the default.</param>
    public GhClient(IToolRunner gh, string? workingDirectory = null)
    {
        _gh = gh;
        _workingDirectory = workingDirectory ?? Path.GetTempPath();
    }

    /// <summary>
    /// The real runner for gh: no prompts, no colours, no update notices (gh must never wait for a
    /// keyboard nobody can see).
    /// </summary>
    public static GitRunner CreateRunner(string ghExe = "gh")
        => new(ghExe, new Dictionary<string, string>
        {
            ["GH_PROMPT_DISABLED"] = "1",
            ["NO_COLOR"] = "1",
            ["GH_NO_UPDATE_NOTIFIER"] = "1",
        });

    /// <summary>
    /// Asks GitHub who gh is signed in as (the most reliable "am I signed in" test) and reads that
    /// account's permissions. Returns null when not signed in; <paramref name="note"/> then says why.
    /// </summary>
    public GhAccount? GetAccount(out string note)
    {
        note = string.Empty;

        var user = Run("api", "user", "--hostname", Host, "--jq", ".login");
        var login = user.Output.Trim();
        if (!user.Succeeded || login.Length == 0)
        {
            note = user.Text.Length > 0 ? user.Text : $"gh exited with code {user.ExitCode}";
            return null;
        }

        var id = Run("api", "user", "--hostname", Host, "--jq", ".id").Output.Trim();

        var status = Run("auth", "status", "--hostname", Host);
        var text = status.Output + " " + status.Error;

        var hasWorkflow = true;
        var scopes = string.Empty;
        if (text.Contains("Token scopes", StringComparison.Ordinal))
        {
            scopes = GhScopes.For(text, login);
            if (scopes.Length > 0) hasWorkflow = scopes.Contains("workflow", StringComparison.Ordinal);
        }

        return new GhAccount(login, id, hasWorkflow, scopes, GhScopes.Missing(scopes));
    }

    /// <summary>
    /// The accounts signed in to GitHub CLI on this computer. Empty when there are none. The exit code is
    /// ignored on purpose: gh reports failure when any one account has a stale sign-in.
    /// </summary>
    public IReadOnlyList<string> ListAccounts()
    {
        var status = Run("auth", "status", "--hostname", Host);
        return GhScopes.Accounts(status.Output + "\n" + status.Error);
    }

    /// <summary>
    /// The accounts signed in to GitHub CLI, one row each with its own permissions and whether it is the
    /// active one (ACC-01). One <c>gh auth status</c> call; the exit code is ignored for the same reason as
    /// in <see cref="ListAccounts"/>. Empty when nobody is signed in.
    /// </summary>
    public IReadOnlyList<GhAccountRow> ListAccountRows()
    {
        var status = Run("auth", "status", "--hostname", Host);
        return GhScopes.Overview(status.Output + "\n" + status.Error);
    }

    /// <summary>The installed GitHub CLI version, or null when gh is missing or does not answer.</summary>
    public string? ReadVersion() => ToolVersions.ReadGh(_gh);

    /// <summary>
    /// Makes another signed-in account the active one (<c>gh auth switch</c>). This affects every use of
    /// GitHub CLI on this computer, not only GitDock.
    /// </summary>
    public void SwitchAccount(string login)
    {
        if (!ClubClient.IsValidLogin(login))
            throw new ArgumentException($"\"{login}\" is not a GitHub user name.", nameof(login));
        Must(Run("auth", "switch", "--hostname", Host, "--user", login), "Switching the account");
    }

    /// <summary>
    /// Signs one account out of GitHub CLI on this computer (<c>gh auth logout</c>, ACC-03). The GitHub
    /// account and its repositories are not affected.
    /// </summary>
    public void SignOut(string login)
    {
        if (!ClubClient.IsValidLogin(login))
            throw new ArgumentException($"\"{login}\" is not a GitHub user name.", nameof(login));
        Must(Run("auth", "logout", "--hostname", Host, "--user", login), "Signing out");
    }

    /// <summary>
    /// The stored token of one signed-in account, so work can be done as that account without switching.
    /// Keep it in memory only: never log it or put it on a command line.
    /// </summary>
    public string GetToken(string login)
    {
        if (!ClubClient.IsValidLogin(login))
            throw new ArgumentException($"\"{login}\" is not a GitHub user name.", nameof(login));
        var r = Run("auth", "token", "--hostname", Host, "--user", login);
        var token = r.Output.Trim();
        if (!r.Succeeded || token.Length == 0)
            throw new GitException($"Reading the sign-in of {login} (sign in to that account again)",
                new GitResult(r.ExitCode, string.Empty, r.Error));
        return token;
    }

    /// <summary>Like <see cref="CreateRunner"/>, but gh acts as the owner of <paramref name="token"/>
    /// (passed in the environment, never as an argument).</summary>
    public static GitRunner CreateRunnerAs(string token, string ghExe = "gh")
        => new(ghExe, new Dictionary<string, string>
        {
            ["GH_PROMPT_DISABLED"] = "1",
            ["NO_COLOR"] = "1",
            ["GH_NO_UPDATE_NOTIFIER"] = "1",
            ["GH_TOKEN"] = token,
        });

    /// <summary>
    /// The arguments for adding an account (<c>gh auth login</c> in the browser). It needs a visible window
    /// and a person, so the caller starts it through the platform seam; this only builds the arguments.
    /// <paramref name="extraScopes"/> are added to the everyday permissions, each once.
    /// </summary>
    public static IReadOnlyList<string> LoginArguments(IEnumerable<string>? extraScopes = null)
    {
        var scopes = GhScopes.Everyday.ToList();
        foreach (var s in extraScopes ?? Array.Empty<string>())
            if (!scopes.Contains(s)) scopes.Add(s);
        return new[]
        {
            "auth", "login", "--hostname", Host, "--git-protocol", "https", "--web",
            "--scopes", string.Join(",", scopes),
        };
    }

    /// <summary>
    /// The arguments for granting permissions to the signed-in account (<c>gh auth refresh</c>, in the
    /// browser; needs a visible window like <see cref="LoginArguments"/>). With no names it asks for the
    /// everyday permissions; otherwise exactly the named ones (for example <c>admin:org</c> for Club setup).
    /// </summary>
    public static IReadOnlyList<string> RefreshArguments(params string[] scopes)
        => new[]
        {
            "auth", "refresh", "--hostname", Host,
            "--scopes", string.Join(",", scopes.Length > 0 ? scopes : GhScopes.Everyday),
        };

    /// <summary>
    /// Lists review requests of a repository ("owner/name"). Every filter is optional.
    /// <paramref name="state"/> is open, closed, merged or all.
    /// </summary>
    public IReadOnlyList<PullRequestInfo> ListPullRequests(
        string repo, string state = "open", string? head = null, string? baseBranch = null,
        string? author = null, int limit = 60)
    {
        var args = new List<string>
        {
            "pr", "list", "-R", repo, "--state", state, "--limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--json", "number,title,state,author,headRefName,isDraft,url",
        };
        if (head is not null) { args.Add("--head"); args.Add(head); }
        if (baseBranch is not null) { args.Add("--base"); args.Add(baseBranch); }
        if (author is not null) { args.Add("--author"); args.Add(author); }

        var r = _gh.Run(_workingDirectory, args);
        Must(r, "Listing review requests");
        return ParsePullRequests(r.Output);
    }

    /// <summary>The open review request for a branch, or null when there is none.</summary>
    public PullRequestInfo? FindOpenPullRequest(string repo, string head)
        => ListPullRequests(repo, "open", head: head, limit: 5).FirstOrDefault();

    /// <summary>
    /// Merged review requests from <paramref name="head"/> into <paramref name="baseBranch"/>, newest merge first
    /// (for "Undo release": the newest one is the release to reverse).
    /// </summary>
    public IReadOnlyList<MergedPullRequest> ListMergedPullRequests(string repo, string head, string baseBranch, int limit = 10)
    {
        var r = _gh.Run(_workingDirectory, new[]
        {
            "pr", "list", "-R", repo, "--head", head, "--base", baseBranch, "--state", "merged",
            "--limit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--json", "number,title,url,id,mergedAt",
        });
        Must(r, "Listing merged review requests");
        return ParseMergedPullRequests(r.Output);
    }

    /// <summary>
    /// Asks GitHub to open a review request that reverses a merged one (<c>revertPullRequest</c>). Nothing is
    /// merged, deleted or force-pushed. Returns the new request's address (empty if GitHub gave none);
    /// a refusal throws <see cref="GitException"/> or <see cref="InvalidOperationException"/> with GitHub's words.
    /// </summary>
    public string RevertPullRequest(string nodeId, string title, string body)
    {
        const string query =
            "mutation($id:ID!,$t:String!,$b:String!){revertPullRequest(input:{pullRequestId:$id,title:$t,body:$b}){revertPullRequest{number url}}}";
        var payload = JsonSerializer.Serialize(new { query, variables = new { id = nodeId, t = title, b = body } });
        return ParseRevertUrl(Api("POST", "graphql", payload));
    }

    /// <summary>
    /// Reads the address of the new request out of GitHub's answer to <see cref="RevertPullRequest"/>. GitHub
    /// answers a refused mutation with success plus an "errors" list: that becomes an exception carrying its message.
    /// </summary>
    public static string ParseRevertUrl(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return string.Empty;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return string.Empty;

        if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
            && data.TryGetProperty("revertPullRequest", out var outer) && outer.ValueKind == JsonValueKind.Object
            && outer.TryGetProperty("revertPullRequest", out var made) && made.ValueKind == JsonValueKind.Object)
            return Text(made, "url");

        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0)
        {
            var message = errors[0].ValueKind == JsonValueKind.Object ? Text(errors[0], "message") : string.Empty;
            throw new InvalidOperationException("GitHub did not open the undo request: " + (message.Length > 0 ? message : "unknown reason"));
        }
        return string.Empty;
    }

    /// <summary>
    /// Reads the JSON that <c>gh pr list --json number,title,url,id,mergedAt</c> prints, newest merge first
    /// (entries without a merge time come last).
    /// </summary>
    public static IReadOnlyList<MergedPullRequest> ParseMergedPullRequests(string? json)
    {
        var result = new List<MergedPullRequest>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var number = item.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var parsed)
                ? parsed : 0;
            DateTimeOffset? mergedAt = DateTimeOffset.TryParse(Text(item, "mergedAt"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var when) ? when : null;
            result.Add(new MergedPullRequest(number, Text(item, "title"), Text(item, "url"), Text(item, "id"), mergedAt));
        }
        return result.OrderByDescending(p => p.MergedAt ?? DateTimeOffset.MinValue).ToList();
    }

    /// <summary>
    /// Opens a review request from <paramref name="head"/> into <paramref name="baseBranch"/>. Returns its
    /// address (empty if gh did not print one). Nothing is merged.
    /// </summary>
    public string CreatePullRequest(string repo, string head, string baseBranch, string title, string body)
    {
        var r = RunWithBodyFile(body, bodyFile => new[]
        {
            "pr", "create", "-R", repo, "--head", head, "--base", baseBranch,
            "--title", title.Trim(), "--body-file", bodyFile,
        });
        Must(r, "Opening the review request");
        var match = Url.Match(r.Output);
        return match.Success ? match.Value : string.Empty;
    }

    /// <summary>
    /// Approves a review request ("this is good to join the shared version"). GitHub decides whether the
    /// approval counts: people cannot approve their own requests, and protected branches ask for the
    /// approvals the club rules require.
    /// </summary>
    public void ApprovePullRequest(string repo, int number)
        => Must(_gh.Run(_workingDirectory, new[] { "pr", "review", Number(number), "-R", repo, "--approve" }), "Approving");

    /// <summary>Asks for changes on a review request; <paramref name="note"/> says what to change and cannot be empty.</summary>
    public void RequestChanges(string repo, int number, string note)
    {
        RequireNote(note);
        var r = RunWithBodyFile(note, bodyFile => new[]
        {
            "pr", "review", Number(number), "-R", repo, "--request-changes", "--body-file", bodyFile,
        });
        Must(r, "Asking for changes");
    }

    /// <summary>The changes of a review request as unified diff text (no colours), for "Read the changes".</summary>
    public string GetPullRequestDiff(string repo, int number)
    {
        var r = _gh.Run(_workingDirectory, new[] { "pr", "diff", Number(number), "-R", repo, "--color", "never" });
        Must(r, "Reading the changes");
        return r.Output;
    }

    /// <summary>Adds a comment to a review request; <paramref name="note"/> cannot be empty.</summary>
    public void CommentOnPullRequest(string repo, int number, string note)
    {
        RequireNote(note);
        var r = RunWithBodyFile(note, bodyFile => new[]
        {
            "pr", "comment", Number(number), "-R", repo, "--body-file", bodyFile,
        });
        Must(r, "Commenting");
    }

    /// <summary>
    /// Calls any GitHub address through <c>gh api</c> (for example "orgs/club/teams"). A body, when given,
    /// is JSON and travels in a temporary file (<c>--input</c>), so no quoting problems. Returns what
    /// GitHub answered (may be empty); a refusal throws <see cref="GitException"/>.
    /// </summary>
    public string Api(string method, string endpoint, string? jsonBody = null)
    {
        var verb = method.ToUpperInvariant();
        var r = jsonBody is null
            ? _gh.Run(_workingDirectory, new[] { "api", "--method", verb, endpoint, "--hostname", Host })
            : RunWithBodyFile(jsonBody, file => new[] { "api", "--method", verb, endpoint, "--hostname", Host, "--input", file });
        Must(r, $"GitHub call {verb} {endpoint}");
        return r.Output;
    }

    /// <summary>
    /// Like <see cref="Api"/>, but a refusal or a missing thing ("does it exist?") gives null instead of
    /// an error: the Club-Try of the PowerShell app. A successful call with no answer gives an empty string.
    /// </summary>
    public string? TryApi(string method, string endpoint, string? jsonBody = null)
    {
        try { return Api(method, endpoint, jsonBody); }
        catch (GitException) { return null; }
    }

    /// <summary>
    /// Reads every page of a list address (members, teams, repositories ...) and returns the items.
    /// A refusal throws <see cref="GitException"/>.
    /// </summary>
    public IReadOnlyList<JsonElement> ApiList(string endpoint)
    {
        var r = _gh.Run(_workingDirectory, new[] { "api", "--paginate", "--slurp", endpoint, "--hostname", Host });
        Must(r, $"GitHub list {endpoint}");
        return ParseList(r.Output);
    }

    /// <summary>Like <see cref="ApiList"/>, but gives an empty list when GitHub refuses (Club-TryList).</summary>
    public IReadOnlyList<JsonElement> TryApiList(string endpoint)
    {
        try { return ApiList(endpoint); }
        catch (GitException) { return Array.Empty<JsonElement>(); }
    }

    /// <summary>
    /// Flattens what <c>gh api --paginate --slurp</c> prints (a list of pages, each a list of items) into
    /// one list of items. A plain list of items, or nothing at all, is understood too. The items stay valid
    /// after the document is gone.
    /// </summary>
    public static IReadOnlyList<JsonElement> ParseList(string? json)
    {
        var items = new List<JsonElement>();
        if (string.IsNullOrWhiteSpace(json)) return items;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return items;

        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Array)
                foreach (var item in entry.EnumerateArray()) items.Add(item.Clone());
            else
                items.Add(entry.Clone());
        }
        return items;
    }

    /// <summary>
    /// Reads the JSON that <c>gh pr list --json ...</c> prints. Missing fields become empty values;
    /// the author is the "login" inside gh's author object.
    /// </summary>
    public static IReadOnlyList<PullRequestInfo> ParsePullRequests(string? json)
    {
        var result = new List<PullRequestInfo>();
        if (string.IsNullOrWhiteSpace(json)) return result;

        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;

            var author = string.Empty;
            if (item.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.Object)
                author = Text(a, "login");

            var number = item.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var parsed)
                ? parsed : 0;
            var draft = item.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True;

            result.Add(new PullRequestInfo(
                number, Text(item, "title"), Text(item, "state"), author, Text(item, "headRefName"), draft, Text(item, "url")));
        }
        return result;
    }

    private GitResult Run(params string[] args) => _gh.Run(_workingDirectory, args);

    /// <summary>
    /// Writes <paramref name="body"/> to a temporary file (UTF-8, no byte order mark), runs gh with
    /// the arguments that name that file, and always deletes the file again. Long or odd text
    /// (quotes, line breaks) never has to travel on the command line.
    /// </summary>
    private GitResult RunWithBodyFile(string? body, Func<string, IEnumerable<string>> arguments)
    {
        var bodyFile = Path.Combine(Path.GetTempPath(), "gitdock-pr-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(bodyFile, body ?? string.Empty, new UTF8Encoding(false));
        try
        {
            return _gh.Run(_workingDirectory, arguments(bodyFile));
        }
        finally
        {
            try { File.Delete(bodyFile); } catch (IOException) { }
        }
    }

    private static string Number(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static void RequireNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            throw new ArgumentException("The note cannot be empty.", nameof(note));
    }

    private static string Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? string.Empty : string.Empty;

    private static void Must(GitResult result, string what)
    {
        if (!result.Succeeded) throw new GitException(what, result);
    }
}
