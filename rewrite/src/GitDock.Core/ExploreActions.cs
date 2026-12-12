using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What the Explore page looks through, in the order of the drop-down.</summary>
public enum ExploreKind
{
    Repositories,
    Code,
    Notifications,
}

/// <summary>One result. <paramref name="Full"/> is the repository the buttons act on.</summary>
public sealed record ExploreRow(string Full, string Name, string Detail, string Url);

public sealed record ExploreList(bool Ok, string Message, IReadOnlyList<ExploreRow> Rows);

/// <summary>
/// Searching GitHub and reading notifications (EXP-01/02; ps:379, 2475-2503). Fork, star, watch and clone
/// are in <see cref="RepoSocial"/> and <see cref="RepoActions"/>. Tests use a fake <see cref="IToolRunner"/>.
/// </summary>
public sealed class ExploreActions(IToolRunner gh)
{
    public static readonly IReadOnlyList<string> KindTexts = ["Repositories", "Code", "Notifications"];

    /// <summary>
    /// Splits a search into words, keeping "quoted phrases" together. GitHub CLI wants each word or
    /// qualifier as its own argument; one argument with spaces would be searched as a single phrase.
    /// </summary>
    public static IReadOnlyList<string> SplitQuery(string? text)
        => Regex.Matches(text ?? "", "(?:\"[^\"]*\"?|[^\\s\"])+")
            .Select(m => m.Value.Replace("\"", "")).Where(w => w.Length > 0).ToList();

    public ExploreList Search(ExploreKind kind, string? query)
    {
        if (kind == ExploreKind.Notifications)
            return Read(Run(["api", "notifications?per_page=50"]), "Could not read your notifications", ReadNotification);

        var words = SplitQuery(query);
        if (words.Count == 0) return new(false, "Type what to search for.", []);
        List<string> args = kind == ExploreKind.Code
            ? ["search", "code", "--limit", "30", "--json", "path,repository,url", "--"]
            : ["search", "repos", "--limit", "40", "--json", "fullName,description,stargazersCount,language,url", "--"];
        args.AddRange(words);
        return Read(Run([.. args]), "The search did not work", kind == ExploreKind.Code ? ReadCode : ReadRepo);
    }

    public RepoManageResult MarkAllRead()
    {
        var r = Run(["api", "--method", "PUT", "notifications", "-F", "read=true"]);
        return r.Succeeded
            ? new(true, "All notifications marked as read.", false)
            : new(false, "Could not mark them as read: " + r.Text, false);
    }

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static ExploreList Read(GitResult r, string failure, Func<JsonElement, ExploreRow> row)
    {
        if (!r.Succeeded) return new(false, failure + ": " + r.Text, []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var rows = doc.RootElement.EnumerateArray().Select(row).ToList();
            return new(true, rows.Count == 1 ? "1 result." : $"{rows.Count} results.", rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    private static JsonElement Child(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    private static string Text(JsonElement e, string name)
        => Child(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";

    private static ExploreRow ReadRepo(JsonElement e)
    {
        var full = Text(e, "fullName");
        var stars = Child(e, "stargazersCount") is { ValueKind: JsonValueKind.Number } n ? n.GetRawText() : "0";
        var parts = new[] { stars + " stars", Text(e, "language"), Text(e, "description") };
        return new(full, full, string.Join(" - ", parts.Where(p => p.Length > 0)), Text(e, "url"));
    }

    private static ExploreRow ReadCode(JsonElement e)
    {
        var full = Text(Child(e, "repository"), "nameWithOwner");
        return new(full, full, Text(e, "path"), Text(e, "url"));
    }

    private static ExploreRow ReadNotification(JsonElement e)
    {
        var full = Text(Child(e, "repository"), "full_name");
        var subject = Child(e, "subject");
        var url = "https://github.com/" + full;
        var item = Regex.Match(Text(subject, "url"), @"repos/([^/]+/[^/]+)/(issues|pulls)/(\d+)");
        if (item.Success)
            url = $"https://github.com/{item.Groups[1].Value}/{(item.Groups[2].Value == "pulls" ? "pull" : "issues")}/{item.Groups[3].Value}";
        var parts = new[] { Text(subject, "type"), Text(e, "reason").Replace('_', ' '), full };
        return new(full, Text(subject, "title"), string.Join(" - ", parts.Where(p => p.Length > 0)), url);
    }
}
