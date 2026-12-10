using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Stars, followed users and gists: every gh call goes to fakes.</summary>
public sealed class MigrationAccountStepTests
{
    private sealed record Sent(string Verb, string Endpoint, string Body);

    private static string Body(IReadOnlyList<string> args)
        => args.Contains("--input") ? File.ReadAllText(args[args.ToList().IndexOf("--input") + 1]) : string.Empty;

    private const string Starred = "[[{\"full_name\":\"acme/tool\"},{\"full_name\":\"../evil\"},{\"full_name\":\"bob/lib\"}]]";
    private const string Following = "[[{\"login\":\"carol\"},{\"login\":\"dave\"}]]";
    private const string GistList = "[[{\"id\":\"g1\"},{\"id\":\"g2\"}]]";

    private const string GistOne =
        "{\"description\":\"Notes\",\"public\":true,\"files\":{\"a.txt\":{\"content\":\"hi\"},\"b.md\":{\"content\":\"# b\"}}}";

    private const string GistTwo = "{\"description\":null,\"public\":false,\"files\":{\"c.txt\":{\"content\":\"secret\"}}}";

    private static FakeToolRunner Source(
        string starred = Starred, string following = Following, string gists = GistList, Func<string, GitResult?>? answer = null)
        => new(args =>
        {
            var endpoint = args[3];
            if (answer?.Invoke(endpoint) is { } custom) return custom;
            if (endpoint.StartsWith("user/starred")) return FakeToolRunner.Ok(starred);
            if (endpoint.StartsWith("user/following")) return FakeToolRunner.Ok(following);
            if (endpoint.StartsWith("gists?")) return FakeToolRunner.Ok(gists);
            if (endpoint == "gists/g1") return FakeToolRunner.Ok(GistOne);
            if (endpoint == "gists/g2") return FakeToolRunner.Ok(GistTwo);
            return FakeToolRunner.Fail("not found");
        });

    private static FakeToolRunner Destination(List<Sent> sent, Func<Sent, GitResult?>? refuse = null)
        => new(args =>
        {
            var call = new Sent(args[2], args[3], Body(args));
            sent.Add(call);
            return refuse?.Invoke(call) ?? FakeToolRunner.Ok("{}");
        });

    private static MigrationAccountStep Step(FakeToolRunner source, FakeToolRunner destination)
        => new(new GhClient(source), new GhClient(destination), _ => { });

    [Fact]
    public void Stars_and_followed_users_are_copied_and_odd_names_are_skipped()
    {
        var sent = new List<Sent>();

        var notes = Step(Source(), Destination(sent)).Run("alice", "bob", new MigrationAccountOptions(Stars: true));

        Assert.Equal(new[] { "starred repositories: 2", "followed users: 2" }, notes);
        Assert.Equal(
            new[] { "user/starred/acme/tool", "user/starred/bob/lib", "user/following/carol", "user/following/dave" },
            sent.Select(s => s.Endpoint));
        Assert.All(sent, s => Assert.Equal("PUT", s.Verb));
    }

    [Fact]
    public void A_refused_star_is_not_counted_and_the_others_go_on()
    {
        var sent = new List<Sent>();
        var destination = Destination(sent, s => s.Endpoint == "user/starred/acme/tool" ? FakeToolRunner.Fail("HTTP 404") : null);

        var notes = Step(Source(), destination).Run("alice", "bob", new MigrationAccountOptions(Stars: true));

        Assert.Equal(new[] { "starred repositories: 1", "followed users: 2" }, notes);
        Assert.Contains(sent, s => s.Endpoint == "user/starred/bob/lib");
    }

    [Fact]
    public void A_refused_list_ends_the_stars_part_with_one_line()
    {
        var sent = new List<Sent>();
        var source = Source(answer: e => e.StartsWith("user/following") ? FakeToolRunner.Fail("HTTP 403") : null);

        var notes = Step(source, Destination(sent)).Run("alice", "bob", new MigrationAccountOptions(Stars: true));

        Assert.Equal("starred repositories: 2", notes[0]);
        Assert.StartsWith("stars / following: ", notes[1]);
        Assert.Equal(2, notes.Count);
    }

