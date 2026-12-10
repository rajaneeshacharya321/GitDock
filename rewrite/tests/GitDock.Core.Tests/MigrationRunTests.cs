using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>The whole run: order of the steps, what is skipped, failures, stopping and the report. Steps are fakes.</summary>
public sealed class MigrationRunTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "gd-migrun-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Started = new(2026, 12, 10, 9, 30, 0, TimeSpan.Zero);

    public MigrationRunTests() => Directory.CreateDirectory(_work);

    public void Dispose()
    {
        if (Directory.Exists(_work)) Directory.Delete(_work, true);
    }

    private sealed class FakeSteps : IMigrationSteps
    {
        public List<string> Calls { get; } = new();
        public string SourceLogin { get; set; } = "old";
        public string DestinationLogin { get; set; } = "new";
        public HashSet<string> Existing { get; } = new();
        public HashSet<string> Failing { get; } = new();
        public bool Overwritten { get; private set; }
        public Action? OnCode { get; set; }
        public IReadOnlySet<string>? GistsSeen { get; private set; }

        public string WhoAmI(bool source)
        {
            Calls.Add(source ? "who:old" : "who:new");
            return source ? SourceLogin : DestinationLogin;
        }

        public void CheckDownload(MigrationRepo repo, string workFolder) => Calls.Add("check:" + repo.Name);

        public MigrationCodeResult CopyCode(MigrationRepo repo, string workFolder, bool overwrite, bool makePrivate)
        {
            Calls.Add($"code:{repo.Name}:{(makePrivate ? "private" : "as-is")}");
            Assert.True(Directory.Exists(workFolder));
            OnCode?.Invoke();
            if (Failing.Contains(repo.Name)) throw new InvalidOperationException("Downloading the repository failed: boom");
            var exists = Existing.Contains(repo.Name);
            if (exists && !overwrite)
                return new MigrationCodeResult(true, true, new[] { "skipped: it already exists on the new account" });
            Overwritten |= exists;
            return new MigrationCodeResult(false, exists, new[] { "code: copied" });
        }

        private IReadOnlyList<string> Step(string name, MigrationRepo repo)
        {
            Calls.Add($"{name}:{repo.Name}");
            return new[] { name + ": done" };
        }

        public IReadOnlyList<string> CopyWiki(MigrationRepo repo, string workFolder) => Step("wiki", repo);
        public IReadOnlyList<string> CopyLabels(MigrationRepo repo) => Step("labels", repo);
        public IReadOnlyList<string> CopyReleases(MigrationRepo repo, string workFolder, CancellationToken cancel) => Step("releases", repo);
        public IReadOnlyList<string> CopyIssues(MigrationRepo repo, MigrationIssueOptions options, CancellationToken cancel)
            => Step($"issues({options.Issues},{options.PullRequests})", repo);
        public IReadOnlyList<string> CopyVariables(MigrationRepo repo) => Step("variables", repo);
        public IReadOnlyList<string> CopyCollaborators(MigrationRepo repo) => Step("collaborators", repo);
        public IReadOnlyList<string> CopyPages(MigrationRepo repo) => Step("pages", repo);
        public IReadOnlyList<string> Archive(MigrationRepo repo)
        {
            Calls.Add("archive:" + repo.Name);
            return repo.IsArchived ? new[] { "archived, like the original" } : Array.Empty<string>();
        }

        public IReadOnlyList<string> CopyAccount(
            MigrationAccountOptions options, IReadOnlySet<string> alreadyCopiedGists, Action<string> gistCopied,
            CancellationToken cancel)
        {
            Calls.Add($"account({options.Stars},{options.Gists})");
            GistsSeen = alreadyCopiedGists;
            gistCopied("g9");
            return new[] { "- gists copied: 1" };
        }
    }

    private static MigrationRepo Repo(string name, bool wiki = true, bool pages = false, bool archived = false, long kb = 2048)
        => new(name, false, false, archived, kb, null) { HasWiki = wiki, HasPages = pages };

    private static readonly MigrationOptions All = new()
    {
        Issues = true, PullRequests = true, Collaborators = true,
    };

    private MigrationOutcome Run(
        FakeSteps steps, IReadOnlyList<MigrationRepo> repos, MigrationOptions options,
        List<string>? progress = null, List<string>? saved = null, CancellationToken cancel = default)
        => new MigrationRun(steps, "old", "new").Run(
            repos, options, _work, new HashSet<string> { "g1" }, id => saved?.Add(id),
            line => progress?.Add(line), Started, cancel);

    [Fact]
    public void Runs_the_steps_in_the_order_of_the_old_app_then_the_account_once()
    {
        var steps = new FakeSteps();
        var saved = new List<string>();

        var outcome = Run(steps, new[] { Repo("a", pages: true, archived: true), Repo("b", wiki: false) }, All, saved: saved);

        Assert.Equal(
            new[]
            {
                "who:old", "who:new", "check:a",
                "code:a:as-is", "wiki:a", "labels:a", "releases:a", "issues(True,True):a", "variables:a", "collaborators:a", "pages:a", "archive:a",
                "code:b:as-is", "labels:b", "releases:b", "issues(True,True):b", "variables:b", "collaborators:b", "archive:b",
                "account(True,True)",
            },
            steps.Calls);
        Assert.Equal(2, outcome.Done);
        Assert.Equal(0, outcome.Failed);
        Assert.False(outcome.Cancelled);
        Assert.Equal(new[] { "g1" }, steps.GistsSeen!);
        Assert.Equal(new[] { "g9" }, saved);
        Assert.Contains("- archived, like the original", outcome.Report);
        Assert.Contains("- gists copied: 1", outcome.Report);
        Assert.DoesNotContain("- - ", outcome.Report);
    }

    [Fact]
    public void The_report_has_a_header_a_section_per_repository_the_to_do_list_and_the_counts()
    {
        var outcome = Run(new FakeSteps(), new[] { Repo("a") }, new MigrationOptions());

        var lines = outcome.Report.Split('\n');
        Assert.Equal("# Migration report: old -> new", lines[0]);
        Assert.Equal("Started 2026-12-10 09:30", lines[1]);
        Assert.Contains("### old/a  ->  new/a", lines);
        Assert.Contains("- code: copied", lines);
        Assert.Contains("## Still to do by hand", lines);
        Assert.Contains("Finished: 1 repositories processed, 0 failed.", lines);
        Assert.DoesNotContain('\r', outcome.Report);
    }

    [Fact]
    public void Unticked_options_are_not_run()
    {
        var steps = new FakeSteps();
        var none = new MigrationOptions
        {
            Wiki = false, Releases = false, Labels = false, Variables = false, Pages = false, Stars = false, Gists = false,
        };

        Run(steps, new[] { Repo("a", pages: true) }, none);

        Assert.Equal(new[] { "who:old", "who:new", "check:a", "code:a:as-is", "archive:a" }, steps.Calls);
    }

    [Fact]
    public void Make_everything_private_reaches_the_code_step()
    {
        var steps = new FakeSteps();
        Run(steps, new[] { Repo("a") }, new MigrationOptions { MakePrivate = true, Stars = false, Gists = false });
        Assert.Contains("code:a:private", steps.Calls);
    }

    [Fact]
    public void A_repository_that_exists_is_skipped_by_default()
    {
        var steps = new FakeSteps();
        steps.Existing.Add("a");

        var outcome = Run(steps, new[] { Repo("a"), Repo("b") }, All with { Stars = false, Gists = false });

        Assert.DoesNotContain("wiki:a", steps.Calls);
        Assert.Contains("wiki:b", steps.Calls);
        Assert.Contains("- skipped: it already exists on the new account", outcome.Report);
        Assert.Equal(2, outcome.Done);
    }

    [Fact]
    public void An_overwritten_repository_gets_no_second_copy_of_releases_issues_or_pull_requests()
    {
        var steps = new FakeSteps();
        steps.Existing.Add("a");

        var outcome = Run(steps, new[] { Repo("a") }, All with { Overwrite = true, Stars = false, Gists = false });

        Assert.True(steps.Overwritten);
        Assert.Contains("labels:a", steps.Calls);
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("releases") || c.StartsWith("issues"));
        Assert.Contains("- " + MigrationText.ExistingRepositoryNote, outcome.Report);
    }

    [Fact]
    public void A_failing_repository_is_noted_and_the_others_go_on()
    {
        var steps = new FakeSteps();
        steps.Failing.Add("a");
        var progress = new List<string>();

        var outcome = Run(steps, new[] { Repo("a"), Repo("b") }, new MigrationOptions(), progress);

        Assert.Equal(1, outcome.Done);
        Assert.Equal(1, outcome.Failed);
        Assert.Contains("- FAILED: Downloading the repository failed: boom", outcome.Report);
        Assert.Contains("code:b:as-is", steps.Calls);
        Assert.Contains("account(True,True)", steps.Calls);
        Assert.Contains(progress, p => p.Contains("[a] FAILED"));
        Assert.Contains("Finished: 1 repositories processed, 1 failed.", outcome.Report);
    }

    [Fact]
    public void Stop_ends_after_the_current_step_and_skips_the_account_part()
    {
        var steps = new FakeSteps();
        using var cancel = new CancellationTokenSource();
        steps.OnCode = cancel.Cancel;

        var outcome = Run(steps, new[] { Repo("a"), Repo("b") }, All, cancel: cancel.Token);

        Assert.True(outcome.Cancelled);
        Assert.Contains("labels:a", steps.Calls);
        Assert.DoesNotContain("releases:a", steps.Calls);
        Assert.DoesNotContain("code:b:as-is", steps.Calls);
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("account"));
        Assert.Contains("- CANCELLED", outcome.Report);
        Assert.Contains("Stopped before the end.", outcome.Report);
    }

    [Theory]
    [InlineData("someone", "new", "The sign-in stored for \"old\" belongs to \"someone\"")]
    [InlineData("old", "someone", "The sign-in stored for \"new\" belongs to \"someone\"")]
    public void A_wrong_sign_in_stops_before_anything_is_changed(string source, string destination, string message)
    {
        var steps = new FakeSteps { SourceLogin = source, DestinationLogin = destination };

        var ex = Assert.Throws<InvalidOperationException>(() => Run(steps, new[] { Repo("a") }, All));

        Assert.StartsWith(message, ex.Message);
        Assert.DoesNotContain(steps.Calls, c => c.StartsWith("code"));
    }

    [Fact]
    public void Logins_are_compared_without_case()
    {
        var steps = new FakeSteps { SourceLogin = "OLD", DestinationLogin = "New" };
        Assert.Equal(1, Run(steps, new[] { Repo("a") }, new MigrationOptions()).Done);
    }

    [Theory]
    [InlineData("old", "old")]
    [InlineData("old", "OLD")]
    [InlineData("bad name", "new")]
    [InlineData("old", "-x")]
    public void Bad_account_pairs_are_refused(string from, string to)
        => Assert.Throws<ArgumentException>(() => new MigrationRun(new FakeSteps(), from, to));

    [Fact]
    public void The_plan_lists_the_repositories_the_chosen_parts_and_the_limits()
    {
        var repos = new[] { Repo("a", kb: 1536), new MigrationRepo("b", true, false, false, 512, null) };

        var plan = MigrationRun.Plan("old", "new", repos, new MigrationOptions { Labels = false, Issues = true });

        Assert.Contains("Repositories: 2   (about 2 MB of code)", plan);
        Assert.Contains("   - a  (public)", plan);
        Assert.Contains("   - b  (private)", plan);
        Assert.Contains("   - issues and comments", plan);
        Assert.DoesNotContain("   - labels", plan);
        Assert.Contains("If a repository already exists on new: it is skipped", plan);
        Assert.Contains("WHAT GITHUB DOES NOT ALLOW", plan);

        var priv = MigrationRun.Plan("old", "new", repos, new MigrationOptions { MakePrivate = true, Overwrite = true });
        Assert.Contains("   - a  (private)", priv);
        Assert.Contains("it is overwritten to match (force push)", priv);
    }

    [Fact]
    public void The_question_warns_about_notifications_only_when_needed()
    {
        Assert.DoesNotContain("notifications", MigrationRun.ConfirmText("old", "new", 3, new MigrationOptions()));
        var noisy = MigrationRun.ConfirmText("old", "new", 3, new MigrationOptions { Collaborators = true });
        Assert.StartsWith("Copy 3 repositories from old to new?", noisy);
        Assert.Contains("can send notifications", noisy);
    }

    [Fact]
    public void The_store_keeps_gist_ids_per_pair_and_writes_the_report_without_a_bom()
    {
        Assert.Empty(MigrationStore.ReadGists(_work, "old", "new"));
        MigrationStore.AddGist(_work, "old", "new", "g1");
        MigrationStore.AddGist(_work, "old", "new", "g2");
        MigrationStore.AddGist(_work, "old", "other", "g3");

        Assert.Equal(new[] { "g1", "g2" }, MigrationStore.ReadGists(_work, "old", "new").OrderBy(x => x));

        var file = MigrationStore.SaveReport(_work, "old", "new", "# report\n", Started);
        Assert.Equal("2026-12-10_093000_old-to-new.md", Path.GetFileName(file));
        var bytes = File.ReadAllBytes(file);
        Assert.Equal((byte)'#', bytes[0]);

        Assert.Throws<ArgumentException>(() => MigrationStore.SaveReport(_work, "../x", "new", "r", Started));
    }

    [Fact]
    public void The_real_steps_read_the_login_and_check_the_download_with_the_old_sign_in()
    {
        var gh = new FakeToolRunner(args => args.Contains("user") ? FakeToolRunner.Ok("{\"login\":\"old\"}") : FakeToolRunner.Fail("no"));
        var refused = new FakeToolRunner(_ => FakeToolRunner.Fail("denied"));
        var gitSeen = new List<string>();
        var git = new FakeToolRunner(args =>
        {
            gitSeen.AddRange(args);
            return FakeToolRunner.Fail("Repository not found");
        });

        var steps = new MigrationSteps("old", "new", git, git, gh, refused, pause: _ => { });

        Assert.Equal("old", steps.WhoAmI(true));
        Assert.StartsWith("(nobody", steps.WhoAmI(false));
        var ex = Assert.Throws<InvalidOperationException>(() => steps.CheckDownload(Repo("a"), _work));
        Assert.Contains("git cannot read old/a", ex.Message);
        Assert.Contains("https://github.com/old/a.git", gitSeen);
    }
}
