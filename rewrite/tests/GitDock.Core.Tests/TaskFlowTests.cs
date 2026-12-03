using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class TaskFlowTests
{
    private const string NewUrl = "https://github.com/club/app/pull/8";
    private const string OpenUrl = "https://github.com/club/app/pull/7";
    private const string OpenRequest = "[{\"number\":7,\"title\":\"Fix menu\",\"state\":\"OPEN\",\"headRefName\":\"task/fix-menu\",\"isDraft\":false,\"url\":\"" + OpenUrl + "\"}]";

    /// <summary>main and staging on "GitHub", and the person on a fresh task branch made from staging.</summary>
    private static TempRepo Project()
    {
        var t = new TempRepo();
        t.Commit("f.txt", "one");
        t.Git("branch", "staging");
        t.ConnectOrigin("main", "staging");
        t.Git("checkout", "-b", "task/fix-menu", "--no-track", "origin/staging");
        return t;
    }

    /// <summary>A stand-in for gh: "pr list" answers <paramref name="list"/>, "pr create" prints a new address.</summary>
    private static FakeToolRunner Gh(string list = "[]", bool listFails = false)
        => new(args =>
        {
            if (args[0] == "pr" && args[1] == "list") return listFails ? FakeToolRunner.Fail("HTTP 502") : FakeToolRunner.Ok(list);
            if (args[0] == "pr" && args[1] == "create") return FakeToolRunner.Ok(NewUrl + "\n");
            return FakeToolRunner.Fail("unexpected: " + string.Join(' ', args));
        });

    private static TaskFlow Flow(TempRepo t, FakeToolRunner gh)
        => new(t.Repo, new GitActions(t.Runner, t.Repo), new GhClient(gh));

    private static bool OnGitHub(TempRepo t, string branch)
        => t.Runner.Run(t.RemotePath, new[] { "rev-parse", "--verify", "--quiet", "refs/heads/" + branch }).Succeeded;

    private static bool Created(FakeToolRunner gh) => gh.Calls.Any(c => c.Args[0] == "pr" && c.Args[1] == "create");

    [Fact]
    public void Saves_sends_and_opens_a_request_into_staging()
    {
        using var t = Project();
        t.Write("menu.txt", "fixed");
        var gh = Gh();

        var result = Flow(t, gh).SendForReview("club/app", "staging", "  Fix the menu ", "Please look", _ => true);

        Assert.Equal(new SendResult("task/fix-menu", NewUrl, UpdatedExisting: false, Saved: true), result);
        Assert.Equal("Sent for review: " + NewUrl, result.Message);
        Assert.Equal("Fix the menu", t.Git("log", "-1", "--format=%s").Trim());
        Assert.True(OnGitHub(t, "task/fix-menu"));
        var create = gh.Calls.Single(c => c.Args[1] == "create").Args;
        Assert.Equal("staging", create[create.ToList().IndexOf("--base") + 1]);
        Assert.Equal("task/fix-menu", create[create.ToList().IndexOf("--head") + 1]);
    }

    [Fact]
    public void An_open_request_is_updated_instead_of_opening_a_second_one()
    {
        using var t = Project();
        t.Write("menu.txt", "fixed");
        var gh = Gh(OpenRequest);

        var result = Flow(t, gh).SendForReview("club/app", "staging", "More fixes", null, _ => true);

        Assert.True(result.UpdatedExisting);
        Assert.Equal(OpenUrl, result.Url);
        Assert.False(Created(gh));
        Assert.True(OnGitHub(t, "task/fix-menu"));
    }

    [Fact]
    public void Already_saved_work_is_sent_without_a_new_commit()
    {
        using var t = Project();
        t.Commit("menu.txt", "fixed", "Saved earlier");

        var result = Flow(t, Gh()).SendForReview("club/app", "staging", "Fix the menu", null, _ => true);

        Assert.False(result.Saved);
        Assert.Equal("Saved earlier", t.Git("log", "-1", "--format=%s").Trim());
    }

    [Fact]
    public void A_failed_lookup_still_opens_a_request()
    {
        using var t = Project();
        t.Write("menu.txt", "fixed");
        var gh = Gh(listFails: true);

        var result = Flow(t, gh).SendForReview("club/app", "staging", "Fix", null, _ => true);

        Assert.Equal(NewUrl, result.Url);
        Assert.True(Created(gh));
    }

    [Fact]
    public void Refuses_on_the_shared_version_before_doing_anything()
    {
        using var t = Project();
        t.Git("checkout", "staging");
        t.Write("menu.txt", "fixed");
        var gh = Gh();

        var ex = Assert.Throws<InvalidOperationException>(
            () => Flow(t, gh).SendForReview("club/app", "staging", "Fix", null, _ => true));

        Assert.Contains("the shared version", ex.Message);
        Assert.Empty(gh.Calls);
        Assert.Equal(1, t.Repo.ChangeCount());
    }

    [Fact]
    public void Refuses_without_a_title()
    {
        using var t = Project();
        t.Write("menu.txt", "fixed");

        var ex = Assert.Throws<InvalidOperationException>(
            () => Flow(t, Gh()).SendForReview("club/app", "staging", "   ", null, _ => true));

        Assert.Equal("Type a short title for your reviewer first.", ex.Message);
    }

    [Fact]
    public void Refuses_when_github_has_no_base_branch()
    {
        using var t = Project();
        t.Write("menu.txt", "fixed");

        var ex = Assert.Throws<InvalidOperationException>(
            () => Flow(t, Gh()).SendForReview("club/app", "develop", "Fix", null, _ => true));

        Assert.Equal("GitHub has no branch called develop to send your work to.", ex.Message);
    }

    [Fact]
    public void Refuses_when_there_is_nothing_to_send_and_pushes_nothing()
    {
        using var t = Project();
        var gh = Gh();

        var ex = Assert.Throws<InvalidOperationException>(
            () => Flow(t, gh).SendForReview("club/app", "staging", "Fix", null, _ => true));

        Assert.StartsWith("Nothing to send yet", ex.Message);
        Assert.False(OnGitHub(t, "task/fix-menu"));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void Declined_secrets_stop_without_saving_and_leave_the_files_alone()
    {
        using var t = Project();
        t.Write(".env", "PASSWORD=x");
        t.Write("menu.txt", "fixed");
        var before = t.Repo.HeadCommit();
        IReadOnlyList<string>? asked = null;

        Assert.Throws<OperationCanceledException>(() =>
            Flow(t, Gh()).SendForReview("club/app", "staging", "Fix", null, s => { asked = s; return false; }));

        Assert.Equal(new[] { ".env" }, asked);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.All(t.Repo.Status(), e => Assert.False(e.IsStaged));
        Assert.True(File.Exists(Path.Combine(t.Path, ".env")));
        Assert.False(OnGitHub(t, "task/fix-menu"));
    }

    [Fact]
    public void Accepted_secrets_are_sent()
    {
        using var t = Project();
        t.Write("keys/server.pem", "-----BEGIN-----");

        var result = Flow(t, Gh()).SendForReview("club/app", "staging", "Add key", null, _ => true);

        Assert.True(result.Saved);
        Assert.True(OnGitHub(t, "task/fix-menu"));
    }

    // ---- SendChecks ----

    [Theory]
    [InlineData(".env", true)]
    [InlineData(".env.local", true)]
    [InlineData("config/.ENV", true)]
    [InlineData("id_rsa", true)]
    [InlineData("home/id_ed25519", true)]
    [InlineData("certs/site.pem", true)]
    [InlineData("a\\b\\store.pfx", true)]
    [InlineData("store.P12", true)]
    [InlineData("id_rsa.pub", false)]
    [InlineData("my.env.example", false)]
    [InlineData("docs/pem-files.md", false)]
    [InlineData("environment.txt", false)]
    public void LooksSecret_matches_the_powershell_rule(string path, bool expected)
        => Assert.Equal(expected, SendChecks.LooksSecret(path));

    [Fact]
    public void TooBig_finds_files_over_the_limit_and_skips_missing_ones()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gitdock-big-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using (var f = File.Create(Path.Combine(dir, "big.bin"))) f.SetLength(SendChecks.MaxFileBytes + 1);
            using (var f = File.Create(Path.Combine(dir, "edge.bin"))) f.SetLength(SendChecks.MaxFileBytes);

            var big = SendChecks.TooBig(dir, new[] { "big.bin", "edge.bin", "gone.bin" });

            Assert.Equal(new[] { "big.bin" }, big);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
