using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Releases and their files: every gh call goes to fakes, files are real temporary ones.</summary>
public sealed class MigrationReleasesStepTests : IDisposable
{
    private readonly string _work = Path.Combine(Path.GetTempPath(), "gd_rel_" + Guid.NewGuid().ToString("N"));

    public MigrationReleasesStepTests() => Directory.CreateDirectory(_work);

    public void Dispose() => Directory.Delete(_work, true);

    private static MigrationRepo Repo(string? branch = "main")
        => new("app", false, false, false, 1, null) { DefaultBranch = branch };

    private static string After(IReadOnlyList<string> args, string option) => args[args.ToList().IndexOf(option) + 1];

    private static FakeToolRunner Releases(string json) => new(args =>
        args[0] == "api" ? FakeToolRunner.Ok(json) : FakeToolRunner.Ok());

    private static MigrationReleasesStep Step(IToolRunner source, IToolRunner destination)
        => new(source, destination, _ => { });

    private const string TwoReleases =
        "[[{\"tag_name\":\"v2\",\"name\":\"\",\"body\":\"Thanks @carol\",\"draft\":false,\"prerelease\":true,"
        + "\"created_at\":\"2024-02-01T10:00:00Z\",\"published_at\":\"2024-02-01T10:05:00Z\",\"author\":{\"login\":\"alice\"},\"assets\":[]},"
        + "{\"tag_name\":\"v1\",\"name\":\"First\",\"body\":null,\"draft\":true,\"prerelease\":false,"
        + "\"created_at\":\"2024-01-01T08:00:00Z\",\"published_at\":null,\"author\":null,\"assets\":[]}]]";

    [Fact]
    public void Releases_are_created_oldest_first_with_title_target_and_flags()
    {
        var source = Releases(TwoReleases);
        var created = new List<IReadOnlyList<string>>();
        var texts = new List<string>();
        var destination = new FakeToolRunner(args =>
        {
            created.Add(args);
            texts.Add(File.ReadAllText(After(args, "--notes-file")));
            return FakeToolRunner.Ok();
        });

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", _work);

        Assert.Equal(new[] { "v1", "v2" }, created.Select(c => c[2]));
        Assert.All(created, c => Assert.Equal("bob/app", After(c, "--repo")));
        Assert.All(created, c => Assert.Equal("main", After(c, "--target")));
        Assert.Equal("First", After(created[0], "--title"));
        Assert.Equal("v2", After(created[1], "--title"));
        Assert.Contains("--draft", created[0]);
        Assert.DoesNotContain("--prerelease", created[0]);
        Assert.Contains("--prerelease", created[1]);
        Assert.Equal(
            "releases: 2 of 2 copied (GitHub shows today as their publish date; the original date is written in each description)",
            notes.Last());
        Assert.Empty(Directory.GetFiles(_work));
    }

    [Fact]
    public void Description_keeps_the_old_text_neutralized_and_names_date_and_author()
    {
        var release = JsonDocument.Parse(TwoReleases).RootElement[0][0];

        var text = MigrationReleasesStep.Notes(release);

        Assert.Equal(
            "Thanks @\u200Bcarol\n\n---\n_Originally published 2024-02-01 10:05 UTC by @alice - copied by GitDock._", text);
    }

    [Fact]
    public void Description_of_a_release_without_date_or_author_has_neither()
    {
        var release = JsonDocument.Parse(TwoReleases).RootElement[0][1];

        Assert.Equal("\n\n---\n_Originally published  - copied by GitDock._", MigrationReleasesStep.Notes(release));
    }

    [Fact]
    public void Release_that_gitHub_refuses_is_noted_and_the_others_go_on()
    {
        var source = Releases(TwoReleases);
        var destination = new FakeToolRunner(args => args[2] == "v1" ? FakeToolRunner.Fail("already exists") : FakeToolRunner.Ok());

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", _work);

        Assert.Equal("release v1: already exists", notes[0]);
        Assert.StartsWith("releases: 1 of 2 copied", notes[1]);
        Assert.Equal(2, destination.Calls.Count);
    }

