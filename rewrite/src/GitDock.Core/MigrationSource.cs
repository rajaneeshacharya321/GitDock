using System.Text.Json;

namespace GitDock.Core;

/// <summary>One repository that can be copied to another account (MIG-01).</summary>
public sealed record MigrationRepo(
    string Name, bool IsPrivate, bool IsFork, bool IsArchived, long SizeKb, DateTimeOffset? PushedAt)
{
    public string? Description { get; init; }
    public string? Homepage { get; init; }
    public string? DefaultBranch { get; init; }
    public bool HasIssues { get; init; } = true;
    public bool HasWiki { get; init; } = true;
    public bool HasPages { get; init; }
    public IReadOnlyList<string> Topics { get; init; } = Array.Empty<string>();
}

/// <summary>
/// The repositories of the account to copy from. Ported from Get-SrcRepos and the "Load repositories"
/// button of the PowerShell app. Read-only.
/// </summary>
public static class MigrationSource
{
    private const string Endpoint = "user/repos?affiliation=owner&per_page=100&sort=created&direction=asc";

    /// <param name="asSource">A client signed in as <paramref name="login"/> (see <see cref="GhClient.CreateRunnerAs"/>).</param>
    public static IReadOnlyList<MigrationRepo> Load(GhClient asSource, string login, bool includeForks, bool includeArchived)
        => Select(asSource.ApiList(Endpoint), login, includeForks, includeArchived);

    /// <summary>Keeps what <paramref name="login"/> owns, applies the two filters and sorts by name.</summary>
    public static IReadOnlyList<MigrationRepo> Select(
        IEnumerable<JsonElement> items, string login, bool includeForks, bool includeArchived)
        => items
            .Where(i => i.ValueKind == JsonValueKind.Object
                && i.TryGetProperty("owner", out var o) && o.ValueKind == JsonValueKind.Object
                && o.TryGetProperty("login", out var l)
                && string.Equals(l.GetString(), login, StringComparison.OrdinalIgnoreCase))
            .Select(Read)
            .Where(r => (includeForks || !r.IsFork) && (includeArchived || !r.IsArchived))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>One plain-words line for the list: "private, fork, archived, 3.2 MB".</summary>
    public static string Describe(MigrationRepo repo)
    {
        var parts = new List<string> { repo.IsPrivate ? "private" : "public" };
        if (repo.IsFork) parts.Add("fork");
        if (repo.IsArchived) parts.Add("archived");
        parts.Add(FormatSize(repo.SizeKb));
        return string.Join(", ", parts);
    }

    private static string FormatSize(long kb)
        => kb < 1024
            ? $"{Math.Max(kb, 0)} KB"
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{kb / 1024.0:0.#} MB");

    private static MigrationRepo Read(JsonElement item)
    {
        bool Flag(string name) => item.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

        var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
        var size = item.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0;
        DateTimeOffset? pushed = item.TryGetProperty("pushed_at", out var d) && d.ValueKind == JsonValueKind.String
            && d.TryGetDateTimeOffset(out var when) ? when : null;

        string? Text(string key) => item.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString()
            : null;
        var topics = item.TryGetProperty("topics", out var t) && t.ValueKind == JsonValueKind.Array
            ? t.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList()
            : new List<string>();

        return new MigrationRepo(name, Flag("private"), Flag("fork"), Flag("archived"), size, pushed)
        {
            Description = Text("description"),
            Homepage = Text("homepage"),
            DefaultBranch = Text("default_branch"),
            HasIssues = Flag("has_issues"),
            HasWiki = Flag("has_wiki"),
            HasPages = Flag("has_pages"),
            Topics = topics,
        };
    }
}
