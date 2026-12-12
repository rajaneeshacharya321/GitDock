using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What the editable settings of a repository hold now.</summary>
public sealed record RepoDetails(string Description, string Website, IReadOnlyList<string> Topics);

/// <summary>Result of reading a repository's settings; <paramref name="Details"/> is set when <paramref name="Ok"/>.</summary>
public sealed record RepoDetailsResult(bool Ok, string Message, RepoDetails? Details = null);

/// <summary>
/// Description, website, topics, default branch and transfer (REPO-05; ps: btnRpDesc and the
/// "Change default branch" / "Transfer ownership" menu items). Writes change real GitHub state.
/// </summary>
public sealed class RepoSettings(IToolRunner gh)
{
    public const int MaxTopics = 20;

    /// <summary>Topics as GitHub wants them: lowercase letters, numbers and dashes, at most 50 characters.</summary>
    public static bool IsValidTopic(string topic) => Regex.IsMatch(topic, @"^[a-z0-9][a-z0-9-]{0,49}\z");

    /// <summary>Splits "a, b  c" into lowercase, distinct topics. Invalid ones are dropped into <paramref name="invalid"/>.</summary>
    public static IReadOnlyList<string> ParseTopics(string? text, out IReadOnlyList<string> invalid)
    {
        var good = new List<string>();
        var bad = new List<string>();
        foreach (var raw in Regex.Split(text ?? "", @"[,\s]+"))
        {
            if (raw.Length == 0) continue;
            var topic = raw.ToLowerInvariant();
            if (!IsValidTopic(topic)) { if (!bad.Contains(topic)) bad.Add(topic); }
            else if (!good.Contains(topic)) good.Add(topic);
        }
        invalid = bad;
        return good;
    }

    /// <summary>A branch name that is safe to hand to GitHub: no spaces, not starting with "-", no "..".</summary>
    public static bool IsValidBranch(string? name)
        => name is { Length: > 0 } && !name.StartsWith('-') && !name.Contains("..")
           && !name.EndsWith('/') && !name.EndsWith(".lock", StringComparison.Ordinal)
           && Regex.IsMatch(name, @"^[A-Za-z0-9._/-]+\z");

    public RepoDetailsResult Read(string full)
    {
        if (!RepoManage.IsValidFullName(full)) return new(false, "That repository name is not valid.");
        var r = Run(["repo", "view", full, "--json", "description,homepageUrl,repositoryTopics"]);
        if (!r.Succeeded) return new(false, "Could not read the repository: " + Reason(r));
        try
        {
            return new(true, "Read " + full + ".", ParseDetails(r.Output));
        }
        catch (JsonException)
        {
            return new(false, "GitHub sent an answer that could not be read.");
        }
    }

    public static RepoDetails ParseDetails(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string Text(string key) => root.TryGetProperty(key, out var p) && p.ValueKind == JsonValueKind.String
            ? p.GetString() ?? ""
            : "";
        var topics = new List<string>();
        if (root.TryGetProperty("repositoryTopics", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                // gh prints {"name": ...} or {"topic": {"name": ...}} depending on its version.
                var name = item.TryGetProperty("name", out var n) ? n.GetString()
                    : item.TryGetProperty("topic", out var t) && t.TryGetProperty("name", out var tn) ? tn.GetString()
                    : null;
                if (!string.IsNullOrEmpty(name)) topics.Add(name);
            }
        }
        return new RepoDetails(Text("description"), Text("homepageUrl"), topics);
    }

    public RepoManageResult Save(string full, string? description, string? website, string? topicsText)
    {
        if (!RepoManage.IsValidFullName(full)) return new(false, "That repository name is not valid.");
        var topics = ParseTopics(topicsText, out var invalid);
        if (invalid.Count > 0)
            return new(false, "Topics use lowercase letters, numbers and dashes only. Check: " + string.Join(", ", invalid));
        if (topics.Count > MaxTopics)
            return new(false, $"GitHub allows at most {MaxTopics} topics.");

        var edit = Run(["repo", "edit", full, "--description", (description ?? "").Trim(), "--homepage", (website ?? "").Trim()]);
        if (!edit.Succeeded) return new(false, "Could not save the description: " + Reason(edit));

        // A JSON file keeps the empty list and every name exact (no flag syntax involved).
        var file = Path.Combine(Path.GetTempPath(), "gitdock-topics-" + Guid.NewGuid().ToString("N") + ".json");
        GitResult put;
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(new { names = topics }));
            put = Run(["api", "--method", "PUT", "repos/" + full + "/topics", "--input", file]);
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
        return put.Succeeded
            ? new(true, "Saved the settings of " + full + ".")
            : new(false, "Saved the description, but not the topics: " + Reason(put));
    }

    public RepoManageResult SetDefaultBranch(string full, string? branch)
    {
        if (!RepoManage.IsValidFullName(full)) return new(false, "That repository name is not valid.");
        branch = (branch ?? "").Trim();
        if (!IsValidBranch(branch)) return new(false, "That is not a valid branch name.");
        var r = Run(["api", "--method", "PATCH", "repos/" + full, "-f", "default_branch=" + branch]);
        return r.Succeeded
            ? new(true, "Default branch of " + full + " is now " + branch + ".")
            : new(false, "Could not change the default branch (does it exist?): " + Reason(r));
    }

    /// <summary>Level 3: <paramref name="typedName"/> must be the full name of the repository being given away.</summary>
    public RepoManageResult Transfer(string full, string? newOwner, string? typedName)
    {
        if (!RepoManage.IsValidFullName(full)) return new(false, "That repository name is not valid.");
        newOwner = (newOwner ?? "").Trim();
        if (!RepoActions.IsValidName(newOwner)) return new(false, "That is not a valid GitHub user or organization name.");
        if (!RepoManage.DeleteConfirmed(full, typedName))
            return new(false, "The name did not match - nothing was transferred.");
        var r = Run(["api", "--method", "POST", "repos/" + full + "/transfer", "-f", "new_owner=" + newOwner]);
        return r.Succeeded
            ? new(true, "Transfer of " + full + " to " + newOwner + " requested. They have to accept it.")
            : new(false, "Could not transfer it: " + Reason(r));
    }

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static string Reason(GitResult r)
        => (string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error).Trim();
}
