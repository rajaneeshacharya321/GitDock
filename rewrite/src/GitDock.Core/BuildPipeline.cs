using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>The steps the Build page shows (the PowerShell bar has "Tools" before these; the host checks tools first, BUILD-09).</summary>
public enum BuildStep { Prepare = 1, Send = 2, Build = 3, Download = 4 }

/// <summary>What a step is doing, for the step bar.</summary>
public enum StepState { Running, Done, Skipped, Failed }

/// <summary>Everything the Build card holds, as one request (Do-Build, ps:1428).</summary>
/// <param name="Source">A project folder or a .zip file.</param>
/// <param name="Repo">"name" or "owner/name", as typed.</param>
/// <param name="Message">The commit message; empty gives "Update yyyy-MM-dd HH:mm".</param>
/// <param name="Upload">Commit and push. A build always uploads, whatever this says.</param>
/// <param name="Build">Build on GitHub (ignored for <see cref="BuildType.CommitOnly"/>).</param>
/// <param name="PullFirst">Replay the new commits on top of GitHub's copy before pushing.</param>
/// <param name="Starter">Add README and LICENSE when missing (only when uploading).</param>
/// <param name="OpenWhenDone">Fill <see cref="BuildPipelineResult.Open"/> with what to show at the end.</param>
/// <param name="AppName">Android app name; also names the APK file. Empty = leave as is.</param>
/// <param name="Logo">Path of a picture for the Android launcher icon; empty = leave as is.</param>
/// <param name="PreCommand">A command to run in the project before it is saved; empty = none.</param>
/// <param name="WorkflowOptions">What a new Android workflow is written from (its <c>Repo</c> is filled in by the pipeline).</param>
/// <param name="Login">The signed-in GitHub account (needed when uploading).</param>
/// <param name="UserId">Its numeric id (for the private commit e-mail).</param>
public sealed record BuildPlan(
    string Source,
    string Repo,
    bool IsPrivate,
    string Message,
    BuildType Type,
    string Workflow,
    bool Upload,
    bool Build,
    bool PullFirst,
    bool Starter,
    bool OpenWhenDone,
    string AppName,
    string Logo,
    bool CropLogo,
    string PreCommand,
    AndroidWorkflowOptions WorkflowOptions,
    string Login,
    long UserId);

/// <summary>Where the pipeline reports to. Only <see cref="Log"/> is required.</summary>
/// <param name="Log">One log line.</param>
/// <param name="Step">A step started, ended, was skipped or failed.</param>
/// <param name="State">The short status line ("Building on GitHub... 01:30").</param>
public sealed record BuildReport(Action<string> Log, Action<BuildStep, StepState>? Step = null, Action<string>? State = null);

/// <summary>How a build run ended. Cancelling is not a result: it throws <see cref="OperationCanceledException"/>.</summary>
/// <param name="Ok">False when a step failed; <paramref name="Message"/> says why (it was logged too).</param>
/// <param name="Repo">The repository actually used ("owner/name") once linked, else what was typed.</param>
/// <param name="Type">The build type actually used; it switches to an existing workflow when the project has no Android one.</param>
/// <param name="Workflow">The workflow file actually used.</param>
/// <param name="Folder">The folder the work happened in.</param>
/// <param name="Artifacts">What was downloaded; null when no build ran.</param>
/// <param name="Open">What to show when done and <see cref="BuildPlan.OpenWhenDone"/> was set: a folder, an APK file or an https address. Null otherwise.</param>
/// <param name="FailedStep">The step that failed, when not Ok and the failure belongs to one.</param>
public sealed record BuildPipelineResult(
    bool Ok,
    string Message,
    string Repo,
    BuildType Type,
    string Workflow,
    string Folder,
    ArtifactResult? Artifacts,
    string? Open,
    BuildStep? FailedStep);

