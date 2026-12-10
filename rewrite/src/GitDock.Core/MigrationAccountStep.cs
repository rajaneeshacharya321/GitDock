using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>Which account-level things to copy (the "stars and following" and "gists" check boxes of the Migrate page).</summary>
public sealed record MigrationAccountOptions(bool Stars = false, bool Gists = false);

/// <summary>
/// Copies what belongs to the whole account rather than to one repository (MIG-02): the starred repositories,
/// the followed users and the gists. Ported from the account-level blocks of Invoke-Migration in the PowerShell
/// app. The caller runs it once per migration, after the repositories. This CHANGES the new account; the old
/// one is only read. ("Make everything private" is a repository setting: see <see cref="MigrationCodeStep"/>.)
/// </summary>
public sealed class MigrationAccountStep
{
    private static readonly Regex FullName = new("^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$", RegexOptions.Compiled);
    private static readonly Regex GistId = new("^[A-Za-z0-9]+$", RegexOptions.Compiled);

    private readonly GhClient _source;
    private readonly GhClient _destination;
    private readonly Action<TimeSpan> _pause;

    /// <param name="source">gh signed in as the old account (read only).</param>
    /// <param name="destination">gh signed in as the new account.</param>
    /// <param name="pause">Waits between two gists to stay gentle with GitHub; tests pass a no-op.</param>
    public MigrationAccountStep(GhClient source, GhClient destination, Action<TimeSpan>? pause = null)
    {
        _source = source;
        _destination = destination;
        _pause = pause ?? Thread.Sleep;
    }

    /// <summary>
    /// Copies stars and followed users (when <see cref="MigrationAccountOptions.Stars"/>) and gists (when
    /// <see cref="MigrationAccountOptions.Gists"/>), in that order.
    /// </summary>
    /// <param name="alreadyCopiedGists">
    /// Ids of gists copied in an earlier run; they are skipped, so a second run makes no duplicates. The
    /// caller keeps this list (Core touches no files).
    /// </param>
    /// <param name="gistCopied">Called with the old id of each gist right after its copy was made, so the caller can save it.</param>
    /// <returns>
    /// Plain-words report lines. A refusal while reading a list ends that part with one line carrying the
    /// reason; one star, user or gist that GitHub refuses does not stop the others.
    /// </returns>
    public IReadOnlyList<string> Run(
        string from,
        string to,
        MigrationAccountOptions options,
        IReadOnlySet<string>? alreadyCopiedGists = null,
        Action<string>? gistCopied = null,
        CancellationToken cancel = default)
    {
        Check(from, to);
        var notes = new List<string>();
        if (options.Stars) CopyStarsAndFollowing(notes, cancel);
        if (options.Gists) CopyGists(notes, alreadyCopiedGists ?? new HashSet<string>(), gistCopied, cancel);
        return notes;
    }

    /// <summary>The files of a gist as GitHub wants them for a new gist; throws when a file was cut short.</summary>
    public static Dictionary<string, object> GistFiles(JsonElement gist)
    {
        var files = new Dictionary<string, object>();
        if (gist.ValueKind != JsonValueKind.Object
            || !gist.TryGetProperty("files", out var old)
            || old.ValueKind != JsonValueKind.Object)
            return files;

        foreach (var file in old.EnumerateObject())
        {
            if (file.Value.ValueKind == JsonValueKind.Object
                && file.Value.TryGetProperty("truncated", out var cut)
                && cut.ValueKind == JsonValueKind.True)
                throw new JsonException($"the file \"{file.Name}\" is too large to copy through GitHub's gist address");
            files[file.Name] = new { content = MigrationText.Text(file.Value, "content") };
        }

        return files;
    }

    private void CopyStarsAndFollowing(List<string> notes, CancellationToken cancel)
    {
        try
        {
            var stars = 0;
            foreach (var star in _source.ApiList("user/starred?per_page=100"))
            {
                cancel.ThrowIfCancellationRequested();
                var name = MigrationText.Text(star, "full_name");
                if (!FullName.IsMatch(name) || name.Split('/').Any(part => part is "." or "..")) continue;
                if (_destination.TryApi("PUT", $"user/starred/{name}") is not null) stars++;
            }
            notes.Add($"starred repositories: {stars}");

            var followed = 0;
            foreach (var user in _source.ApiList("user/following?per_page=100"))
            {
                cancel.ThrowIfCancellationRequested();
                var login = MigrationText.Text(user, "login");
                if (!ClubClient.IsValidLogin(login)) continue;
                if (_destination.TryApi("PUT", $"user/following/{login}") is not null) followed++;
            }
            notes.Add($"followed users: {followed}");
        }
        catch (GitException ex)
        {
            notes.Add("stars / following: " + ex.Message);
        }
    }

    private void CopyGists(List<string> notes, IReadOnlySet<string> done, Action<string>? copied, CancellationToken cancel)
    {
        try
        {
            var count = 0;
            foreach (var listed in _source.ApiList("gists?per_page=100"))
            {
                cancel.ThrowIfCancellationRequested();
                var id = MigrationText.Text(listed, "id");
                if (!GistId.IsMatch(id) || done.Contains(id)) continue;
                try
                {
                    using var full = JsonDocument.Parse(_source.Api("GET", $"gists/{id}"));
                    var gist = full.RootElement;
                    var isPublic = gist.ValueKind == JsonValueKind.Object
                                   && gist.TryGetProperty("public", out var flag)
                                   && flag.ValueKind == JsonValueKind.True;
                    _destination.Api("POST", "gists", JsonSerializer.Serialize(new
                    {
                        description = MigrationText.Text(gist, "description"),
                        @public = isPublic,
                        files = GistFiles(gist),
                    }));
                    copied?.Invoke(id);
                    count++;
                }
                catch (Exception ex) when (ex is GitException or JsonException)
                {
                    notes.Add($"gist {id}: {ex.Message}");
                }
                _pause(TimeSpan.FromSeconds(1));
            }
            notes.Add($"gists copied: {count} (their edit history is not kept; gists copied in an earlier run are skipped)");
        }
        catch (GitException ex)
        {
            notes.Add("gists: " + ex.Message);
        }
    }

    private static void Check(string from, string to)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        if (!ClubClient.IsValidLogin(to)) throw new ArgumentException($"\"{to}\" is not a GitHub user name.", nameof(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Pick two different accounts.", nameof(to));
    }
}
