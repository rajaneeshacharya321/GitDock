using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

public sealed record ReleaseRow(string Tag, string Title, string Published, string Kind)
{
    /// <summary>Plain-words summary of one row for a list.</summary>
    public string Line => string.IsNullOrWhiteSpace(Title) || Title == Tag ? Tag : $"{Tag} - {Title}";
}

public sealed record ReleaseList(bool Ok, string Message, IReadOnlyList<ReleaseRow> Releases);

/// <summary>What the "New release" form holds. <paramref name="Notes"/> may be empty.</summary>
public sealed record ReleaseForm(string Tag, string Title, string Notes, bool GenerateNotes, bool Draft, bool Prerelease);

public sealed record ReleaseDetails(bool Ok, string Message, string Title, string Notes, bool Draft, bool Prerelease);

/// <summary>Old "build-N" releases that a clean-up would remove.</summary>
public sealed record OldBuilds(bool Ok, string Message, IReadOnlyList<string> Tags);

public sealed record CleanResult(int Deleted, IReadOnlyList<string> Failures);

/// <summary>
/// The releases of a repository: list, new, edit, upload, download, delete, clean old builds, link
/// (REL-01..03; ps:1711, 2748-2793, 3155-3218). Tests use a fake <see cref="IToolRunner"/>.
/// </summary>
public sealed partial class ReleaseActions(IToolRunner gh)
{
    public ReleaseList List(string repo)
    {
        var r = Gh("release", "list", "-R", repo, "--limit", "60", "--json",
            "tagName,name,publishedAt,isDraft,isPrerelease");
        if (!r.Succeeded) return new(false, "Could not read the releases: " + r.Error.Trim(), []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var rows = doc.RootElement.EnumerateArray().Select(ReadRow).ToList();
            return new(true, $"{repo}: {rows.Count} releases.", rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    /// <summary>
    /// The version to suggest next: the highest "1.2.3" or "v1.2.3" among <paramref name="tags"/> with the last
    /// number raised by one (the prefix is kept). "v1.0.0" when there is none.
    /// </summary>
    public static string NextTag(IEnumerable<string> tags)
    {
        (int A, int B, int C, string Prefix)? best = null;
        foreach (var tag in tags)
        {
            var m = Version().Match(tag.Trim());
            if (!m.Success) continue;
            if (!int.TryParse(m.Groups[2].Value, out var a) || !int.TryParse(m.Groups[3].Value, out var b)
                || !int.TryParse(m.Groups[4].Value, out var c)) continue;
            if (best is null || (a, b, c).CompareTo((best.Value.A, best.Value.B, best.Value.C)) > 0)
                best = (a, b, c, m.Groups[1].Value);
        }
        return best is { } v ? $"{v.Prefix}{v.A}.{v.B}.{v.C + 1}" : "v1.0.0";
    }

    /// <summary>The first problem with a tag name, or null.</summary>
    public static string? CheckTag(string? tag)
    {
        var t = (tag ?? "").Trim();
        if (t.Length == 0) return "Enter a version tag.";
        if (t.StartsWith('-') || t.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return "That version tag is not valid. Use letters, numbers, dots and dashes, like v1.2.0.";
        return null;
    }

    /// <summary>Publishes a release. Every file in <paramref name="files"/> must exist.</summary>
    public RepoManageResult Create(string repo, ReleaseForm form, IReadOnlyList<string> files)
    {
        if (CheckTag(form.Tag) is { } bad) return Fail(bad);
        var missing = files.FirstOrDefault(f => !File.Exists(f));
        if (missing != null) return Fail("That file is not there any more: " + missing);
        var args = new List<string> { "release", "create", form.Tag.Trim() };
        args.AddRange(files);
        args.AddRange(["-R", repo]);
        if (form.Title.Trim().Length > 0) args.AddRange(["--title", form.Title.Trim()]);
        string? notesFile = null;
        try
        {
            if (form.Notes.Trim().Length > 0)
            {
                notesFile = WriteNotes(form.Notes);
                args.AddRange(["--notes-file", notesFile]);
            }
            else if (!form.GenerateNotes)
                args.AddRange(["--notes", " "]);
            if (form.GenerateNotes) args.Add("--generate-notes");
            if (form.Draft) args.Add("--draft");
            if (form.Prerelease) args.Add("--prerelease");
            var r = gh.Run(AppContext.BaseDirectory, args, TimeSpan.FromMinutes(20));
            return r.Succeeded
                ? new(true, $"Release {form.Tag.Trim()} published.", false)
                : Fail("Could not create the release: " + r.Text);
        }
        finally
        {
            DeleteQuietly(notesFile);
        }
    }

    public ReleaseDetails Details(string repo, string tag)
    {
        if (CheckTag(tag) is { } bad) return new(false, bad, "", "", false, false);
        var r = Gh("release", "view", tag, "-R", repo, "--json", "name,body,isDraft,isPrerelease");
        if (!r.Succeeded) return new(false, "Could not read the release: " + r.Error.Trim(), "", "", false, false);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var e = doc.RootElement;
            string Text(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            bool Flag(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
            return new(true, "Release read.", Text("name"), Text("body"), Flag("isDraft"), Flag("isPrerelease"));
        }
        catch (JsonException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", "", "", false, false);
        }
    }

    public RepoManageResult Edit(string repo, string tag, string title, string notes, bool draft, bool prerelease)
    {
        if (CheckTag(tag) is { } bad) return Fail(bad);
        string? notesFile = null;
        try
        {
            notesFile = WriteNotes(notes);
            var r = Gh("release", "edit", tag, "-R", repo, "--title", title, "--notes-file", notesFile,
                "--draft=" + (draft ? "true" : "false"), "--prerelease=" + (prerelease ? "true" : "false"));
            return r.Succeeded ? new(true, "Release updated.", false) : Fail("Could not edit the release: " + r.Text);
        }
        finally
        {
            DeleteQuietly(notesFile);
        }
    }

    /// <summary>Adds files to an existing release; a file with the same name is replaced.</summary>
    public RepoManageResult Upload(string repo, string tag, IReadOnlyList<string> files)
    {
        if (CheckTag(tag) is { } bad) return Fail(bad);
        if (files.Count == 0) return Fail("Pick at least one file.");
        var missing = files.FirstOrDefault(f => !File.Exists(f));
        if (missing != null) return Fail("That file is not there any more: " + missing);
        var args = new List<string> { "release", "upload", tag, "-R", repo, "--clobber" };
        args.AddRange(files);
        var r = gh.Run(AppContext.BaseDirectory, args, TimeSpan.FromMinutes(20));
        return r.Succeeded
            ? new(true, $"{files.Count} file(s) added to {tag}.", false)
            : Fail("Could not upload: " + r.Text);
    }

    /// <summary>A folder under <paramref name="root"/> that does not exist yet; nothing is ever overwritten.</summary>
    public static string FreeFolder(string root, string repo, string tag)
    {
        var first = Path.Combine(root, BuildSource.SafeName(repo.Split('/')[^1]), "release-" + BuildSource.SafeName(tag));
        var folder = first;
        for (var i = 2; Directory.Exists(folder) || File.Exists(folder); i++) folder = first + "-" + i;
        return folder;
    }

    public RepoActionResult Download(string repo, string tag, string folder)
    {
        if (CheckTag(tag) is { } bad) return new(false, bad);
        var r = gh.Run(AppContext.BaseDirectory, ["release", "download", tag, "-R", repo, "-D", folder, "--clobber"],
            TimeSpan.FromMinutes(20));
        return r.Succeeded
            ? new(true, "Saved to " + folder, folder)
            : new(false, "Could not download: " + r.Text);
    }

    public RepoManageResult Delete(string repo, string tag)
    {
        if (CheckTag(tag) is { } bad) return Fail(bad);
        var r = Gh("release", "delete", tag, "-R", repo, "--yes", "--cleanup-tag");
        return r.Succeeded ? new(true, $"Deleted release {tag}.", false) : Fail("Could not delete the release: " + r.Text);
    }

    /// <summary>The "build-N" releases except the newest <paramref name="keep"/>, newest first.</summary>
    public static IReadOnlyList<string> OldBuildTags(IEnumerable<string> tags, int keep)
        => tags.Select(t => (Tag: t, M: Build().Match(t)))
            .Where(x => x.M.Success && long.TryParse(x.M.Groups[1].Value, out _))
            .OrderByDescending(x => long.Parse(x.M.Groups[1].Value))
            .Skip(Math.Max(keep, 0))
            .Select(x => x.Tag)
            .ToList();

    /// <summary>Reads up to 300 releases and names the old build ones. Deletes nothing.</summary>
    public OldBuilds FindOldBuilds(string repo, int keep)
    {
        var r = Gh("release", "list", "-R", repo, "--limit", "300", "--json", "tagName");
        if (!r.Succeeded) return new(false, "Could not read the releases: " + r.Error.Trim(), []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var all = doc.RootElement.EnumerateArray()
                .Select(e => e.GetProperty("tagName").GetString() ?? "").ToList();
            var old = OldBuildTags(all, keep);
            var total = all.Count(t => Build().IsMatch(t));
            return old.Count == 0
                ? new(true, $"Only {total} build releases exist - nothing to delete.", [])
                : new(true, $"{old.Count} old build releases found.", old);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    /// <summary>Deletes each release and its tag; one that fails is listed and the rest go on.</summary>
    public CleanResult DeleteAll(string repo, IEnumerable<string> tags, Action<string>? step = null, CancellationToken ct = default)
    {
        var deleted = 0;
        var failures = new List<string>();
        foreach (var tag in tags)
        {
            ct.ThrowIfCancellationRequested();
            step?.Invoke(tag);
            var r = Delete(repo, tag);
            if (r.Ok) deleted++;
            else failures.Add($"{tag}: {r.Message}");
        }
        return new(deleted, failures);
    }

    public static string Link(string repo, string? tag)
        => string.IsNullOrWhiteSpace(tag)
            ? $"https://github.com/{repo}/releases"
            : $"https://github.com/{repo}/releases/tag/{Uri.EscapeDataString(tag)}";

    private GitResult Gh(params string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static RepoManageResult Fail(string message) => new(false, message, false);

    private static string WriteNotes(string notes)
    {
        var path = Path.Combine(Path.GetTempPath(), "gitdock-notes-" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(path, notes.Replace("\r\n", "\n"), new System.Text.UTF8Encoding(false));
        return path;
    }

    private static void DeleteQuietly(string? path)
    {
        if (path == null) return;
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static ReleaseRow ReadRow(JsonElement e)
    {
        string Text(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool Flag(string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        var kind = Flag("isDraft") ? "Draft" : Flag("isPrerelease") ? "Pre-release" : "Release";
        var published = DateTimeOffset.TryParse(Text("publishedAt"), out var at) && at.Year > 2000
            ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : "";
        return new(Text("tagName"), Text("name"), published, kind);
    }

    [GeneratedRegex(@"^(v?)(\d+)\.(\d+)\.(\d+)$")]
    private static partial Regex Version();

    [GeneratedRegex(@"^build-(\d+)$")]
    private static partial Regex Build();
}