    [Fact]
    public void Files_are_downloaded_from_the_old_release_and_uploaded_to_the_new_one()
    {
        const string json = "[[{\"tag_name\":\"v1\",\"name\":\"One\",\"body\":\"\",\"created_at\":\"2024-01-01T08:00:00Z\","
                            + "\"assets\":[{\"name\":\"app.zip\"}]}]]";
        var source = new FakeToolRunner(args =>
        {
            if (args[0] == "api") return FakeToolRunner.Ok(json);
            File.WriteAllText(Path.Combine(After(args, "-D"), "app.zip"), "zip");
            return FakeToolRunner.Ok();
        });
        var uploads = new List<IReadOnlyList<string>>();
        var destination = new FakeToolRunner(args =>
        {
            if (args[1] == "upload") uploads.Add(args);
            return FakeToolRunner.Ok();
        });

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", _work);

        var download = source.Calls.Single(c => c.Args[0] == "release").Args;
        Assert.Equal(new[] { "release", "download", "v1" }, download.Take(3));
        Assert.Equal("alice/app", After(download, "-R"));
        var upload = Assert.Single(uploads);
        Assert.Equal("bob/app", After(upload, "-R"));
        Assert.EndsWith("app.zip", upload.Last());
        Assert.Single(notes);
        Assert.Empty(Directory.GetDirectories(_work));
    }

    [Fact]
    public void Files_that_cannot_be_uploaded_are_noted_but_the_release_counts_as_copied()
    {
        const string json = "[[{\"tag_name\":\"v1\",\"name\":\"One\",\"created_at\":\"2024-01-01T08:00:00Z\",\"assets\":[{}]}]]";
        var source = new FakeToolRunner(args =>
        {
            if (args[0] == "api") return FakeToolRunner.Ok(json);
            File.WriteAllText(Path.Combine(After(args, "-D"), "a.bin"), "x");
            return FakeToolRunner.Ok();
        });
        var destination = new FakeToolRunner(args => args[1] == "upload" ? FakeToolRunner.Fail("too big") : FakeToolRunner.Ok());

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", _work);

        Assert.Equal("release v1: files not uploaded: too big", notes[0]);
        Assert.StartsWith("releases: 1 of 1 copied", notes[1]);
    }

    [Fact]
    public void Release_without_files_never_calls_download()
    {
        var source = Releases(TwoReleases);

        Step(source, new FakeToolRunner(_ => FakeToolRunner.Ok())).Run(Repo(), "alice", "bob", _work);

        Assert.DoesNotContain(source.Calls, c => c.Args[0] == "release");
    }

    [Fact]
    public void Tag_that_looks_like_an_option_is_skipped()
    {
        const string json = "[[{\"tag_name\":\"--repo\",\"created_at\":\"2024-01-01T08:00:00Z\"}]]";
        var destination = new FakeToolRunner(_ => FakeToolRunner.Ok());

        var notes = Step(Releases(json), destination).Run(Repo(), "alice", "bob", _work);

        Assert.Empty(destination.Calls);
        Assert.StartsWith("release \"--repo\": skipped", notes[0]);
        Assert.StartsWith("releases: 0 of 1 copied", notes[1]);
    }

    [Fact]
    public void Missing_default_branch_leaves_out_the_target()
    {
        var created = new List<IReadOnlyList<string>>();
        var destination = new FakeToolRunner(args => { created.Add(args); return FakeToolRunner.Ok(); });

        Step(Releases(TwoReleases), destination).Run(Repo(branch: null), "alice", "bob", _work);

        Assert.All(created, c => Assert.DoesNotContain("--target", c));
    }

    [Fact]
    public void Releases_that_cannot_be_listed_are_reported_not_thrown()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403"));
        var destination = new FakeToolRunner(_ => FakeToolRunner.Ok());

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", _work);

        Assert.StartsWith("releases: ", Assert.Single(notes));
        Assert.Contains("403", notes[0]);
        Assert.Empty(destination.Calls);
    }

    [Fact]
    public void Cancelling_stops_before_the_next_release()
    {
        using var cts = new CancellationTokenSource();
        var destination = new FakeToolRunner(_ => { cts.Cancel(); return FakeToolRunner.Ok(); });

        Assert.Throws<OperationCanceledException>(
            () => Step(Releases(TwoReleases), destination).Run(Repo(), "alice", "bob", _work, cts.Token));

        Assert.Single(destination.Calls);
    }

    [Fact]
    public void Wrong_names_are_refused_before_anything_runs()
    {
        var step = Step(Releases(TwoReleases), new FakeToolRunner(_ => FakeToolRunner.Ok()));

        Assert.Throws<ArgumentException>(() => step.Run(Repo(), "alice", "alice", _work));
        Assert.Throws<ArgumentException>(() => step.Run(Repo(), "bad name", "bob", _work));
        Assert.Throws<ArgumentException>(
            () => step.Run(new MigrationRepo("../x", false, false, false, 1, null), "alice", "bob", _work));
    }
}
