using System.Text.Json;

namespace GitDock.Core;

/// <summary>The repositories of the signed-in account or one of its organizations (REPO-01). Read-only.</summary>
public static class RepoList
{
    /// <summary>The organizations the account belongs to, by name.</summary>
    public static IReadOnlyList<string> Organizations(GhClient gh)
        => OrganizationNames(gh.ApiList("user/orgs?per_page=100"));

    public static IReadOnlyList<string> OrganizationNames(IEnumerable<JsonElement> items)
        => items
            .Select(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("login", out var l) ? l.GetString() : null)
            .OfType<string>()
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Every repository of <paramref name="owner"/>, forks and archived ones included, sorted by name.</summary>
    public static IReadOnlyList<MigrationRepo> Load(GhClient gh, string me, string owner)
        => string.Equals(me, owner, StringComparison.OrdinalIgnoreCase)
            ? MigrationSource.Load(gh, me, includeForks: true, includeArchived: true)
            : MigrationSource.Select(gh.ApiList($"orgs/{owner}/repos?per_page=100"), owner, true, true);

    /// <summary>The small line under a name: "private, 3.2 MB, updated 2026-12-12".</summary>
    public static string Details(MigrationRepo repo)
    {
        var text = MigrationSource.Describe(repo);
        return repo.PushedAt is { } when
            ? text + ", updated " + when.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
            : text;
    }
}
