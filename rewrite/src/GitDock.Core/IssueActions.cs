using System.Text.Json;

namespace GitDock.Core;

/// <summary>Which list the Issues page shows.</summary>
public enum IssueKind
{
    Issue,
    PullRequest,
}

/// <summary>How a pull request is merged. The order matches the drop-down.</summary>
public enum MergeMethod
{
    Squash,
    Merge,
    Rebase,
}

/// <summary>One line of the issue or pull request list. <paramref name="Detail"/> is the labels (issue) or the branch (pull request).</summary>
public sealed record IssueRow(int Number, string Title, string State, string Author, string Detail)
{
    /// <summary>"#12  Title" for a list.</summary>
    public string Line => $"#{Number}  {Title}";

    /// <summary>"open - by alex - bug, ui" for the small line under the title.</summary>
    public string Info
    {
        get
        {
            var parts = new List<string> { State };
            if (Author.Length > 0) parts.Add("by " + Author);
            if (Detail.Length > 0) parts.Add(Detail);
            return string.Join(" - ", parts);
        }
    }
}

public sealed record IssueList(bool Ok, string Message, IReadOnlyList<IssueRow> Rows);

public sealed record IssueDiff(bool Ok, string Message, string Text);

/// <summary>
/// Issues and pull requests of a repository: the list (ISS-01; ps:329, 1724). Tests use a fake
/// <see cref="IToolRunner"/>.
/// </summary>
public sealed class IssueActions(IToolRunner gh, IToolRunner? git = null)
{
    /// <summary>The states the list can show, in the order of the drop-down.</summary>
    public static readonly IReadOnlyList<string> States = ["open", "closed", "all"];

    /// <summary>The state to ask GitHub for: one of <see cref="States"/>, "open" when the text is anything else.</summary>
    public static string CleanState(string? state)
    {
        var s = (state ?? "").Trim().ToLowerInvariant();
        return States.Contains(s) ? s : "open";
    }