    [Fact]
    public void Gists_are_copied_with_description_visibility_and_files()
    {
        var sent = new List<Sent>();
        var saved = new List<string>();

        var notes = Step(Source(), Destination(sent)).Run(
            "alice", "bob", new MigrationAccountOptions(Gists: true), gistCopied: saved.Add);

        Assert.Equal(
            "gists copied: 2 (their edit history is not kept; gists copied in an earlier run are skipped)",
            Assert.Single(notes));
        Assert.Equal(new[] { "g1", "g2" }, saved);
        Assert.All(sent, s => Assert.Equal(("POST", "gists"), (s.Verb, s.Endpoint)));

        using var first = JsonDocument.Parse(sent[0].Body);
        Assert.Equal("Notes", first.RootElement.GetProperty("description").GetString());
        Assert.True(first.RootElement.GetProperty("public").GetBoolean());
        var files = first.RootElement.GetProperty("files");
        Assert.Equal("hi", files.GetProperty("a.txt").GetProperty("content").GetString());
        Assert.Equal("# b", files.GetProperty("b.md").GetProperty("content").GetString());

        using var second = JsonDocument.Parse(sent[1].Body);
        Assert.Equal(string.Empty, second.RootElement.GetProperty("description").GetString());
        Assert.False(second.RootElement.GetProperty("public").GetBoolean());
    }

    [Fact]
    public void Gists_copied_in_an_earlier_run_are_skipped()
    {
        var sent = new List<Sent>();
        var source = Source();

        var notes = Step(source, Destination(sent)).Run(
            "alice", "bob", new MigrationAccountOptions(Gists: true), new HashSet<string> { "g1" });

        Assert.StartsWith("gists copied: 1 ", Assert.Single(notes));
        Assert.Single(sent);
        Assert.DoesNotContain(source.Calls, c => c.Args.Contains("gists/g1"));
    }

    [Fact]
    public void A_refused_gist_gets_a_line_and_is_not_marked_as_copied()
    {
        var sent = new List<Sent>();
        var saved = new List<string>();
        var n = 0;
        var destination = Destination(sent, _ => ++n == 1 ? FakeToolRunner.Fail("HTTP 422") : null);

        var notes = Step(Source(), destination).Run(
            "alice", "bob", new MigrationAccountOptions(Gists: true), gistCopied: saved.Add);

        Assert.StartsWith("gist g1: ", notes[0]);
        Assert.StartsWith("gists copied: 1 ", notes[1]);
        Assert.Equal(new[] { "g2" }, saved);
    }

    [Fact]
    public void A_gist_file_that_was_cut_short_is_not_copied_half()
    {
        var sent = new List<Sent>();
        const string big = "{\"description\":\"Big\",\"public\":true,\"files\":{\"x.txt\":{\"content\":\"abc\",\"truncated\":true}}}";
        var source = Source(gists: "[[{\"id\":\"g1\"}]]", answer: e => e == "gists/g1" ? FakeToolRunner.Ok(big) : null);

        var notes = Step(source, Destination(sent)).Run("alice", "bob", new MigrationAccountOptions(Gists: true));

        Assert.Contains("x.txt", notes[0]);
        Assert.StartsWith("gist g1: ", notes[0]);
        Assert.StartsWith("gists copied: 0 ", notes[1]);
        Assert.Empty(sent);
    }

    [Fact]
    public void Nothing_chosen_makes_no_calls()
    {
        var sent = new List<Sent>();
        var source = Source();

        var notes = Step(source, Destination(sent)).Run("alice", "bob", new MigrationAccountOptions());

        Assert.Empty(notes);
        Assert.Empty(sent);
        Assert.Empty(source.Calls);
    }

    [Fact]
    public void Two_different_valid_accounts_are_needed()
    {
        var step = Step(Source(), Destination(new List<Sent>()));
        var both = new MigrationAccountOptions(true, true);

        Assert.Throws<ArgumentException>(() => step.Run("alice", "alice", both));
        Assert.Throws<ArgumentException>(() => step.Run("alice", "-bad-", both));
    }
}