/// <summary>
/// The whole "Commit &amp; Build" run in order: prepare the project, commit and push, build on GitHub, download
/// the result (Do-Build, ps:1428-1636). It only wires the Core pieces together; each piece has its own tests.
/// Everything that touches a program goes through the runners passed in, so tests use fakes for <c>gh</c>.
/// Stopping through the token throws <see cref="OperationCanceledException"/>, as does refusing the secrets
/// question; a build already started on GitHub then keeps running there.
/// </summary>
public sealed class BuildPipeline
{
    private static readonly Regex WorkflowName = new(@"^[\w.-]+\.ya?ml\z", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly GitRunner _git;
    private readonly IToolRunner _gh;
    private readonly IToolRunner _shell;
    private readonly BuildRuns _runs;
    private readonly BuildArtifacts _artifacts;
    private readonly string _workRoot;
    private readonly Func<DateTime> _now;

    /// <param name="shell">Runs the person's own command (<see cref="PreCommand.CreateShell"/>).</param>
    /// <param name="runs">Watches the build; tests pass one with a fake clock.</param>
    /// <param name="artifacts">Files the downloaded result.</param>
    /// <param name="workRoot">Where a ZIP's working copy lives (a folder named after the repository is made under it).</param>
    /// <param name="now">The local clock for the default commit message.</param>
    public BuildPipeline(GitRunner git, IToolRunner gh, IToolRunner shell, BuildRuns runs, BuildArtifacts artifacts,
        string workRoot, Func<DateTime>? now = null)
    {
        _git = git;
        _gh = gh;
        _shell = shell;
        _runs = runs;
        _artifacts = artifacts;
        _workRoot = workRoot;
        _now = now ?? (() => DateTime.Now);
    }

    /// <summary>The default commit message.</summary>
    public static string DefaultMessage(DateTime now) => "Update " + now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The first problem with the request that can be seen without touching anything, or null (ps:1433-1446).</summary>
    public static string? Check(BuildPlan plan)
    {
        var source = (plan.Source ?? "").Trim();
        if (source.Length == 0) return "Choose the project folder or ZIP first.";
        var isZip = BuildSource.IsZipPath(source);
        if (isZip)
        {
            if (Directory.Exists(source)) return "That ZIP path is a folder.";
            if (!File.Exists(source)) return "Not found: " + source;
        }
        else
        {
            if (File.Exists(source)) return "The source must be a folder or a .zip file.";
            if (!Directory.Exists(source)) return "Not found: " + source;
        }
        if (!string.IsNullOrWhiteSpace(plan.Logo) && !File.Exists(plan.Logo)) return "The logo image was not found.";
        if (!RepoLink.IsValidRepoText(plan.Repo))
            return "Repository must look like my-project or owner/my-project (letters, numbers, dot, dash, underscore).";
        if (plan.Type != BuildType.CommitOnly && !WorkflowName.IsMatch((plan.Workflow ?? "").Trim()))
            return "Workflow file must look like build.yml.";
        var uploads = plan.Upload || (plan.Build && plan.Type != BuildType.CommitOnly);
        if (uploads && string.IsNullOrWhiteSpace(plan.Login)) return "Please sign in to GitHub first.";
        return null;
    }

    /// <param name="confirmSecrets">Asked with the paths that look like secrets; false stops and cancels.</param>
    public BuildPipelineResult Run(BuildPlan plan, Func<IReadOnlyList<string>, bool> confirmSecrets, BuildReport report,
        CancellationToken token = default)
    {
        var type = plan.Type;
        var workflow = string.IsNullOrWhiteSpace(plan.Workflow) ? AndroidWorkflow.DefaultFileName : plan.Workflow.Trim();
        var repoText = (plan.Repo ?? "").Trim();
        var source = (plan.Source ?? "").Trim();

        BuildPipelineResult Fail(string message, string folder, BuildStep? step, string? repo = null)
        {
            report.Log("ERROR: " + message);
            if (step is { } s) report.Step?.Invoke(s, StepState.Failed);
            report.State?.Invoke("Something went wrong. See the log.");
            return new(false, message, repo ?? repoText, type, workflow, folder, null, null, step);
        }

        var problem = Check(plan);
        if (problem is not null) return Fail(problem, source, null);

        var build = plan.Build && type != BuildType.CommitOnly;
        var upload = plan.Upload || build;
        var dir = BuildSource.WorkFolder(source, repoText, _workRoot);
        var full = repoText;
        BuildStep? current = null; // the step running now, so an unexpected error marks the right one

        try
        {
            // ---- 1: prepare ----
            token.ThrowIfCancellationRequested();
            report.Step?.Invoke(BuildStep.Prepare, StepState.Running);
            current = BuildStep.Prepare;
            report.State?.Invoke("Preparing project...");

            if (upload)
            {
                var link = new RepoLink(_git, _gh).Ensure(dir, repoText, plan.Login, plan.UserId, plan.IsPrivate);
                foreach (var line in link.Lines) report.Log(line);
                if (!link.Ok) return Fail(link.Message, dir, BuildStep.Prepare);
                full = link.Repo;
            }
            token.ThrowIfCancellationRequested();

            if (BuildSource.IsZipPath(source))
            {
                Directory.CreateDirectory(dir);
                var mirror = ZipMirror.Apply(source, dir);
                foreach (var line in mirror.Lines) report.Log(line);
                if (!mirror.Ok) return Fail(mirror.Message, dir, BuildStep.Prepare, full);
            }
            token.ThrowIfCancellationRequested();

            var failure = ApplyAndroid(plan, dir, report);
            if (failure is not null) return Fail(failure, dir, BuildStep.Prepare, full);

            if (!string.IsNullOrWhiteSpace(plan.PreCommand))
            {
                token.ThrowIfCancellationRequested();
                report.Log("Running: " + plan.PreCommand.Trim());
                var pre = new PreCommand(_shell).Run(plan.PreCommand, dir);
                foreach (var line in pre.Lines) report.Log("   " + line);
                if (!pre.Ok) return Fail(pre.Message, dir, BuildStep.Prepare, full);
            }
            token.ThrowIfCancellationRequested();

            if (GitIgnoreTemplates.EnsureExists(dir) is { } kind) report.Log(GitIgnoreTemplates.CreatedMessage(kind));

            if (plan.Starter && upload)
            {
                var made = StarterFiles.Ensure(dir, StarterFiles.ProjectName(full, null), plan.Login);
                if (StarterFiles.AddedMessage(made) is { } added) report.Log(added);
            }

            if (type != BuildType.CommitOnly)
            {
                var options = (plan.WorkflowOptions ?? new AndroidWorkflowOptions()) with { Repo = full };
                var wf = AndroidWorkflow.Prepare(dir, type, workflow, options);
                if (!wf.Ok) return Fail(wf.Message ?? "No workflow to run.", dir, BuildStep.Prepare, full);
                if (wf.Message is not null) report.Log(wf.Message);
                type = wf.Type;
                workflow = wf.FileName;
            }
            report.Step?.Invoke(BuildStep.Prepare, StepState.Done);

            if (!upload)
            {
                report.Step?.Invoke(BuildStep.Send, StepState.Skipped);
                report.Step?.Invoke(BuildStep.Build, StepState.Skipped);
                report.Step?.Invoke(BuildStep.Download, StepState.Skipped);
                report.Log("Project prepared at: " + dir);
                report.State?.Invoke("Project prepared (nothing uploaded).");
                return Done("Project prepared (nothing uploaded).", null, plan.OpenWhenDone ? dir : null);
            }

            // ---- 2: commit and push ----
            token.ThrowIfCancellationRequested();
            report.Step?.Invoke(BuildStep.Send, StepState.Running);
            current = BuildStep.Send;
            report.State?.Invoke("Committing...");

            var repo = new GitRepo(_git, dir);
            var actions = new GitActions(_git, repo);
            actions.StageAll();
            var staged = actions.StagedPaths();

            var big = SendChecks.TooBig(dir, staged);
            if (big.Count > 0)
            {
                actions.Unstage();
                return Fail($"These files are over GitHub's 100 MB limit: {string.Join(", ", big)}. " +
                            "Add them to .gitignore (or remove them) and try again.", dir, BuildStep.Send, full);
            }
            var secrets = SendChecks.Secrets(staged);
            if (secrets.Count > 0 && !confirmSecrets(secrets.Take(8).ToList()))
            {
                actions.Unstage();
                throw new OperationCanceledException("Cancelled");
            }

            var branch = repo.CurrentBranch();
            if (branch is null)
                return Fail("You are not on a branch. Switch to one in History first.", dir, BuildStep.Send, full);

            var message = (plan.Message ?? "").Trim();
            if (message.Length == 0) message = DefaultMessage(_now());
            if (actions.CommitStaged(message) is not null)
                report.Log("Committed: " + message.Split('\n')[0].TrimEnd('\r'));
            else
                report.Log("No file changes since the last commit.");
            if (!repo.HasCommits()) return Fail("Nothing to commit - the project is empty.", dir, BuildStep.Send, full);

            token.ThrowIfCancellationRequested();
            if (plan.PullFirst)
            {
                var pull = actions.PullRebase(branch);
                if (!pull.Ok) return Fail(pull.Message, dir, BuildStep.Send, full);
                report.Log(pull.Message);
            }

            report.State?.Invoke("Uploading to GitHub...");
            var newPush = actions.Push(branch);
            var sha = repo.HeadCommit();
            report.Log(newPush ? $"Pushed to {full} ({branch})." : "GitHub already has everything.");

            long beforeId = 0;
            if (build && !newPush) beforeId = _runs.Trigger(full, workflow, branch);
            report.Step?.Invoke(BuildStep.Send, StepState.Done);

            if (!build)
            {
                report.Step?.Invoke(BuildStep.Build, StepState.Skipped);
                report.Step?.Invoke(BuildStep.Download, StepState.Skipped);
                report.State?.Invoke("Uploaded.");
                report.Log("Done. (No build requested.)");
                return Done("Uploaded.", null, plan.OpenWhenDone ? "https://github.com/" + full : null);
            }

            // ---- 3: build ----
            report.Step?.Invoke(BuildStep.Build, StepState.Running);
            current = BuildStep.Build;
            report.State?.Invoke("Waiting for GitHub to start the build...");
            var built = _runs.Wait(full, workflow, branch, newPush ? sha : null, beforeId,
                text => report.State?.Invoke(text), token);
            if (built.Outcome != BuildOutcome.Succeeded)
            {
                if (built.Outcome == BuildOutcome.Failed)
                {
                    report.Log("The build FAILED. Key lines from GitHub:");
                    foreach (var line in built.FailLines) report.Log("   " + line.Trim());
                    return Fail("Build failed on GitHub. The key lines are in the log above.", dir, BuildStep.Build, full);
                }
                return Fail(built.Message, dir, BuildStep.Build, full);
            }
            report.Log(built.Message);
            report.Step?.Invoke(BuildStep.Build, StepState.Done);

            // ---- 4: download ----
            token.ThrowIfCancellationRequested();
            report.Step?.Invoke(BuildStep.Download, StepState.Running);
            current = BuildStep.Download;
            report.State?.Invoke("Downloading result...");
            var result = _artifacts.Download(full, built.Run!, plan.AppName ?? "", requireApk: type == BuildType.AndroidApk);
            foreach (var line in result.Message.Split('\n', StringSplitOptions.RemoveEmptyEntries)) report.Log(line);
            if (!result.Ok) return Fail(result.Message, dir, BuildStep.Download, full);

            report.Step?.Invoke(BuildStep.Download, StepState.Done);
            report.State?.Invoke("Done.");
            var open = !plan.OpenWhenDone ? null : result.Show ?? $"https://github.com/{full}/actions";
            return Done("Done.", result, open);
        }
        catch (OperationCanceledException)
        {
            report.Log("Cancelled.");
            report.State?.Invoke("Cancelled.");
            throw;
        }
        catch (Exception e) when (e is GitException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return Fail(e.Message, dir, current, full);
        }

        BuildPipelineResult Done(string message, ArtifactResult? artifacts, string? open)
            => new(true, message, full, type, workflow, dir, artifacts, open, null);
    }

    /// <summary>The app name and logo (Apply-Android, ps:1172). Returns a reason when the logo cannot be used, else null.</summary>
    private static string? ApplyAndroid(BuildPlan plan, string dir, BuildReport report)
    {
        var wantName = !string.IsNullOrWhiteSpace(plan.AppName);
        var wantLogo = !string.IsNullOrWhiteSpace(plan.Logo);
        if (!wantName && !wantLogo) return null;
        if (AndroidApp.FindMain(dir) is null)
        {
            report.Log("No Android app module found - app name / logo skipped.");
            return null;
        }
        if (wantName)
        {
            var name = AndroidApp.SetName(dir, plan.AppName.Trim());
            report.Log(name.Message);
            if (name.Note is not null) report.Log("Note: " + name.Note);
        }
        if (wantLogo)
        {
            var icons = LogoIcons.Apply(dir, plan.Logo, plan.CropLogo);
            if (!icons.Ok) return icons.Message;
            report.Log(icons.Message);
            if (icons.Note is not null) report.Log("Note: " + icons.Note);
        }
        return null;
    }
}
