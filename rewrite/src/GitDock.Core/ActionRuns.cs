using System.Text.Json;

namespace GitDock.Core;

public sealed record ActionRun(long Id, long Number, string Workflow, string Title, string Branch, string Result, string Started);

public sealed record ActionRunList(bool Ok, string Message, IReadOnlyList<ActionRun> Runs);

/// <summary>The workflow runs of a repository (ACT-01, ACT-02; ps:1698, 2701).</summary>
public sealed class ActionRuns(IToolRunner gh)
{
    public ActionRunList List(string repo)
    {
        var r = Gh("run", "list", "-R", repo, "--limit", "30", "--json",
            "databaseId,displayTitle,status,conclusion,workflowName,headBranch,createdAt,number");
        if (!r.Succeeded) return new(false, "Could not read the runs: " + r.Error.Trim(), []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var runs = doc.RootElement.EnumerateArray().Select(Read).ToList();
            return new(true, $"{runs.Count} runs for {repo}.", runs);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    public RepoManageResult Rerun(string repo, long id) => Act("rerun", repo, id, "Started run again.");
    public RepoManageResult Cancel(string repo, long id) => Act("cancel", repo, id, "Asked GitHub to cancel the run.");
    public RepoManageResult Delete(string repo, long id) => Act("delete", repo, id, "Run deleted.");

    private RepoManageResult Act(string verb, string repo, long id, string done)
    {
        var r = Gh("run", verb, id.ToString(), "-R", repo);
        return r.Succeeded ? new(true, done, false) : new(false, "That did not work: " + r.Error.Trim(), false);
    }

    private GitResult Gh(params string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static ActionRun Read(JsonElement e)
    {
        string Text(string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        var result = Text("status") == "completed" ? Text("conclusion") : Text("status");
        var started = DateTimeOffset.TryParse(Text("createdAt"), out var at) ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "";
        return new(e.GetProperty("databaseId").GetInt64(), e.GetProperty("number").GetInt64(),
            Text("workflowName"), Text("displayTitle"), Text("headBranch"), result.Replace('_', ' '), started);
    }
}
