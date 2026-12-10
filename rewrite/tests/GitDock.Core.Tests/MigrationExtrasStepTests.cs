using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Wiki through real git with local folders; every GitHub call goes to fakes.</summary>
public sealed class MigrationExtrasStepTests : IDisposable
{
    private readonly TempRepo _temp = new();
    private readonly string _destination;
    private readonly string _work;

    public MigrationExtrasStepTests()
    {
        var root = Path.GetDirectoryName(_temp.Path)!;
        _destination = Path.Combine(root, "wiki-new.git");
        _work = Path.Combine(root, "tmp");
        Directory.CreateDirectory(_destination);
        Directory.CreateDirectory(_work);
        _temp.GitIn(_destination, "init", "--bare");

        _temp.Commit("Home.md", "welcome");
        _temp.ConnectOrigin("main");
    }

    public void Dispose() => _temp.Dispose();

    private static MigrationRepo Repo(bool wiki = true, bool pages = false, bool archived = false, string name = "app")
        => new(name, false, false, archived, 1, null) { HasWiki = wiki, HasPages = pages };

    private MigrationExtrasStep Step(FakeToolRunner source, FakeToolRunner destination, string? wikiSource = null,
        string? wikiDestination = null)
        => new(_temp.Runner, _temp.Runner, new GhClient(source), new GhClient(destination),
            (owner, _) => owner == "alice" ? wikiSource ?? _temp.RemotePath : wikiDestination ?? _destination);

    private static string Endpoint(IReadOnlyList<string> args) => args[3];

    private static string Verb(IReadOnlyList<string> args) => args[2];

    private static string Body(IReadOnlyList<string> args) => File.ReadAllText(args[args.ToList().IndexOf("--input") + 1]);

    private static FakeToolRunner Silent() => new(_ => FakeToolRunner.Ok("{}"));

    /// <summary>A fake that also keeps what was sent as the body of each call (the file is gone after the call).</summary>
    private static FakeToolRunner Recording(List<string> bodies, Func<IReadOnlyList<string>, GitResult>? answer = null)
        => new(args =>
        {
            bodies.Add(args.Contains("--input") ? Body(args) : string.Empty);
            return answer?.Invoke(args) ?? FakeToolRunner.Ok("{}");
        });

    // ---- wiki ----

    [Fact]
    public void Wiki_is_copied_with_its_history()
    {
        var notes = Step(Silent(), Silent()).CopyWiki(Repo(), "alice", "bob", _work);

        Assert.Equal("wiki: copied", Assert.Single(notes));
        Assert.Equal(_temp.Git("rev-parse", "main"), _temp.GitIn(_destination, "rev-parse", "main"));
    }

    [Fact]
    public void Wiki_that_cannot_be_downloaded_is_reported_as_none_to_copy()
    {
        var step = Step(Silent(), Silent(), wikiSource: Path.Combine(_work, "missing"));

        Assert.Equal("wiki: none to copy", Assert.Single(step.CopyWiki(Repo(), "alice", "bob", _work)));
    }

    [Fact]
    public void Wiki_that_cannot_be_uploaded_tells_what_to_do()
    {
        var step = Step(Silent(), Silent(), wikiDestination: Path.Combine(_work, "missing"));

        var note = Assert.Single(step.CopyWiki(Repo(), "alice", "bob", _work));

        Assert.StartsWith("wiki: NOT copied.", note);
        Assert.Contains("Overwrite", note);
    }

    // ---- labels ----

