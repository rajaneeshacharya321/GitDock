using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class BuildRunsTests
{
    private DateTime _time = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private BuildRuns Builds(FakeToolRunner gh)
        => new(gh, null, () => _time, (wait, _) => _time += wait);

    private static string Runs(long id, string sha)
        => $$"""[{"databaseId":{{id}},"headSha":"{{sha}}","status":"queued","conclusion":"","number":7}]""";

    private static FakeToolRunner Gh(string list, string view = "", string log = "")
        => new(args =>
        {
            if (args[0] == "workflow") return FakeToolRunner.Ok();
            if (args[1] == "list") return FakeToolRunner.Ok(list);
            if (args.Contains("--log-failed")) return FakeToolRunner.Ok(log);
            return FakeToolRunner.Ok(view);
        });

    [Fact]
    public void Wait_follows_the_run_of_the_pushed_commit_to_success()
    {
        var gh = Gh(Runs(5, "abc"), """{"status":"completed","conclusion":"success"}""");

        var result = Builds(gh).Wait("me/app", "build.yml", "main", "abc");

        Assert.Equal(BuildOutcome.Succeeded, result.Outcome);
        Assert.Equal(7, result.Run!.Number);
    }

    [Fact]
    public void Wait_gives_up_when_no_run_of_that_commit_appears()
    {
        var start = _time;

        var result = Builds(Gh(Runs(5, "other"))).Wait("me/app", "build.yml", "main", "abc");

        Assert.Equal(BuildOutcome.NotStarted, result.Outcome);
        Assert.True(_time - start >= TimeSpan.FromSeconds(150));
    }

    [Fact]
    public void Wait_after_a_manual_start_ignores_older_runs()
    {
        var result = Builds(Gh(Runs(5, "abc"))).Wait("me/app", "build.yml", "main", null, afterId: 5);

        Assert.Equal(BuildOutcome.NotStarted, result.Outcome);
    }

    [Fact]
    public void Wait_returns_the_error_lines_of_a_failed_build()
    {
        var log = "job\tstep\t2026-01-01T00:00:00.1Z error: missing file\njob\tstep\t2026-01-01T00:00:01.1Z all fine";
        var gh = Gh(Runs(5, "abc"), """{"status":"completed","conclusion":"failure"}""", log);

        var result = Builds(gh).Wait("me/app", "build.yml", "main", "abc");

        Assert.Equal(BuildOutcome.Failed, result.Outcome);
        Assert.Equal(new[] { "error: missing file" }, result.FailLines);
    }

    [Fact]
    public void Wait_stops_after_25_minutes()
    {
        var gh = Gh(Runs(5, "abc"), """{"status":"in_progress","conclusion":""}""");

        var result = Builds(gh).Wait("me/app", "build.yml", "main", "abc");

        Assert.Equal(BuildOutcome.TooLong, result.Outcome);
    }

    [Fact]
    public void Trigger_returns_the_newest_earlier_run_and_starts_the_workflow()
    {
        var gh = Gh(Runs(41, "abc"));

        var before = Builds(gh).Trigger("me/app", "build.yml", "main");

        Assert.Equal(41, before);
        Assert.Equal(new[] { "workflow", "run", "build.yml", "-R", "me/app", "--ref", "main" }, gh.Calls[^1].Args);
    }

    [Fact]
    public void FailLines_keeps_what_follows_what_went_wrong()
    {
        var lines = BuildRuns.FailLines("* What went wrong:\nExecution of task broke.\n\nBUILD FAILED\nBUILD FAILED");

        Assert.Equal(new[] { "* What went wrong:", "Execution of task broke.", "BUILD FAILED" }, lines);
    }
}
