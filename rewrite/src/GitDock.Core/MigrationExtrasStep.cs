using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>Which of the smaller things to copy next to the code (the check boxes of the Migrate page).</summary>
public sealed record MigrationExtraOptions(
    bool Wiki = false, bool Labels = false, bool Variables = false, bool Collaborators = false, bool Pages = false);

/// <summary>
/// Second part of copying one repository (MIG-02): wiki, labels, Actions variables, collaborators and the
/// Pages setting, then "archived like the original". Ported from the matching blocks of Migrate-One in the
/// PowerShell app. Every method returns plain-words report lines and never stops the copy for a refusal that
/// the old app only noted. This CHANGES the new account; the old one is only read.
/// </summary>
public sealed class MigrationExtrasStep
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex RepoName = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);
    private static readonly Regex VariableName = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled);

    private readonly IToolRunner _gitSource;
    private readonly IToolRunner _gitDestination;
    private readonly GhClient _source;
    private readonly GhClient _destination;
    private readonly Func<string, string, string> _wikiUrl;

    /// <param name="gitSource">git signed in as the old account.</param>
    /// <param name="gitDestination">git signed in as the new account.</param>
    /// <param name="source">gh signed in as the old account (read only).</param>
    /// <param name="destination">gh signed in as the new account.</param>
    /// <param name="wikiUrl">(owner, name) to the address of the wiki; tests point it at local folders.</param>
    public MigrationExtrasStep(
        IToolRunner gitSource, IToolRunner gitDestination, GhClient source, GhClient destination,
        Func<string, string, string>? wikiUrl = null)
    {
        _gitSource = gitSource;
        _gitDestination = gitDestination;
        _source = source;
        _destination = destination;
        _wikiUrl = wikiUrl ?? ((owner, name) => $"https://github.com/{owner}/{name}.wiki.git");
    }

    /// <summary>Runs the chosen parts in the order of the old app: wiki, labels, variables, collaborators, Pages.</summary>
    /// <param name="workFolder">An empty temporary folder; the caller deletes it afterwards.</param>
    public IReadOnlyList<string> Run(
        MigrationRepo repo, string from, string to, string workFolder, MigrationExtraOptions options)
    {
        Check(repo, from, to);
        var notes = new List<string>();
        if (options.Wiki && repo.HasWiki) notes.AddRange(CopyWiki(repo, from, to, workFolder));
        if (options.Labels) notes.AddRange(CopyLabels(repo, from, to));
        if (options.Variables) notes.AddRange(CopyVariables(repo, from, to));
        if (options.Collaborators) notes.AddRange(CopyCollaborators(repo, from, to));
        if (options.Pages && repo.HasPages) notes.AddRange(CopyPages(repo, from, to));
        return notes;
    }

    /// <summary>The wiki is its own git repository; GitHub makes it only after the first page exists.</summary>
    public IReadOnlyList<string> CopyWiki(MigrationRepo repo, string from, string to, string workFolder)
    {
        Check(repo, from, to);
        var mirror = Path.Combine(workFolder, repo.Name + ".wiki.git");
        var cloned = _gitSource.Run(workFolder, new[] { "clone", "--mirror", _wikiUrl(from, repo.Name), mirror }, GitTimeout);
        if (!cloned.Succeeded) return new[] { "wiki: none to copy" };

        var pushed = _gitDestination.Run(mirror, new[] { "push", "--all", "--force", _wikiUrl(to, repo.Name) }, GitTimeout);
        return new[]
        {
            pushed.Succeeded
                ? "wiki: copied"
                : "wiki: NOT copied. GitHub only creates the wiki after its first page exists: create any page on the "
                  + "new repository's Wiki tab, then run this again with \"Overwrite\" for this repository.",
        };
    }

    /// <summary>Labels that already exist on the new repository are left as they are.</summary>
    public IReadOnlyList<string> CopyLabels(MigrationRepo repo, string from, string to)
    {
        Check(repo, from, to);
        try
        {
            var made = 0;
            foreach (var label in _source.ApiList($"repos/{from}/{repo.Name}/labels?per_page=100"))
            {
                var name = Text(label, "name");
                if (name.Length == 0) continue;
                var body = JsonSerializer.Serialize(new
                {
                    name,
                    color = Text(label, "color"),
                    description = Text(label, "description"),
                });
                if (_destination.TryApi("POST", $"repos/{to}/{repo.Name}/labels", body) is not null) made++;
            }
            return new[] { $"labels: {made} created" };
        }
        catch (GitException ex)
        {
            return new[] { "labels: " + ex.Message };
        }
    }

    /// <summary>Variables are copied; secrets cannot be read, so only their names go into the report.</summary>
    public IReadOnlyList<string> CopyVariables(MigrationRepo repo, string from, string to)
    {
        Check(repo, from, to);
        var notes = new List<string>();
        var variables = Inner(_source.TryApiList($"repos/{from}/{repo.Name}/actions/variables?per_page=30"), "variables");
        var copied = 0;
        foreach (var variable in variables)
        {
            var name = Text(variable, "name");
            if (!VariableName.IsMatch(name)) continue;
            var value = Text(variable, "value");
            var created = _destination.TryApi("POST", $"repos/{to}/{repo.Name}/actions/variables",
                JsonSerializer.Serialize(new { name, value }));
            created ??= _destination.TryApi("PATCH", $"repos/{to}/{repo.Name}/actions/variables/{name}",
                JsonSerializer.Serialize(new { name, value }));
            if (created is not null) copied++;
        }
        if (variables.Count > 0) notes.Add($"variables: {copied} of {variables.Count} copied");

        var secrets = Inner(_source.TryApiList($"repos/{from}/{repo.Name}/actions/secrets?per_page=30"), "secrets")
            .Select(s => Text(s, "name")).Where(n => n.Length > 0).ToList();
        if (secrets.Count > 0)
            notes.Add("SECRETS to re-enter by hand (GitHub never reveals secret values): " + string.Join(", ", secrets));
        return notes;
    }

    /// <summary>Direct collaborators get an invitation with the same role (the people are not asked beforehand).</summary>
    public IReadOnlyList<string> CopyCollaborators(MigrationRepo repo, string from, string to)
    {
        Check(repo, from, to);
        try
        {
            var invited = 0;
            foreach (var person in _source.ApiList($"repos/{from}/{repo.Name}/collaborators?affiliation=direct&per_page=100"))
            {
                var login = Text(person, "login");
                if (!ClubClient.IsValidLogin(login)) continue;
                if (string.Equals(login, from, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(login, to, StringComparison.OrdinalIgnoreCase)) continue;

                var body = JsonSerializer.Serialize(new { permission = Permission(Text(person, "role_name")) });
                if (_destination.TryApi("PUT", $"repos/{to}/{repo.Name}/collaborators/{login}", body) is not null) invited++;
            }
            return new[] { $"collaborators: {invited} invited" };
        }
        catch (GitException ex)
        {
            return new[] { "collaborators: " + ex.Message };
        }
    }

    /// <summary>The website setting: which branch and folder it is built from.</summary>
    public IReadOnlyList<string> CopyPages(MigrationRepo repo, string from, string to)
    {
        Check(repo, from, to);
        try
        {
            using var doc = JsonDocument.Parse(_source.Api("GET", $"repos/{from}/{repo.Name}/pages"));
            var branch = string.Empty;
            var path = string.Empty;
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("source", out var source)
                && source.ValueKind == JsonValueKind.Object)
            {
                branch = Text(source, "branch");
                path = Text(source, "path");
            }
            _destination.Api("POST", $"repos/{to}/{repo.Name}/pages",
                JsonSerializer.Serialize(new { source = new { branch, path } }));
            return new[] { "website (Pages): switched on" };
        }
        catch (Exception ex) when (ex is GitException or JsonException)
        {
            return new[] { $"website (Pages): not switched on ({ex.Message})" };
        }
    }

    /// <summary>Last step: the old repository was archived, so the new one is too (nothing can be added afterwards).</summary>
    public IReadOnlyList<string> Archive(MigrationRepo repo, string from, string to)
    {
        Check(repo, from, to);
        if (!repo.IsArchived) return Array.Empty<string>();
        return _destination.TryApi("PATCH", $"repos/{to}/{repo.Name}", JsonSerializer.Serialize(new { archived = true })) is null
            ? Array.Empty<string>()
            : new[] { "archived, like the original" };
    }

    /// <summary>gh's role name to the permission word of the invitation call; unknown roles get "push".</summary>
    public static string Permission(string? role) => role switch
    {
        "read" => "pull",
        "triage" => "triage",
        "maintain" => "maintain",
        "admin" => "admin",
        _ => "push",
    };

    private static string Text(JsonElement item, string property)
        => item.ValueKind == JsonValueKind.Object
            && item.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;

    /// <summary>Paged answers look like {"variables":[...]}: gives the items of every page together.</summary>
    private static List<JsonElement> Inner(IReadOnlyList<JsonElement> pages, string property)
    {
        var items = new List<JsonElement>();
        foreach (var page in pages)
        {
            if (page.ValueKind == JsonValueKind.Object
                && page.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array)
                items.AddRange(list.EnumerateArray());
        }
        return items;
    }

    private static void Check(MigrationRepo repo, string from, string to)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        if (!ClubClient.IsValidLogin(to)) throw new ArgumentException($"\"{to}\" is not a GitHub user name.", nameof(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Pick two different accounts.", nameof(to));
        if (!RepoName.IsMatch(repo.Name) || repo.Name is "." or "..")
            throw new ArgumentException($"\"{repo.Name}\" is not a repository name.", nameof(repo));
    }
}
