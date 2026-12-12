using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>
/// The whole Commit &amp; Build run, with real git in temp folders and a fake <c>gh</c>. GitHub's address for
/// "me/app" is rewritten (git's pushInsteadOf) to a bare repository in the temp folder, so pushes really happen.
/// </summary>
public class BuildPipelineTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 1, 2, 3, 4, 0);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-pipe-" + Guid.NewGuid().ToString("N"));
    private readonly string _remote;
    private readonly string _project;
    private readonly string _outputs;
    private readonly GitRunner _git;
    private DateTime _clock = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private long _latestRun = 5;
    private string _conclusion = "success";
    private string _failLog = "";

    public BuildPipelineTests()
    {
        Directory.CreateDirectory(_root);
        _remote = Path.Combine(_root, "remote.git");
        _project = Path.Combine(_root, "app");
        _outputs = Path.Combine(_root, "builds");
        Directory.CreateDirectory(_project);
        File.WriteAllText(Path.Combine(_project, "hello.txt"), "hello");

        var config = Path.Combine(_root, "gitconfig");
        // pushInsteadOf, not insteadOf: "git remote get-url" expands insteadOf, and the project must keep looking GitHub-linked.
        File.WriteAllText(config, $"[url \"{_remote.Replace('\\', '/')}\"]\n\tpushInsteadOf = https://github.com/me/app.git\n");
        _git = new GitRunner("git", new Dictionary<string, string>
        {
            ["GIT_CONFIG_GLOBAL"] = config,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        });
        Assert.True(_git.Run(_root, "init", "--bare", _remote).Succeeded);
        Assert.True(_git.Run(_root, "--git-dir", _remote, "symbolic-ref", "HEAD", "refs/heads/main").Succeeded);
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class Recorder
    {
        public List<string> Logs { get; } = new();
        public List<(BuildStep Step, StepState State)> Steps { get; } = new();
        public BuildReport Report => new(Logs.Add, (s, st) => Steps.Add((s, st)));
        public bool Has(BuildStep step, StepState state) => Steps.Contains((step, state));
    }

    private string ProjectHead() => _git.Run(_project, "rev-parse", "HEAD").Output.Trim();

    private FakeToolRunner Gh() => new(args =>
    {
        if (args[0] == "workflow") { _latestRun++; return FakeToolRunner.Ok(); }
        if (args[0] == "repo") return FakeToolRunner.Ok();
        if (args[0] == "run" && args[1] == "list")
            return FakeToolRunner.Ok($$"""[{"databaseId":{{_latestRun}},"headSha":"{{ProjectHead()}}","status":"queued","conclusion":"","number":7}]""");
        if (args[0] == "run" && args[1] == "view")
            return args.Contains("--log-failed")
                ? FakeToolRunner.Ok(_failLog)
                : FakeToolRunner.Ok($$"""{"status":"completed","conclusion":"{{_conclusion}}"}""");
        if (args[0] == "run" && args[1] == "download")
        {
            var folder = args[args.ToList().IndexOf("-D") + 1];
            Directory.CreateDirectory(Path.Combine(folder, "app-apk"));
            File.WriteAllBytes(Path.Combine(folder, "app-apk", "app-debug.apk"), new byte[2048]);
            return FakeToolRunner.Ok();
        }
        return FakeToolRunner.Ok();
    });

    private BuildPipeline Pipeline(FakeToolRunner gh, FakeToolRunner? shell = null)
        => new(_git, gh, shell ?? new FakeToolRunner(_ => FakeToolRunner.Ok()),
            new BuildRuns(gh, null, () => _clock, (wait, _) => _clock += wait),
            new BuildArtifacts(gh, _outputs, () => Now),
            Path.Combine(_root, "work"), () => Now);

    private BuildPlan Plan(Func<BuildPlan, BuildPlan>? change = null)
    {
        var plan = new BuildPlan(
            Source: _project, Repo: "app", IsPrivate: true, Message: "", Type: BuildType.CommitOnly,
            Workflow: "build.yml", Upload: true, Build: false, PullFirst: false, Starter: false, OpenWhenDone: true,
            AppName: "", Logo: "", CropLogo: false, PreCommand: "",
            WorkflowOptions: new AndroidWorkflowOptions(), Login: "me", UserId: 42);
        return change?.Invoke(plan) ?? plan;
    }

    private string RemoteLog() => _git.Run(_root, "--git-dir", _remote, "log", "main", "--format=%s").Output.Trim();

    // ---- Check ----

    [Fact]
    public void Check_names_the_first_problem_before_anything_is_touched()
    {
        Assert.Equal("Choose the project folder or ZIP first.", BuildPipeline.Check(Plan(p => p with { Source = " " })));
        Assert.StartsWith("Not found:", BuildPipeline.Check(Plan(p => p with { Source = Path.Combine(_root, "nope") })));
        Assert.StartsWith("Repository must look like", BuildPipeline.Check(Plan(p => p with { Repo = "has space" })));
        Assert.Equal("Workflow file must look like build.yml.",
            BuildPipeline.Check(Plan(p => p with { Type = BuildType.AndroidApk, Workflow = "a/b.yml" })));
        Assert.Equal("The logo image was not found.",
            BuildPipeline.Check(Plan(p => p with { Logo = Path.Combine(_root, "no.png") })));
        Assert.Equal("Please sign in to GitHub first.", BuildPipeline.Check(Plan(p => p with { Login = "" })));
        Assert.Null(BuildPipeline.Check(Plan()));
        // Nothing is uploaded, so no account is needed.
        Assert.Null(BuildPipeline.Check(Plan(p => p with { Upload = false, Login = "" })));
    }

    [Fact]
    public void A_bad_request_fails_without_calling_anything()
    {
        var gh = Gh();
        var rec = new Recorder();

        var result = Pipeline(gh).Run(Plan(p => p with { Repo = "no good" }), _ => true, rec.Report);

        Assert.False(result.Ok);
        Assert.Null(result.FailedStep);
        Assert.StartsWith("Repository must look like", result.Message);
        Assert.Empty(gh.Calls);
        Assert.Contains(rec.Logs, l => l.StartsWith("ERROR: Repository must look like"));
    }

    // ---- prepare only ----

    [Fact]
    public void Prepare_only_makes_the_files_and_touches_no_github()
    {
        var gh = Gh();
        var rec = new Recorder();

        var result = Pipeline(gh).Run(Plan(p => p with { Upload = false }), _ => true, rec.Report);

        Assert.True(result.Ok);
        Assert.Empty(gh.Calls);
        Assert.True(File.Exists(Path.Combine(_project, ".gitignore")));
        Assert.False(Directory.Exists(Path.Combine(_project, ".git")));
        Assert.Equal(_project, result.Open);
        Assert.Contains("Project prepared at: " + _project, rec.Logs);
        Assert.True(rec.Has(BuildStep.Prepare, StepState.Done));
        Assert.True(rec.Has(BuildStep.Send, StepState.Skipped));
        Assert.True(rec.Has(BuildStep.Download, StepState.Skipped));
    }

    [Fact]
    public void Nothing_is_opened_unless_asked()
    {
        var result = Pipeline(Gh()).Run(Plan(p => p with { Upload = false, OpenWhenDone = false }), _ => true, new Recorder().Report);

        Assert.True(result.Ok);
        Assert.Null(result.Open);
    }

    [Fact]
    public void A_failing_pre_command_stops_before_anything_is_saved()
    {
        var rec = new Recorder();
        var shell = new FakeToolRunner(_ => FakeToolRunner.Fail("boom"));

        var result = Pipeline(Gh(), shell).Run(Plan(p => p with { PreCommand = "make assets" }), _ => true, rec.Report);

        Assert.False(result.Ok);
        Assert.Equal(BuildStep.Prepare, result.FailedStep);
        Assert.StartsWith("Your command failed", result.Message);
        Assert.Contains("Running: make assets", rec.Logs);
        Assert.True(rec.Has(BuildStep.Prepare, StepState.Failed));
        Assert.False(new GitRepo(_git, _project).HasCommits());
    }

    // ---- commit and push ----

    [Fact]
    public void Commit_and_push_sends_the_work_with_the_default_message()
    {
        var gh = Gh();
        var rec = new Recorder();

        var result = Pipeline(gh).Run(Plan(p => p with { Starter = true }), _ => true, rec.Report);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("me/app", result.Repo);
        Assert.Equal("Update 2026-01-02 03:04", RemoteLog());
        Assert.Equal("https://github.com/me/app", result.Open);
        Assert.Contains("Pushed to me/app (main).", rec.Logs);
        Assert.True(File.Exists(Path.Combine(_project, "README.md")));
        Assert.True(File.Exists(Path.Combine(_project, "LICENSE")));
        Assert.DoesNotContain(gh.Calls, c => c.Args[0] == "workflow" || (c.Args[0] == "run"));
        Assert.True(rec.Has(BuildStep.Send, StepState.Done));
        Assert.True(rec.Has(BuildStep.Build, StepState.Skipped));
    }

    [Fact]
    public void A_typed_message_is_used_and_an_unchanged_project_commits_nothing_new()
    {
        var pipeline = Pipeline(Gh());
        pipeline.Run(Plan(p => p with { Message = "First go" }), _ => true, new Recorder().Report);
        var rec = new Recorder();

        var again = pipeline.Run(Plan(p => p with { Message = "Second go" }), _ => true, rec.Report);

        Assert.True(again.Ok, again.Message);
        Assert.Equal("First go", RemoteLog());
        Assert.Contains("No file changes since the last commit.", rec.Logs);
        Assert.Contains("GitHub already has everything.", rec.Logs);
    }

    [Fact]
    public void Declining_the_secrets_question_cancels_and_saves_nothing()
    {
        File.WriteAllText(Path.Combine(_project, "deploy.pem"), "-----BEGIN-----");
        var rec = new Recorder();
        IReadOnlyList<string>? asked = null;

        Assert.Throws<OperationCanceledException>(() =>
            Pipeline(Gh()).Run(Plan(), found => { asked = found; return false; }, rec.Report));

        Assert.Equal(new[] { "deploy.pem" }, asked);
        Assert.Contains("Cancelled.", rec.Logs);
        Assert.False(new GitRepo(_git, _project).HasCommits());
        Assert.Empty(new GitActions(_git, new GitRepo(_git, _project)).StagedPaths());
    }

    [Fact]
    public void Accepting_the_secrets_question_carries_on()
    {
        File.WriteAllText(Path.Combine(_project, "deploy.pem"), "-----BEGIN-----");

        var result = Pipeline(Gh()).Run(Plan(), _ => true, new Recorder().Report);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("Update 2026-01-02 03:04", RemoteLog());
    }

    [Fact]
    public void A_stopped_run_throws_before_it_starts_anything()
    {
        var gh = Gh();
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            Pipeline(gh).Run(Plan(), _ => true, new Recorder().Report, stop.Token));

        Assert.Empty(gh.Calls);
    }

    // ---- build ----

    private BuildPlan AndroidPlan(BuildPlan p) => p with { Type = BuildType.AndroidApk, Build = true, AppName = "My App" };

    private void MakeGradleProject() => File.WriteAllText(Path.Combine(_project, "settings.gradle"), "rootProject.name = 'app'\n");

    [Fact]
    public void An_android_build_writes_the_workflow_pushes_waits_and_files_the_apk()
    {
        MakeGradleProject();
        var gh = Gh();
        var rec = new Recorder();

        var result = Pipeline(gh).Run(Plan(AndroidPlan), _ => true, rec.Report);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(BuildType.AndroidApk, result.Type);
        Assert.Equal("build.yml", result.Workflow);
        var apk = Assert.Single(result.Artifacts!.Apks);
        Assert.StartsWith(Path.Combine(_outputs, "app", "My App_2026-01-02_0304"), apk.Path);
        Assert.EndsWith(".apk", apk.Path);
        Assert.True(File.Exists(apk.Path));
        Assert.Equal(apk.Path, result.Open);
        Assert.True(_git.Run(_root, "--git-dir", _remote, "cat-file", "-e", "main:.github/workflows/build.yml").Succeeded);
        Assert.Contains("Created the GitHub Actions workflow .github/workflows/build.yml.", rec.Logs);
        Assert.DoesNotContain(gh.Calls, c => c.Args[0] == "workflow");
        foreach (var step in new[] { BuildStep.Prepare, BuildStep.Send, BuildStep.Build, BuildStep.Download })
            Assert.True(rec.Has(step, StepState.Done), step.ToString());
    }

    [Fact]
    public void A_failed_build_logs_the_key_lines_and_stops()
    {
        MakeGradleProject();
        _conclusion = "failure";
        _failLog = "job\tstep\t2026-01-01T00:00:00.1Z error: missing file";
        var gh = Gh();
        var rec = new Recorder();

        var result = Pipeline(gh).Run(Plan(AndroidPlan), _ => true, rec.Report);

        Assert.False(result.Ok);
        Assert.Equal(BuildStep.Build, result.FailedStep);
        Assert.Null(result.Artifacts);
        Assert.Contains("The build FAILED. Key lines from GitHub:", rec.Logs);
        Assert.Contains("   error: missing file", rec.Logs);
        Assert.True(rec.Has(BuildStep.Build, StepState.Failed));
        Assert.DoesNotContain(gh.Calls, c => c.Args[0] == "run" && c.Args[1] == "download");
    }

    [Fact]
    public void When_nothing_new_was_pushed_the_build_is_started_by_hand()
    {
        MakeGradleProject();
        var gh = Gh();
        var pipeline = Pipeline(gh);
        Assert.True(pipeline.Run(Plan(AndroidPlan), _ => true, new Recorder().Report).Ok);
        Assert.DoesNotContain(gh.Calls, c => c.Args[0] == "workflow");

        var rec = new Recorder();
        var again = pipeline.Run(Plan(AndroidPlan), _ => true, rec.Report);

        Assert.True(again.Ok, again.Message);
        Assert.Contains("GitHub already has everything.", rec.Logs);
        var started = gh.Calls.Where(c => c.Args[0] == "workflow").ToList();
        Assert.Single(started);
        Assert.Equal(new[] { "workflow", "run", "build.yml", "-R", "me/app", "--ref", "main" }, started[0].Args);
    }

    [Fact]
    public void A_project_without_gradle_switches_to_its_own_workflow()
    {
        var workflows = Path.Combine(_project, ".github", "workflows");
        Directory.CreateDirectory(workflows);
        File.WriteAllText(Path.Combine(workflows, "release.yml"), "name: x\n");
        var rec = new Recorder();

        var result = Pipeline(Gh()).Run(Plan(AndroidPlan), _ => true, rec.Report);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(BuildType.ExistingWorkflow, result.Type);
        Assert.Equal("release.yml", result.Workflow);
        Assert.Contains(rec.Logs, l => l.Contains("using the workflow it already has: release.yml"));
        // A workflow that makes no APK is fine for this type: the download finds the fake's file and files it.
        Assert.True(result.Artifacts!.Ok);
    }

    [Fact]
    public void An_android_type_without_gradle_or_workflow_explains_itself()
    {
        var rec = new Recorder();

        var result = Pipeline(Gh()).Run(Plan(AndroidPlan), _ => true, rec.Report);

        Assert.False(result.Ok);
        Assert.Equal(BuildStep.Prepare, result.FailedStep);
        Assert.Contains("has no settings.gradle", result.Message);
    }
}
