using System.Text.Json;

namespace GitDock.Core;

/// <summary>Which list the Issues page shows.</summary>
public enum IssueKind
{
    Issue,
    PullRequest,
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

/// <summary>
/// Issues and pull requests of a repository: the list (ISS-01; ps:329, 1724). Tests use a fake
/// <see cref="IToolRunner"/>.
/// </summary>
public sealed class IssueActions(IToolRunner gh)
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
