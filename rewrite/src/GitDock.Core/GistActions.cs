using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>One gist of the signed-in account.</summary>
public sealed record GistRow(string Id, string Description, int Files, bool Public, string Updated, string Url, string FirstFile)
{
    /// <summary>The description, or the first file name when there is none.</summary>
    public string Line => Description.Length > 0 ? Description : FirstFile;

    /// <summary>"Secret - 2 files - updated 2026-12-01".</summary>
    public string Info
    {
        get
        {
            var parts = new List<string> { Public ? "Public" : "Secret", Files == 1 ? "1 file" : $"{Files} files" };
            if (Updated.Length > 0) parts.Add("updated " + Updated);
            return string.Join(" - ", parts);
        }
    }
}

public sealed record GistList(bool Ok, string Message, IReadOnlyList<GistRow> Rows);

/// <summary>
/// Gists: small snippets or notes on GitHub (GIST-01; ps:361, 2423, 3341-3380). Writes change real GitHub
/// state. Tests use a fake <see cref="IToolRunner"/>.
/// </summary>
public sealed class GistActions(IToolRunner gh)
{
    /// <summary>Gist ids are letters and digits, so nothing typed can act as an option or a path.</summary>
    public static bool IsValidId(string? id) => id is not null && Regex.IsMatch(id, @"^[A-Za-z0-9]{1,64}\z");

    /// <summary>A plain file name: no folders, not "." or "..", not starting with "-".</summary>
    public static bool IsValidFileName(string? name)
        => name is { Length: > 0 and <= 255 } && name is not ("." or "..") && !name.StartsWith('-')
           && name.IndexOfAny(['/', '\\']) < 0 && !name.Any(char.IsControl);

    public GistList List()
    {
        var r = Run(["api", "gists?per_page=100", "--paginate", "--slurp"]);
        if (!r.Succeeded) return new(false, "Could not read your gists: " + r.Text, []);
        try
        {
            var rows = Parse(r.Output);
            return new(true, rows.Count == 1 ? "1 gist." : $"{rows.Count} gists.", rows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    /// <summary>Reads the answer of the list call: one array, or one array per page (<c>--slurp</c>).</summary>
    public static IReadOnlyList<GistRow> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var rows = new List<GistRow>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Array) rows.AddRange(item.EnumerateArray().Select(ReadRow));
            else rows.Add(ReadRow(item));
        }
        return rows;
    }

    /// <summary>Makes a gist with one file. Secret means only people with the link find it.</summary>
    public RepoManageResult Create(string? description, string? fileName, string? content, bool isPublic)
    {
        var name = (fileName ?? "").Trim();
        if (name.Length == 0 || string.IsNullOrWhiteSpace(content)) return Fail("A gist needs a file name and some content.");
        if (!IsValidFileName(name)) return Fail("Use a plain file name such as notes.txt, without folders.");
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["description"] = (description ?? "").Trim(),
            ["public"] = isPublic,
            ["files"] = new Dictionary<string, object> { [name] = new { content = content.Replace("\r\n", "\n") } },
        });
        var r = Send("POST", "gists", body);
        if (!r.Succeeded) return Fail("Could not create the gist: " + r.Text);
        var url = "";
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            url = Text(doc.RootElement, "html_url");
        }
        catch (JsonException) { }
        return Done(url.Length > 0 ? "Gist created: " + url : "Gist created.");
    }

    public RepoManageResult SetDescription(string id, string? description)
    {
        if (!IsValidId(id)) return Fail("That gist id is not valid.");
        var r = Send("PATCH", "gists/" + id, JsonSerializer.Serialize(new { description = (description ?? "").Trim() }));
        return r.Succeeded ? Done("Description saved.") : Fail("Could not save the description: " + r.Text);
    }

    public RepoManageResult Delete(string id)
    {
        if (!IsValidId(id)) return Fail("That gist id is not valid.");
        var r = Run(["api", "--method", "DELETE", "gists/" + id]);
        return r.Succeeded ? Done("Gist deleted.") : Fail("Could not delete the gist: " + r.Text);
    }

    /// <summary>Downloads a gist into a new folder named after it inside <paramref name="parent"/>.</summary>
    public RepoManageResult Clone(string id, string parent)
    {
        if (!IsValidId(id)) return Fail("That gist id is not valid.");
        var dest = Path.Combine(parent, id);
        if (Directory.Exists(dest) || File.Exists(dest)) return Fail("There is already something called " + id + " in that folder.");
        var r = gh.Run(AppContext.BaseDirectory, ["gist", "clone", id, dest], TimeSpan.FromMinutes(10));
        return r.Succeeded ? Done("Gist saved to " + dest) : Fail("Could not clone the gist: " + r.Text);
    }

    /// <summary>A JSON file keeps every name and line exact (no flag syntax involved).</summary>
    private GitResult Send(string method, string endpoint, string json)
    {
        var file = Path.Combine(Path.GetTempPath(), "gitdock-gist-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(file, json, new System.Text.UTF8Encoding(false));
            return Run(["api", "--method", method, endpoint, "--input", file]);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static RepoManageResult Done(string message) => new(true, message, false);

    private static RepoManageResult Fail(string message) => new(false, message, false);

    private static string Text(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    private static GistRow ReadRow(JsonElement e)
    {
        var names = e.TryGetProperty("files", out var f) && f.ValueKind == JsonValueKind.Object
            ? f.EnumerateObject().Select(p => p.Name).ToList()
            : [];
        var isPublic = e.TryGetProperty("public", out var p) && p.ValueKind == JsonValueKind.True;
        var updated = Text(e, "updated_at");
        return new(Text(e, "id"), Text(e, "description"), names.Count, isPublic,
            updated.Length >= 10 ? updated[..10] : updated, Text(e, "html_url"), names.FirstOrDefault() ?? "");
    }
}