    [Fact]
    public void Labels_are_created_and_existing_ones_are_not_counted()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Ok(
            "[[{\"name\":\"bug\",\"color\":\"d73a4a\",\"description\":\"Broken\"},"
            + "{\"name\":\"idea\",\"color\":\"00ff00\",\"description\":null}]]"));
        var bodies = new List<string>();
        var destination = new FakeToolRunner(args =>
        {
            bodies.Add(Body(args));
            return bodies.Count == 2 ? FakeToolRunner.Fail("already_exists") : FakeToolRunner.Ok("{}");
        });

        var notes = Step(source, destination).CopyLabels(Repo(), "alice", "bob");

        Assert.Equal("labels: 1 created", Assert.Single(notes));
        Assert.Equal("repos/alice/app/labels?per_page=100", Endpoint(source.Calls.Single().Args));
        Assert.All(destination.Calls, c => Assert.Equal("repos/bob/app/labels", Endpoint(c.Args)));
        using var first = JsonDocument.Parse(bodies[0]);
        Assert.Equal("d73a4a", first.RootElement.GetProperty("color").GetString());
        using var second = JsonDocument.Parse(bodies[1]);
        Assert.Equal("", second.RootElement.GetProperty("description").GetString());
    }

    [Fact]
    public void Labels_that_cannot_be_read_are_reported_not_thrown()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403"));

        var note = Assert.Single(Step(source, Silent()).CopyLabels(Repo(), "alice", "bob"));

        Assert.StartsWith("labels: ", note);
        Assert.Contains("403", note);
    }

    // ---- variables and secrets ----

    private static FakeToolRunner VariableSource() => new(args =>
        Endpoint(args).Contains("/actions/variables")
            ? FakeToolRunner.Ok("[{\"total_count\":3,\"variables\":[{\"name\":\"A\",\"value\":\"1\"},"
                + "{\"name\":\"B_2\",\"value\":\"x\"},{\"name\":\"bad name\",\"value\":\"y\"}]}]")
            : FakeToolRunner.Ok("[{\"total_count\":2,\"secrets\":[{\"name\":\"TOKEN\"},{\"name\":\"KEY\"}]}]"));

    [Fact]
    public void Variables_are_copied_and_secrets_are_only_listed_by_name()
    {
        var destination = new FakeToolRunner(args =>
            Verb(args) == "POST" && Endpoint(args).EndsWith("variables") && Body(args).Contains("\"B_2\"")
                ? FakeToolRunner.Fail("HTTP 409 already exists")
                : FakeToolRunner.Ok("{}"));

        var notes = Step(VariableSource(), destination).CopyVariables(Repo(), "alice", "bob");

        Assert.Equal(new[]
        {
            "variables: 2 of 3 copied",
            "SECRETS to re-enter by hand (GitHub never reveals secret values): TOKEN, KEY",
        }, notes);
        var calls = destination.Calls.Select(c => Verb(c.Args) + " " + Endpoint(c.Args)).ToList();
        Assert.Equal(new[]
        {
            "POST repos/bob/app/actions/variables",
            "POST repos/bob/app/actions/variables",
            "PATCH repos/bob/app/actions/variables/B_2",
        }, calls);
    }

    [Fact]
    public void Nothing_to_report_when_there_are_no_variables_or_secrets()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Ok("[{\"total_count\":0}]"));
        var destination = Silent();

        Assert.Empty(Step(source, destination).CopyVariables(Repo(), "alice", "bob"));
        Assert.Empty(destination.Calls);
    }

    [Fact]
    public void Variables_that_cannot_be_read_are_skipped_quietly()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403"));

        Assert.Empty(Step(source, Silent()).CopyVariables(Repo(), "alice", "bob"));
    }

    // ---- collaborators ----

    [Fact]
    public void Collaborators_are_invited_with_their_role_but_never_the_two_accounts_or_bad_names()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Ok(
            "[[{\"login\":\"alice\",\"role_name\":\"admin\"},{\"login\":\"bob\",\"role_name\":\"admin\"},"
            + "{\"login\":\"carol\",\"role_name\":\"read\"},{\"login\":\"dave\",\"role_name\":\"maintain\"},"
            + "{\"login\":\"eve\",\"role_name\":\"write\"},{\"login\":\"../x\",\"role_name\":\"admin\"}]]"));
        var sent = new List<string>();
        var destination = Recording(sent, args =>
            Endpoint(args).EndsWith("/dave") ? FakeToolRunner.Fail("HTTP 422") : FakeToolRunner.Ok("{}"));

        var notes = Step(source, destination).CopyCollaborators(Repo(), "alice", "bob");

        Assert.Equal("collaborators: 2 invited", Assert.Single(notes));
        Assert.Equal("repos/alice/app/collaborators?affiliation=direct&per_page=100", Endpoint(source.Calls.Single().Args));
        Assert.Equal(new[]
        {
            "repos/bob/app/collaborators/carol", "repos/bob/app/collaborators/dave", "repos/bob/app/collaborators/eve",
        }, destination.Calls.Select(c => Endpoint(c.Args)));
        using var carol = JsonDocument.Parse(sent[0]);
        Assert.Equal("pull", carol.RootElement.GetProperty("permission").GetString());
        using var eve = JsonDocument.Parse(sent[2]);
        Assert.Equal("push", eve.RootElement.GetProperty("permission").GetString());
    }

    [Theory]
    [InlineData("read", "pull")]
    [InlineData("triage", "triage")]
    [InlineData("write", "push")]
    [InlineData("maintain", "maintain")]
    [InlineData("admin", "admin")]
    [InlineData("custom-role", "push")]
    [InlineData(null, "push")]
    public void Role_names_become_invitation_permissions(string? role, string permission)
        => Assert.Equal(permission, MigrationExtrasStep.Permission(role));

    [Fact]
    public void Collaborators_that_cannot_be_read_are_reported_not_thrown()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403"));

        var note = Assert.Single(Step(source, Silent()).CopyCollaborators(Repo(), "alice", "bob"));

        Assert.StartsWith("collaborators: ", note);
    }

    // ---- Pages ----

    [Fact]
    public void Pages_are_switched_on_with_the_same_branch_and_folder()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Ok("{\"source\":{\"branch\":\"gh-pages\",\"path\":\"/docs\"}}"));
        var sent = new List<string>();
        var destination = Recording(sent);

        var notes = Step(source, destination).CopyPages(Repo(pages: true), "alice", "bob");

        Assert.Equal("website (Pages): switched on", Assert.Single(notes));
        var call = destination.Calls.Single().Args;
        Assert.Equal("POST", Verb(call));
        Assert.Equal("repos/bob/app/pages", Endpoint(call));
        using var body = JsonDocument.Parse(sent.Single());
        Assert.Equal("gh-pages", body.RootElement.GetProperty("source").GetProperty("branch").GetString());
        Assert.Equal("/docs", body.RootElement.GetProperty("source").GetProperty("path").GetString());
    }

    [Fact]
    public void Pages_that_cannot_be_switched_on_are_reported()
    {
        var destination = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 422: no branch"));

        var note = Assert.Single(Step(Silent(), destination).CopyPages(Repo(pages: true), "alice", "bob"));

        Assert.StartsWith("website (Pages): not switched on (", note);
        Assert.Contains("422", note);
    }

    // ---- archive ----

    [Fact]
    public void An_archived_original_gives_an_archived_copy()
    {
        var destination = Silent();

        var notes = Step(Silent(), destination).Archive(Repo(archived: true), "alice", "bob");

        Assert.Equal("archived, like the original", Assert.Single(notes));
        Assert.Equal("PATCH", Verb(destination.Calls.Single().Args));
        Assert.Equal("repos/bob/app", Endpoint(destination.Calls.Single().Args));
    }

    [Fact]
    public void A_repository_that_is_not_archived_is_left_alone()
    {
        var destination = Silent();

        Assert.Empty(Step(Silent(), destination).Archive(Repo(), "alice", "bob"));
        Assert.Empty(destination.Calls);
    }

    // ---- Run ----

    [Fact]
    public void Run_does_only_what_was_chosen_in_the_order_of_the_old_app()
    {
        var source = new FakeToolRunner(args =>
            Endpoint(args).Contains("/pages") ? FakeToolRunner.Ok("{\"source\":{\"branch\":\"main\",\"path\":\"/\"}}")
            : FakeToolRunner.Ok("[]"));
        var destination = Silent();

        var notes = Step(source, destination).Run(Repo(pages: true), "alice", "bob", _work,
            new MigrationExtraOptions(Wiki: true, Labels: true, Collaborators: true, Pages: true));

        Assert.Equal(new[] { "wiki: copied", "labels: 0 created", "collaborators: 0 invited", "website (Pages): switched on" }, notes);
        Assert.DoesNotContain(source.Calls, c => Endpoint(c.Args).Contains("actions"));
    }

    [Fact]
    public void Run_skips_wiki_and_pages_the_repository_does_not_have()
    {
        var source = Silent();

        var notes = Step(source, Silent()).Run(Repo(wiki: false), "alice", "bob", _work,
            new MigrationExtraOptions(Wiki: true, Pages: true));

        Assert.Empty(notes);
        Assert.Empty(source.Calls);
    }

    [Theory]
    [InlineData("alice", "alice", "app")]
    [InlineData("alice", "bob", "..")]
    [InlineData("alice", "bob", "a/b")]
    [InlineData("alice", "../bob", "app")]
    public void Bad_input_is_refused_before_anything_is_called(string from, string to, string name)
    {
        var source = Silent();
        var destination = Silent();
        var step = Step(source, destination);
        var all = new MigrationExtraOptions(true, true, true, true, true);

        Assert.Throws<ArgumentException>(() => step.Run(Repo(name: name, pages: true), from, to, _work, all));
        Assert.Throws<ArgumentException>(() => step.Archive(Repo(name: name, archived: true), from, to));
        Assert.Empty(source.Calls);
        Assert.Empty(destination.Calls);
    }
}
