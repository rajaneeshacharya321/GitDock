using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ReleaseActionsTests
{
    private sealed class Fake(string output = "", int code = 0, string error = "") : IToolRunner
    {
        public List<string> Calls { get; } = [];
        public List<string> NotesSeen { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            var args = arguments.ToList();
            Calls.Add(string.Join(' ', args));
            var i = args.IndexOf("--notes-file");
            if (i >= 0) NotesSeen.Add(File.ReadAllText(args[i + 1]));
            return new GitResult(code, output, error);
        }
    }

    [Fact]
    public void List_names_the_kind_and_hides_a_missing_date()
    {
        var gh = new Fake("""
            [{"tagName":"v1.0.0","name":"First","publishedAt":"2026-01-02T10:00:00Z","isDraft":false,"isPrerelease":false},
             {"tagName":"v1.1.0","name":"","publishedAt":"0001-01-01T00:00:00Z","isDraft":true,"isPrerelease":false},
             {"tagName":"v2.0.0-rc1","name":"RC","publishedAt":"2026-02-02T10:00:00Z","isDraft":false,"isPrerelease":true}]
            """);

        var list = new ReleaseActions(gh).List("me/app");

        Assert.True(list.Ok);
        Assert.Equal("release list -R me/app --limit 60 --json tagName,name,publishedAt,isDraft,isPrerelease", gh.Calls.Single());
        Assert.Equal(new[] { "Release", "Draft", "Pre-release" }, list.Releases.Select(r => r.Kind));
        Assert.Equal("", list.Releases[1].Published);
        Assert.NotEqual("", list.Releases[0].Published);
        Assert.Equal("v1.0.0 - First", list.Releases[0].Line);
        Assert.Equal("v1.1.0", list.Releases[1].Line);
    }

    [Fact]
    public void List_reports_a_failure_or_a_bad_answer()
    {
        Assert.False(new ReleaseActions(new Fake("", 1, "no")).List("me/app").Ok);
        Assert.False(new ReleaseActions(new Fake("nope")).List("me/app").Ok);
    }

    [Theory]
    [InlineData("v1.2.3,v1.10.0,v1.9.9", "v1.10.1")]
    [InlineData("1.0.0,build-4,latest", "1.0.1")]
    [InlineData("", "v1.0.0")]
    [InlineData("nightly,build-3", "v1.0.0")]
    [InlineData("v2.0.0,1.9.9", "v2.0.1")]
    public void NextTag_raises_the_highest_version(string tags, string expected)
        => Assert.Equal(expected, ReleaseActions.NextTag(tags.Split(',', StringSplitOptions.RemoveEmptyEntries)));

    [Theory]
    [InlineData("v1.0.0", null)]
    [InlineData("", "Enter a version tag.")]
    [InlineData("  ", "Enter a version tag.")]
    [InlineData("-x", "That version tag is not valid. Use letters, numbers, dots and dashes, like v1.2.0.")]
    [InlineData("v 1", "That version tag is not valid. Use letters, numbers, dots and dashes, like v1.2.0.")]
    public void CheckTag_finds_the_problem(string tag, string? expected)
        => Assert.Equal(expected, ReleaseActions.CheckTag(tag));

    [Fact]
    public void Create_builds_the_command_and_removes_the_notes_file()
    {
        var file = Path.Combine(Path.GetTempPath(), "gitdock-rel-" + Guid.NewGuid().ToString("N") + ".apk");
        File.WriteAllText(file, "x");
        try
        {
            var gh = new Fake();
            var form = new ReleaseForm(" v1.0.1 ", " Title ", "Line one\r\nLine two", true, true, true);

            var result = new ReleaseActions(gh).Create("me/app", form, [file]);

            Assert.True(result.Ok);
            var call = gh.Calls.Single();
            Assert.StartsWith($"release create v1.0.1 {file} -R me/app --title Title --notes-file ", call);
            Assert.EndsWith(" --generate-notes --draft --prerelease", call);
            Assert.Equal("Line one\nLine two", gh.NotesSeen.Single());
            var notesPath = call.Split(' ')[call.Split(' ').ToList().IndexOf("--notes-file") + 1];
            Assert.False(File.Exists(notesPath));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Create_without_notes_sends_a_blank_note_unless_notes_are_generated()
    {
        var gh = new Fake();
        var releases = new ReleaseActions(gh);

        releases.Create("me/app", new ReleaseForm("v1", "", "", false, false, false), []);
        releases.Create("me/app", new ReleaseForm("v2", "", "  ", true, false, false), []);

        Assert.Equal("release create v1 -R me/app --notes  ", gh.Calls[0]);
        Assert.Equal("release create v2 -R me/app --generate-notes", gh.Calls[1]);
    }

    [Fact]
    public void Create_refuses_a_bad_tag_or_a_missing_file_without_calling_gh()
    {
        var gh = new Fake();
        var releases = new ReleaseActions(gh);

        Assert.False(releases.Create("me/app", new ReleaseForm("", "", "", false, false, false), []).Ok);
        Assert.False(releases.Create("me/app", new ReleaseForm("v1", "", "", false, false, false), ["/no/such/file.apk"]).Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void Details_reads_title_notes_and_flags()
    {
        var gh = new Fake("""{"name":"First","body":"Hello","isDraft":true,"isPrerelease":false}""");

        var d = new ReleaseActions(gh).Details("me/app", "v1.0.0");

        Assert.True(d.Ok);
        Assert.Equal("release view v1.0.0 -R me/app --json name,body,isDraft,isPrerelease", gh.Calls.Single());
        Assert.Equal(("First", "Hello", true, false), (d.Title, d.Notes, d.Draft, d.Prerelease));
        Assert.False(new ReleaseActions(new Fake("nope")).Details("me/app", "v1").Ok);
        Assert.False(new ReleaseActions(new Fake()).Details("me/app", "-x").Ok);
    }

    [Fact]
    public void Edit_sends_flags_as_true_or_false()
    {
        var gh = new Fake();

        var result = new ReleaseActions(gh).Edit("me/app", "v1.0.0", "New title", "Notes", false, true);

        Assert.True(result.Ok);
        var call = gh.Calls.Single();
        Assert.StartsWith("release edit v1.0.0 -R me/app --title New title --notes-file ", call);
        Assert.EndsWith(" --draft=false --prerelease=true", call);
        Assert.Equal("Notes", gh.NotesSeen.Single());
    }

    [Fact]
    public void Upload_replaces_same_named_files_and_needs_a_file()
    {
        var file = Path.Combine(Path.GetTempPath(), "gitdock-up-" + Guid.NewGuid().ToString("N") + ".zip");
        File.WriteAllText(file, "x");
        try
        {
            var gh = new Fake();
            var releases = new ReleaseActions(gh);

            Assert.False(releases.Upload("me/app", "v1", []).Ok);
            Assert.True(releases.Upload("me/app", "v1", [file]).Ok);
            Assert.Equal($"release upload v1 -R me/app --clobber {file}", gh.Calls.Single());
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Download_never_reuses_a_folder()
    {
        var root = Path.Combine(Path.GetTempPath(), "gitdock-rd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "app", "release-v1.0.0"));
        try
        {
            var gh = new Fake();
            var folder = ReleaseActions.FreeFolder(root, "me/app", "v1.0.0");

            Assert.Equal(Path.Combine(root, "app", "release-v1.0.0-2"), folder);
            Assert.True(new ReleaseActions(gh).Download("me/app", "v1.0.0", folder).Ok);
            Assert.Equal($"release download v1.0.0 -R me/app -D {folder} --clobber", gh.Calls.Single());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Delete_removes_the_tag_too()
    {
        var gh = new Fake();

        Assert.True(new ReleaseActions(gh).Delete("me/app", "v1.0.0").Ok);
        Assert.Equal("release delete v1.0.0 -R me/app --yes --cleanup-tag", gh.Calls.Single());
        Assert.False(new ReleaseActions(gh).Delete("me/app", "-rf").Ok);
        Assert.Single(gh.Calls);
    }

    [Fact]
    public void OldBuildTags_keeps_the_newest_by_number_not_by_text()
    {
        var tags = new[] { "build-9", "build-10", "v1.0.0", "build-2", "build-11", "build-x" };

        Assert.Equal(new[] { "build-9", "build-2" }, ReleaseActions.OldBuildTags(tags, 2));
        Assert.Empty(ReleaseActions.OldBuildTags(tags, 4));
        Assert.Equal(4, ReleaseActions.OldBuildTags(tags, 0).Count);
    }

    [Fact]
    public void FindOldBuilds_deletes_nothing_and_says_when_there_is_nothing_to_do()
    {
        var gh = new Fake("""[{"tagName":"build-1"},{"tagName":"build-2"},{"tagName":"v1"}]""");
        var releases = new ReleaseActions(gh);

        var few = releases.FindOldBuilds("me/app", 3);
        var some = releases.FindOldBuilds("me/app", 1);

        Assert.Empty(few.Tags);
        Assert.Equal("Only 2 build releases exist - nothing to delete.", few.Message);
        Assert.Equal(new[] { "build-1" }, some.Tags);
        Assert.All(gh.Calls, c => Assert.StartsWith("release list -R me/app --limit 300", c));
    }

    [Fact]
    public void DeleteAll_goes_on_after_one_failure()
    {
        var calls = new List<string>();
        var runner = new Func<string, GitResult>(tag => tag == "build-2" ? new(1, "", "locked") : new(0, "", ""));
        var gh = new Scripted(a => { calls.Add(a); return runner(a.Split(' ')[2]); });

        var result = new ReleaseActions(gh).DeleteAll("me/app", ["build-1", "build-2", "build-3"]);

        Assert.Equal(2, result.Deleted);
        Assert.Single(result.Failures);
        Assert.StartsWith("build-2:", result.Failures[0]);
        Assert.Equal(3, calls.Count);
    }

    [Fact]
    public void DeleteAll_stops_when_cancelled()
    {
        var gh = new Fake();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => new ReleaseActions(gh).DeleteAll("me/app", ["build-1"], null, cts.Token));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void Link_escapes_the_tag_and_falls_back_to_the_list()
    {
        Assert.Equal("https://github.com/me/app/releases/tag/v1.0.0%2Bbeta", ReleaseActions.Link("me/app", "v1.0.0+beta"));
        Assert.Equal("https://github.com/me/app/releases", ReleaseActions.Link("me/app", null));
    }

    private sealed class Scripted(Func<string, GitResult> answer) : IToolRunner
    {
        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
            => answer(string.Join(' ', arguments));
    }
}
