using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>One run of a workflow on GitHub.</summary>
public sealed record BuildRun(long Id, string HeadSha, string Status, string Conclusion, int Number);

/// <summary>How waiting for a build ended.</summary>
public enum BuildOutcome
{
    Succeeded,
    /// <summary>GitHub ran the build and it did not succeed; see the fail lines.</summary>
    Failed,
    /// <summary>No run appeared in time.</summary>
    NotStarted,
    /// <summary>The run did not finish in time; it may still be going on GitHub.</summary>
    TooLong,
}

public sealed record BuildResult(BuildOutcome Outcome, string Message, BuildRun? Run, IReadOnlyList<string> FailLines);

/// <summary>
/// Starting and waiting for GitHub Actions builds through gh (the build step of ps:1537-1583). Stopping
/// the wait through the token only stops watching; the run goes on at GitHub.
/// </summary>
public sealed class BuildRuns
{
    private static readonly TimeSpan StartLimit = TimeSpan.FromSeconds(150);
    private static readonly TimeSpan StartPoll = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan RunLimit = TimeSpan.FromMinutes(25);
    private static readonly TimeSpan RunPoll = TimeSpan.FromSeconds(6);

    private static readonly Regex LogPrefix = new(@"^[^\t]*\t[^\t]*\t\d{4}-\d\d-\d\dT[\d:.]+Z\s?", RegexOptions.Compiled);
    private static readonly Regex ErrorLine = new(
        @"##\[error\]|^error|\berror:|Traceback|ModuleNotFoundError|FAILED|^e: |No such file|not found",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly IToolRunner _gh;
    private readonly string _workingDirectory;
    private readonly Func<DateTime> _now;
    private readonly Action<TimeSpan, CancellationToken> _pause;

    /// <param name="now">The clock; tests pass their own.</param>
    /// <param name="pause">How to wait between questions; tests move their clock instead.</param>
    public BuildRuns(IToolRunner gh, string? workingDirectory = null,
        Func<DateTime>? now = null, Action<TimeSpan, CancellationToken>? pause = null)
    {
        _gh = gh;
        _workingDirectory = workingDirectory ?? Path.GetTempPath();
        _now = now ?? (() => DateTime.UtcNow);
        _pause = pause ?? ((time, token) => token.WaitHandle.WaitOne(time));
    }

    /// <summary>The newest runs of one workflow on one branch. Empty when there are none or gh cannot say.</summary>
    public IReadOnlyList<BuildRun> List(string repo, string workflow, string branch)
    {
        var r = Run("run", "list", "-R", repo, "--workflow", workflow, "--branch", branch,
            "--limit", "6", "--json", "databaseId,headSha,status,conclusion,number,event");
        var runs = new List<BuildRun>();
        if (!r.Succeeded || r.Output.Trim().Length == 0) return runs;
        try
        {
            using var json = JsonDocument.Parse(r.Output);
            foreach (var x in json.RootElement.EnumerateArray())
            {
                runs.Add(new BuildRun(
                    x.GetProperty("databaseId").GetInt64(),
                    Text(x, "headSha"), Text(x, "status"), Text(x, "conclusion"),
                    x.TryGetProperty("number", out var n) ? n.GetInt32() : 0));
            }
        }
        catch (JsonException)
        {
            runs.Clear();
        }
        return runs;
    }

    /// <summary>
    /// Asks GitHub to start the workflow by hand (used when nothing new was pushed). Returns the newest
    /// run id from before, so <see cref="Wait"/> can tell the new run apart.
    /// </summary>
    public long Trigger(string repo, string workflow, string branch)
    {
        var before = List(repo, workflow, branch).Select(x => x.Id).DefaultIfEmpty(0).Max();
        var r = Run("workflow", "run", workflow, "-R", repo, "--ref", branch);
        if (!r.Succeeded) throw new GitException("Starting the build", r);
        return before;
    }

    /// <summary>
    /// Waits for the build to start and to finish. After a push pass the pushed commit as
    /// <paramref name="sha"/>; after <see cref="Trigger"/> pass null and the id it returned.
    /// </summary>
    public BuildResult Wait(string repo, string workflow, string branch, string? sha, long afterId = 0,
        Action<string>? progress = null, CancellationToken token = default)
    {
        BuildRun? run = null;
        var deadline = _now() + StartLimit;
        progress?.Invoke("Waiting for GitHub to start the build...");
        while (run is null && _now() < deadline)
        {
            token.ThrowIfCancellationRequested();
            run = List(repo, workflow, branch)
                .FirstOrDefault(x => sha is null ? x.Id > afterId : x.HeadSha == sha);
            if (run is null) _pause(StartPoll, token);
        }
        if (run is null)
            return new(BuildOutcome.NotStarted,
                "GitHub did not start a build. Check the Actions tab (is the workflow set to run on push?).", null, []);

        var id = run.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var started = _now();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var (status, conclusion) = View(repo, id);
            if (status == "completed")
            {
                run = run with { Status = status, Conclusion = conclusion };
                if (conclusion == "success")
                    return new(BuildOutcome.Succeeded, $"Build #{run.Number} succeeded.", run, []);

                var log = Run("run", "view", id, "-R", repo, "--log-failed");
                return new(BuildOutcome.Failed, $"Build #{run.Number} failed on GitHub.", run,
                    FailLines(log.Output + "\n" + log.Error));
            }

            var elapsed = _now() - started;
            progress?.Invoke($"Building on GitHub... {(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}");
            if (elapsed > RunLimit)
                return new(BuildOutcome.TooLong, "The build is taking too long. Check the Actions tab on GitHub.", run, []);
            _pause(RunPoll, token);
        }
    }

    /// <summary>The lines of a failed log that say what went wrong (at most 30, no repeats).</summary>
    public static IReadOnlyList<string> FailLines(string log)
    {
        var lines = log.Split('\n').Select(l => LogPrefix.Replace(l, "").TrimEnd()).ToList();
        var found = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Contains("What went wrong", StringComparison.OrdinalIgnoreCase))
            {
                found.Add(lines[i]);
                found.AddRange(lines.Skip(i + 1).Take(6).Where(l => l.Trim().Length > 0));
            }
            else if (ErrorLine.IsMatch(lines[i]))
            {
                found.Add(lines[i]);
            }
        }
        return found.Distinct().Take(30).ToList();
    }

    private (string Status, string Conclusion) View(string repo, string id)
    {
        var r = Run("run", "view", id, "-R", repo, "--json", "status,conclusion");
        if (!r.Succeeded || r.Output.Trim().Length == 0) return ("", "");
        try
        {
            using var json = JsonDocument.Parse(r.Output);
            return (Text(json.RootElement, "status"), Text(json.RootElement, "conclusion"));
        }
        catch (JsonException)
        {
            return ("", "");
        }
    }

    private static string Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

    private GitResult Run(params string[] args) => _gh.Run(_workingDirectory, args);
}
