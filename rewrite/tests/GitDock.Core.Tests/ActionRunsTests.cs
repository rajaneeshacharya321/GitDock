using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ActionRunsTests
{
    private sealed class Fake(string output) : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return new GitResult(0, output, "");
        }
    }

    [Fact]
    public void List_shows_the_conclusion_once_completed()
    {
        var gh = new Fake("""[{"databaseId":9,"number":2,"status":"completed","conclusion":"timed_out","workflowName":"CI"},{"databaseId":10,"number":3,"status":"in_progress","conclusion":""}]""");

        var list = new ActionRuns(gh).List("me/app");

        Assert.True(list.Ok);
        Assert.Equal(new[] { "timed out", "in progress" }, list.Runs.Select(r => r.Result));
    }

    [Fact]
    public void Download_never_reuses_a_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "gitdock-ar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "app", "run-2"));
        try
        {
            var folder = ActionRuns.FreeFolder(root, "me/app", 2);
            var gh = new Fake("");

            Assert.Equal(Path.Combine(root, "app", "run-2-2"), folder);
            Assert.True(new ActionRuns(gh).Download("me/app", 9, folder).Ok);
            Assert.Equal($"run download 9 -R me/app -D {folder}", gh.Calls.Single());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Actions_name_the_run_and_repository()
    {
        var gh = new Fake("not json");
        var runs = new ActionRuns(gh);

        Assert.False(runs.List("me/app").Ok);
        runs.Rerun("me/app", 9);
        runs.Cancel("me/app", 9);
        runs.Delete("me/app", 9);

        Assert.Equal(new[] { "run rerun 9 -R me/app", "run cancel 9 -R me/app", "run delete 9 -R me/app" }, gh.Calls.Skip(1));
    }
}
