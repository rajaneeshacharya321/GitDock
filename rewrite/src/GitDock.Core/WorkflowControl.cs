using System.Text.Json;

namespace GitDock.Core;

/// <summary>One workflow file of a repository. <paramref name="State"/> is plain words ("on", "off").</summary>
public sealed record WorkflowInfo(long Id, string Name, string Path, string State, bool IsOn)
{
    /// <summary>One line for a list: name, file and whether it is on.</summary>
    public string Label => $"{Name}  ({Path})  [{State}]";
}

public sealed record WorkflowList(bool Ok, string Message, IReadOnlyList<WorkflowInfo> Workflows);

/// <summary>Start a workflow by hand, turn workflows on and off (ACT-04; ps:2505, 3111-3135).</summary>
public sealed class WorkflowControl(IToolRunner gh)
{
    public WorkflowList List(string repo)
    {
        var r = Gh("workflow", "list", "-R", repo, "--all", "--json", "id,name,path,state");
        if (!r.Succeeded) return new(false, "Could not read the workflows: " + r.Error.Trim(), []);
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            var list = doc.RootElement.EnumerateArray().Select(Read).ToList();
            return list.Count == 0
                ? new(false, "This repository has no workflows yet.", [])
                : new(true, $"{list.Count} workflows in {repo}.", list);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return new(false, "GitHub CLI gave an answer GitDock could not read.", []);
        }
    }

    /// <summary>The first problem with the form, or null when it can be sent.</summary>
    public static string? Check(string? refName, string? inputsText)
    {
        var name = (refName ?? "").Trim();
        if (name.Length == 0) return "Type the branch or tag to run on.";
        if (name.StartsWith('-') || name.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
            return "That branch or tag name is not valid.";
        foreach (var line in Lines(inputsText))
            if (line.Length > 0 && ParseInput(line) == null)
                return $"\"{line}\" must look like name=value.";
        return null;
    }

    /// <summary>"name=value" lines; empty lines are skipped. A line that is not name=value is skipped too (see <see cref="Check"/>).</summary>
    public static IReadOnlyList<string> ParseInputs(string? text)
        => Lines(text).Select(ParseInput).Where(x => x != null).Select(x => x!).ToList();

    /// <summary>Starts the workflow on a branch or tag. The file needs "workflow_dispatch" in its triggers.</summary>
    public RepoManageResult Run(string repo, long workflowId, string refName, string? inputsText)
    {
        var problem = Check(refName, inputsText);
        if (problem != null) return new(false, problem, false);
        var args = new List<string> { "workflow", "run", workflowId.ToString(), "-R", repo, "--ref", refName.Trim() };
        foreach (var input in ParseInputs(inputsText)) { args.Add("-f"); args.Add(input); }
        var r = Gh(args.ToArray());
        if (r.Succeeded) return new(true, "Workflow started.", false);
        var why = r.Error + " " + r.Output;
        return new(false, why.Contains("workflow_dispatch")
            ? "That workflow cannot be started by hand: its file has no \"workflow_dispatch\" trigger."
            : "Could not start the workflow: " + r.Error.Trim(), false);
    }

    public RepoManageResult SetEnabled(string repo, long workflowId, bool on)
    {
        var r = Gh("workflow", on ? "enable" : "disable", workflowId.ToString(), "-R", repo);
        return r.Succeeded
            ? new(true, on ? "Workflow turned on." : "Workflow turned off.", false)
            : new(false, "That did not work: " + r.Error.Trim(), false);
    }

    private GitResult Gh(params string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static IEnumerable<string> Lines(string? text)
        => (text ?? "").Split('\n').Select(l => l.Trim());

    private static string? ParseInput(string line)
    {
        var i = line.IndexOf('=');
        return i > 0 && !line[..i].Any(char.IsWhiteSpace) ? line : null;
    }

    private static WorkflowInfo Read(JsonElement e)
    {
        string Text(string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        var raw = Text("state");
        var on = raw == "active";
        return new(e.GetProperty("id").GetInt64(), Text("name"), Text("path"), on ? "on" : "off", on);
    }
}
