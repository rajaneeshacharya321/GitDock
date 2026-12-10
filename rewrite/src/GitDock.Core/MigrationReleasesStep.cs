using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Copies the releases of one repository with their files (MIG-02), oldest first. Ported from the releases
/// block of Migrate-One in the PowerShell app. GitHub gives a copied release today's date, so the original
/// date and author go into its description. This CHANGES the new account; the old one is only read.
/// </summary>
public sealed class MigrationReleasesStep
{
    private static readonly TimeSpan GhTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex RepoName = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);
    private static readonly Regex TagName = new(@"^(?!-)[^\s\x00-\x1F\x7F]+$", RegexOptions.Compiled);

    private readonly IToolRunner _ghSource;
    private readonly IToolRunner _ghDestination;
    private readonly GhClient _source;
    private readonly Action<TimeSpan> _pause;

    /// <param name="ghSource">gh signed in as the old account (read only).</param>
    /// <param name="ghDestination">gh signed in as the new account.</param>
    /// <param name="pause">Waits between two releases to stay gentle with GitHub; tests pass a no-op.</param>
    public MigrationReleasesStep(IToolRunner ghSource, IToolRunner ghDestination, Action<TimeSpan>? pause = null)
    {
        _ghSource = ghSource;
        _ghDestination = ghDestination;
        _source = new GhClient(ghSource);
        _pause = pause ?? Thread.Sleep;
    }

    /// <param name="workFolder">An empty temporary folder; the caller deletes it afterwards.</param>
    /// <returns>Plain-words report lines; a release GitHub refuses is noted and the others go on.</returns>
    public IReadOnlyList<string> Run(
        MigrationRepo repo, string from, string to, string workFolder, CancellationToken cancel = default)
    {
        Check(repo, from, to);
        List<JsonElement> releases;
        try
        {
            releases = _source.ApiList($"repos/{from}/{repo.Name}/releases?per_page=100")
                .OrderBy(r => Created(r))
                .ToList();
        }
        catch (GitException ex)
        {
            return new[] { "releases: " + ex.Message };
        }

        var notes = new List<string>();
        var done = 0;
        for (var index = 0; index < releases.Count; index++)
        {
            cancel.ThrowIfCancellationRequested();
            if (CopyOne(releases[index], repo, from, to, workFolder, index, notes)) done++;
            _pause(TimeSpan.FromSeconds(1));
        }

        notes.Add($"releases: {done} of {releases.Count} copied (GitHub shows today as their publish date; "
                  + "the original date is written in each description)");
        return notes;
    }

    /// <summary>The description of the copy: the old text, then where and when it first appeared.</summary>
    public static string Notes(JsonElement release)
    {
        var author = MigrationText.Child(release, "author") is { } a ? MigrationText.Text(a, "login") : string.Empty;
        var by = author.Length > 0 ? " by @" + author : string.Empty;
        var published = MigrationText.Iso(MigrationText.Text(release, "published_at"));
        return MigrationText.Neutralize(MigrationText.Text(release, "body"))
               + "\n\n---\n_Originally published " + published + by + " - copied by GitDock._";
    }

    private bool CopyOne(
        JsonElement release, MigrationRepo repo, string from, string to, string workFolder, int index, List<string> notes)
    {
        var tag = MigrationText.Text(release, "tag_name");
        if (!TagName.IsMatch(tag))
        {
            notes.Add($"release \"{tag}\": skipped, that is not a usable tag name");
            return false;
        }

        var title = MigrationText.Text(release, "name");
        if (title.Length == 0) title = tag;

        var notesFile = Path.Combine(workFolder, $"release_{repo.Name}_{index}.md");
        File.WriteAllText(notesFile, Notes(release), new UTF8Encoding(false));
        try
        {
            var create = new List<string>
            {
                "release", "create", tag, "--repo", $"{to}/{repo.Name}", "--title", title, "--notes-file", notesFile,
            };
            if (!string.IsNullOrEmpty(repo.DefaultBranch)) create.AddRange(new[] { "--target", repo.DefaultBranch });
            if (Flag(release, "draft")) create.Add("--draft");
            if (Flag(release, "prerelease")) create.Add("--prerelease");

            var made = _ghDestination.Run(workFolder, create, GhTimeout);
            if (!made.Succeeded)
            {
                notes.Add($"release {tag}: {made.Text}");
                return false;
            }
        }
        finally
        {
            TryDelete(notesFile, directory: false);
        }

        if (HasFiles(release)) CopyFiles(tag, repo, from, to, workFolder, index, notes);
        return true;
    }

    private void CopyFiles(string tag, MigrationRepo repo, string from, string to, string workFolder, int index, List<string> notes)
    {
        var folder = Path.Combine(workFolder, $"assets_{repo.Name}_{index}");
        Directory.CreateDirectory(folder);
        try
        {
            _ghSource.Run(workFolder,
                new[] { "release", "download", tag, "-R", $"{from}/{repo.Name}", "-D", folder, "-p", "*", "--clobber" }, GhTimeout);
            var files = Directory.GetFiles(folder);
            if (files.Length == 0) return;

            var upload = new List<string> { "release", "upload", tag, "-R", $"{to}/{repo.Name}", "--clobber" };
            upload.AddRange(files);
            var sent = _ghDestination.Run(workFolder, upload, GhTimeout);
            if (!sent.Succeeded) notes.Add($"release {tag}: files not uploaded: {sent.Text}");
        }
        finally
        {
            TryDelete(folder, directory: true);
        }
    }

    private static bool HasFiles(JsonElement release)
        => release.ValueKind == JsonValueKind.Object
           && release.TryGetProperty("assets", out var assets)
           && assets.ValueKind == JsonValueKind.Array
           && assets.GetArrayLength() > 0;

    private static bool Flag(JsonElement item, string property)
        => item.ValueKind == JsonValueKind.Object
           && item.TryGetProperty(property, out var value)
           && value.ValueKind == JsonValueKind.True;

    private static DateTimeOffset Created(JsonElement release)
        => DateTimeOffset.TryParse(MigrationText.Text(release, "created_at"), out var when) ? when : DateTimeOffset.MinValue;

    private static void TryDelete(string path, bool directory)
    {
        try
        {
            if (directory) Directory.Delete(path, true);
            else File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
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