    /// <summary>Reads up to 60 issues or pull requests in the given state.</summary>
    public IssueList List(string repo, IssueKind kind, string? state)
    {
        var st = CleanState(state);
        var isPr = kind == IssueKind.PullRequest;
        var what = isPr ? "pull requests" : "issues";
        var r = gh.Run(AppContext.BaseDirectory, isPr
            ? ["pr", "list", "-R", repo, "--state", st, "--limit", "60", "--json", "number,title,state,author,headRefName,isDraft"]
            : ["issue", "list", "-R", repo, "--state", st, "--limit", "60", "--json", "number,title,state,author,labels"]);
        if (!r.Succeeded) return new(false, $"Could not read the {what}: " + r.Text, []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var rows = doc.RootElement.EnumerateArray().Select(e => ReadRow(e, isPr)).ToList();
            return new(true, $"{repo}: {rows.Count} {(rows.Count == 1 ? (isPr ? "pull request" : "issue") : what)}.", rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    /// <summary>The web address of one item, or of the list when <paramref name="number"/> is null.</summary>
    public static string Link(string repo, IssueKind kind, int? number)
    {
        var list = kind == IssueKind.PullRequest ? "pulls" : "issues";
        var one = kind == IssueKind.PullRequest ? "pull" : "issues";
        return number is { } n ? $"https://github.com/{repo}/{one}/{n}" : $"https://github.com/{repo}/{list}";
    }

    /// <summary>Opens an issue (ISS-02). The description may be empty.</summary>
    public RepoManageResult CreateIssue(string repo, string title, string body)
    {
        if (title.Trim().Length == 0) return Fail("Type a title first.");
        var r = WithBody(body, file => gh.Run(AppContext.BaseDirectory,
            ["issue", "create", "-R", repo, "--title", title.Trim(), "--body-file", file]));
        return r.Succeeded ? new(true, "Issue created: " + LastLine(r.Output), false) : Fail("Could not create the issue: " + r.Text);
    }

    /// <summary>
    /// Opens a pull request from <paramref name="branch"/> into the project's default branch: pushes the branch first
    /// (<c>git push -u origin HEAD</c> in <paramref name="folder"/>), then asks GitHub. Refuses on the default branch.
    /// </summary>
    public RepoManageResult CreatePullRequest(string repo, string folder, string branch, string title, string body)
    {
        if (git is null) return Fail("Git is not available here.");
        if (branch.Trim().Length == 0 || branch.StartsWith('(')) return Fail("Switch to a branch first, then open a pull request.");
        if (title.Trim().Length == 0) return Fail("Type a title first.");
        var view = gh.Run(AppContext.BaseDirectory, ["repo", "view", repo, "--json", "defaultBranchRef", "--jq", ".defaultBranchRef.name"]);
        var baseBranch = view.Succeeded && view.Output.Trim().Length > 0 ? view.Output.Trim() : "main";
        if (branch == baseBranch)
            return Fail($"You are on {baseBranch}. Create or switch to another branch in History & Branches first, commit there, then open a pull request.");
        var push = git.Run(folder, ["push", "-u", "origin", "HEAD"], TimeSpan.FromMinutes(10));
        if (!push.Succeeded) return Fail("Could not push the branch: " + push.Text);
        var r = WithBody(body, file => gh.Run(AppContext.BaseDirectory,
            ["pr", "create", "-R", repo, "--head", branch, "--base", baseBranch, "--title", title.Trim(), "--body-file", file]));
        return r.Succeeded
            ? new(true, "Pull request created: " + LastLine(r.Output), false)
            : Fail("Could not create the pull request: " + r.Text);
    }

    /// <summary>Adds a comment to an issue or pull request.</summary>
    public RepoManageResult Comment(string repo, IssueKind kind, int number, string text)
    {
        if (text.Trim().Length == 0) return Fail("Type a comment first.");
        var r = WithBody(text, file => gh.Run(AppContext.BaseDirectory,
            [Word(kind), "comment", number.ToString(System.Globalization.CultureInfo.InvariantCulture), "-R", repo, "--body-file", file]));
        return r.Succeeded ? new(true, $"Comment added to #{number}.", false) : Fail("Could not add the comment: " + r.Text);
    }

    public RepoManageResult Close(string repo, IssueKind kind, int number) => Change(repo, kind, number, "close", "closed");

    public RepoManageResult Reopen(string repo, IssueKind kind, int number) => Change(repo, kind, number, "reopen", "reopened");

    private RepoManageResult Change(string repo, IssueKind kind, int number, string verb, string done)
    {
        var r = gh.Run(AppContext.BaseDirectory,
            [Word(kind), verb, number.ToString(System.Globalization.CultureInfo.InvariantCulture), "-R", repo]);
        return r.Succeeded ? new(true, $"#{number} {done}.", false) : Fail($"Could not {verb} #{number}: " + r.Text);
    }

    /// <summary>Merges a pull request (ISS-03). GitHub still applies the safety rules of the branch (approvals, checks).</summary>
    public RepoManageResult Merge(string repo, int number, MergeMethod method, bool deleteBranch)
    {
        var args = new List<string>
        {
            "pr", "merge", number.ToString(System.Globalization.CultureInfo.InvariantCulture), "-R", repo, MergeFlag(method),
        };
        if (deleteBranch) args.Add("--delete-branch");
        var r = gh.Run(AppContext.BaseDirectory, args);
        return r.Succeeded
            ? new(true, $"Pull request #{number} merged.", false)
            : Fail($"Could not merge #{number}: " + r.Text);
    }

    /// <summary>The <c>gh pr merge</c> option for a method.</summary>
    public static string MergeFlag(MergeMethod method) => method switch
    {
        MergeMethod.Merge => "--merge",
        MergeMethod.Rebase => "--rebase",
        _ => "--squash",
    };

    /// <summary>The drop-down texts for the merge methods, in <see cref="MergeMethod"/> order.</summary>
    public static readonly IReadOnlyList<string> MergeMethodTexts =
    [
        "Squash and merge (one tidy commit)",
        "Merge commit (keep every commit)",
        "Rebase and merge (straight line)",
    ];

    /// <summary>True for a row that can be merged now: a pull request that is open and not a draft.</summary>
    public static bool CanMerge(IssueKind kind, IssueRow? row) => kind == IssueKind.PullRequest && row is { State: "open" };

    /// <summary>The label names in a comma separated text: trimmed, empty ones and repeats left out.</summary>
    public static IReadOnlyList<string> ParseLabels(string? text)
        => (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Adds labels to an issue or pull request (ISS-04). The labels must already exist on GitHub.</summary>
    public RepoManageResult AddLabels(string repo, IssueKind kind, int number, string text)
    {
        var labels = ParseLabels(text);
        if (labels.Count == 0) return Fail("Type one or more labels first, separated by commas.");
        var r = gh.Run(AppContext.BaseDirectory,
            [Word(kind), "edit", Number(number), "-R", repo, "--add-label", string.Join(',', labels)]);
        return r.Succeeded
            ? new(true, $"Added to #{number}: {string.Join(", ", labels)}.", false)
            : Fail($"Could not add labels to #{number}: " + r.Text);
    }

    /// <summary>Puts the signed-in account on an issue or pull request.</summary>
    public RepoManageResult AssignToMe(string repo, IssueKind kind, int number)
    {
        var r = gh.Run(AppContext.BaseDirectory, [Word(kind), "edit", Number(number), "-R", repo, "--add-assignee", "@me"]);
        return r.Succeeded ? new(true, $"Assigned #{number} to you.", false) : Fail($"Could not assign #{number}: " + r.Text);
    }

    /// <summary>Approves a pull request. GitHub does not let people approve their own.</summary>
    public RepoManageResult Approve(string repo, int number)
    {
        var r = gh.Run(AppContext.BaseDirectory, ["pr", "review", Number(number), "-R", repo, "--approve"]);
        return r.Succeeded ? new(true, $"Approved #{number}.", false) : Fail($"Could not approve #{number}: " + r.Text);
    }

    /// <summary>Asks for changes on a pull request; the note cannot be empty.</summary>
    public RepoManageResult RequestChanges(string repo, int number, string note)
    {
        if (note.Trim().Length == 0) return Fail("Write what should be changed first.");
        var r = WithBody(note, file => gh.Run(AppContext.BaseDirectory,
            ["pr", "review", Number(number), "-R", repo, "--request-changes", "--body-file", file]));
        return r.Succeeded ? new(true, $"Asked for changes on #{number}.", false) : Fail($"Could not ask for changes on #{number}: " + r.Text);
    }

    /// <summary>The longest diff that is shown, in lines.</summary>
    public const int MaxDiffLines = 5000;

    /// <summary>The changes of a pull request as text without colours, cut after <see cref="MaxDiffLines"/> lines.</summary>
    public IssueDiff Diff(string repo, int number)
    {
        var r = gh.Run(AppContext.BaseDirectory, ["pr", "diff", Number(number), "-R", repo, "--color", "never"]);
        if (!r.Succeeded) return new(false, $"Could not read the changes of #{number}: " + r.Text, "");
        if (r.Output.Trim().Length == 0) return new(true, $"#{number} has no changes to show.", "");
        var lines = r.Output.Replace("\r\n", "\n").Split('\n');
        var text = string.Join('\n', lines.Take(MaxDiffLines));
        if (lines.Length > MaxDiffLines) text += "\n... cut here. Open the pull request on GitHub to see the rest.";
        return new(true, $"Read the changes of #{number}.", text);
    }

    /// <summary>Puts the changes of a pull request into the project folder (<c>gh pr checkout</c>).</summary>
    public RepoManageResult Checkout(string repo, int number, string folder)
    {
        var r = gh.Run(folder, ["pr", "checkout", Number(number), "-R", repo], TimeSpan.FromMinutes(10));
        return r.Succeeded
            ? new(true, $"Your project folder now has the changes of #{number}.", false)
            : Fail($"Could not check out #{number}: " + r.Text);
    }

    private static string Number(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Word(IssueKind kind) => kind == IssueKind.PullRequest ? "pr" : "issue";

    private static RepoManageResult Fail(string message) => new(false, message, false);

    private static string LastLine(string output)
        => output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    /// <summary>Writes the text to a temporary file for <c>--body-file</c>, runs <paramref name="run"/>, and removes the file.</summary>
    private static GitResult WithBody(string body, Func<string, GitResult> run)
    {
        var path = Path.Combine(Path.GetTempPath(), "gitdock-body-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, body.Replace("\r\n", "\n"), new System.Text.UTF8Encoding(false));
        try { return run(path); }
        finally
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static IssueRow ReadRow(JsonElement e, bool isPr)
    {
        string Text(JsonElement from, string n) => from.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        var number = e.TryGetProperty("number", out var n) && n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out var parsed) ? parsed : 0;
        var author = e.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.Object ? Text(a, "login") : "";
        var state = Text(e, "state").ToLowerInvariant();
        string detail;
        if (isPr)
        {
            if (e.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True) state = "draft";
            detail = Text(e, "headRefName");
        }
        else
        {
            var labels = e.TryGetProperty("labels", out var l) && l.ValueKind == JsonValueKind.Array
                ? l.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object).Select(x => Text(x, "name")).Where(x => x.Length > 0)
                : [];
            detail = string.Join(", ", labels);
        }
        return new(number, Text(e, "title"), state, author, detail);
    }
}
