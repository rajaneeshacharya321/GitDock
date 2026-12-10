using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Issues and pull requests as records: every gh call goes to fakes.</summary>
public sealed class MigrationIssuesStepTests
{
    private sealed record Sent(string Verb, string Endpoint, string Body);

    private static MigrationRepo Repo(string name = "app") => new(name, false, false, false, 1, null);

    private static string Body(IReadOnlyList<string> args)
        => args.Contains("--input") ? File.ReadAllText(args[args.ToList().IndexOf("--input") + 1]) : string.Empty;

    private const string Items =
        "[[{\"number\":1,\"title\":\"Crash\",\"body\":\"Ping @dave\",\"state\":\"closed\",\"comments\":1,"
        + "\"created_at\":\"2024-01-02T03:04:00Z\",\"html_url\":\"https://github.com/alice/app/issues/1\","
        + "\"user\":{\"login\":\"carol\"},\"labels\":[{\"name\":\"bug\"}]},"
        + "{\"number\":2,\"title\":\"Add search\",\"body\":null,\"state\":\"open\",\"comments\":0,"
        + "\"created_at\":\"2024-02-02T03:04:00Z\",\"html_url\":\"https://github.com/alice/app/pull/2\","
        + "\"user\":{\"login\":\"dave\"},\"labels\":[],\"pull_request\":{\"url\":\"x\"}}]]";

    private const string OneComment =
        "[[{\"user\":{\"login\":\"erin\"},\"created_at\":\"2024-01-03T10:00:00Z\",\"body\":\"Me too @carol\"}]]";

    private static FakeToolRunner Source(string items = Items, string comments = OneComment)
        => new(args => args[0] == "api"
            ? FakeToolRunner.Ok(args[3].Contains("/comments") ? comments : items)
            : FakeToolRunner.Ok());

    private static FakeToolRunner Destination(List<Sent> sent, Func<Sent, GitResult?>? refuse = null)
    {
        var next = 100;
        return new FakeToolRunner(args =>
        {
            var call = new Sent(args[2], args[3], Body(args));
            sent.Add(call);
            if (refuse?.Invoke(call) is { } refused) return refused;
            return call.Endpoint.EndsWith("/issues") ? FakeToolRunner.Ok($"{{\"number\":{next++}}}") : FakeToolRunner.Ok("{}");
        });
    }

    private static MigrationIssuesStep Step(FakeToolRunner source, FakeToolRunner destination)
        => new(new GhClient(source), new GhClient(destination), _ => { });

    private static readonly MigrationIssueOptions Both = new(true, true);

    [Fact]
    public void Issue_is_copied_with_header_labels_comment_and_closed_state()
    {
        var sent = new List<Sent>();

        var notes = Step(Source(), Destination(sent)).Run(Repo(), "alice", "bob", Both);

        Assert.Equal("issues: 1 copied; pull requests (as records): 1", Assert.Single(notes));
        var issue = sent.Single(s => s.Endpoint == "repos/bob/app/issues" && s.Body.Contains("Crash"));
        using var doc = JsonDocument.Parse(issue.Body);
        Assert.Equal("Crash", doc.RootElement.GetProperty("title").GetString());
        Assert.Equal(new[] { "bug" }, doc.RootElement.GetProperty("labels").EnumerateArray().Select(l => l.GetString()));
        Assert.Equal(
            "> Copied from **alice/app#1** (issue) - originally opened by @\u200Bcarol on 2024-01-02 03:04 UTC\n"
            + "> https://github.com/alice/app/issues/1\n\nPing @\u200Bdave",
            doc.RootElement.GetProperty("body").GetString());

        var comment = sent.Single(s => s.Endpoint == "repos/bob/app/issues/100/comments");
        using var commentDoc = JsonDocument.Parse(comment.Body);
        Assert.Equal(
            "**@\u200Berin** commented on 2024-01-03 10:00 UTC:\n\nMe too @\u200Bcarol",
            commentDoc.RootElement.GetProperty("body").GetString());

        var closed = sent.Single(s => s.Verb == "PATCH");
        Assert.Equal("repos/bob/app/issues/100", closed.Endpoint);
        Assert.Contains("closed", closed.Body);
    }

    [Fact]
    public void Pull_request_becomes_an_issue_with_prefix_and_label()
    {
        var sent = new List<Sent>();

        Step(Source(), Destination(sent)).Run(Repo(), "alice", "bob", Both);

        var label = sent.First();
        Assert.Equal("repos/bob/app/labels", label.Endpoint);
        Assert.Contains("migrated-pr", label.Body);
        var pr = sent.Single(s => s.Endpoint == "repos/bob/app/issues" && s.Body.Contains("[PR #2]"));
        using var doc = JsonDocument.Parse(pr.Body);
        Assert.Equal("[PR #2] Add search", doc.RootElement.GetProperty("title").GetString());
        Assert.Equal(new[] { "migrated-pr" }, doc.RootElement.GetProperty("labels").EnumerateArray().Select(l => l.GetString()));
        Assert.Contains("(pull request)", doc.RootElement.GetProperty("body").GetString());
        Assert.DoesNotContain(sent, s => s.Verb == "PATCH" && s.Endpoint.EndsWith("/101"));
    }

    [Fact]
    public void Only_the_chosen_kind_is_copied()
    {
        var sent = new List<Sent>();

        var notes = Step(Source(), Destination(sent)).Run(Repo(), "alice", "bob", new MigrationIssueOptions(Issues: true));

        Assert.Equal("issues: 1 copied; pull requests (as records): 0", Assert.Single(notes));
        Assert.DoesNotContain(sent, s => s.Endpoint.EndsWith("/labels"));
        Assert.DoesNotContain(sent, s => s.Body.Contains("[PR #"));

        sent.Clear();
        var notes2 = Step(Source(), Destination(sent)).Run(Repo(), "alice", "bob", new MigrationIssueOptions(PullRequests: true));

        Assert.Equal("issues: 0 copied; pull requests (as records): 1", Assert.Single(notes2));
        Assert.DoesNotContain(sent, s => s.Body.Contains("Crash"));
    }

    [Fact]
    public void Nothing_chosen_means_no_call_at_all()
    {
        var source = Source();
        var destination = new FakeToolRunner(_ => FakeToolRunner.Ok("{}"));

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", new MigrationIssueOptions());

        Assert.Empty(notes);
        Assert.Empty(source.Calls);
        Assert.Empty(destination.Calls);
    }

    [Fact]
    public void Items_are_asked_for_oldest_first_with_all_states()
    {
        var source = Source();

        Step(source, Destination(new List<Sent>())).Run(Repo(), "alice", "bob", Both);

        Assert.Equal("repos/alice/app/issues?state=all&per_page=100&sort=created&direction=asc", source.Calls[0].Args[3]);
        Assert.Contains(source.Calls, c => c.Args[3] == "repos/alice/app/issues/1/comments?per_page=100");
        Assert.DoesNotContain(source.Calls, c => c.Args[3].Contains("/issues/2/comments"));
    }

    [Fact]
    public void Existing_pull_request_label_does_not_stop_the_copy()
    {
        var sent = new List<Sent>();
        var destination = Destination(sent, s => s.Endpoint.EndsWith("/labels") ? FakeToolRunner.Fail("already_exists") : null);

        var notes = Step(Source(), destination).Run(Repo(), "alice", "bob", Both);

        Assert.Equal("issues: 1 copied; pull requests (as records): 1", Assert.Single(notes));
    }

    [Fact]
    public void Refusal_ends_the_step_with_one_line_and_keeps_what_was_copied()
    {
        var sent = new List<Sent>();
        var destination = Destination(sent, s => s.Body.Contains("[PR #2]") ? FakeToolRunner.Fail("HTTP 422") : null);

        var notes = Step(Source(), destination).Run(Repo(), "alice", "bob", Both);

        var line = Assert.Single(notes);
        Assert.StartsWith("issues / pull requests: ", line);
        Assert.Contains("422", line);
        Assert.Contains(sent, s => s.Body.Contains("Crash"));
    }

    [Fact]
    public void Issues_that_cannot_be_listed_are_reported_not_thrown()
    {
        var source = new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403"));
        var destination = new FakeToolRunner(_ => FakeToolRunner.Ok("{}"));

        var notes = Step(source, destination).Run(Repo(), "alice", "bob", Both);

        Assert.StartsWith("issues / pull requests: ", Assert.Single(notes));
        Assert.Contains("403", notes[0]);
        Assert.Empty(destination.Calls);
    }

    [Fact]
    public void Answer_without_a_number_is_reported()
    {
        var destination = new FakeToolRunner(_ => FakeToolRunner.Ok("{}"));

        var notes = Step(Source(), destination).Run(Repo(), "alice", "bob", new MigrationIssueOptions(Issues: true));

        Assert.StartsWith("issues / pull requests: ", Assert.Single(notes));
    }

    [Fact]
    public void Cancelling_stops_before_the_next_item()
    {
        using var cts = new CancellationTokenSource();
        var sent = new List<Sent>();
        var destination = Destination(sent, _ => { cts.Cancel(); return null; });

        Assert.Throws<OperationCanceledException>(
            () => Step(Source(), destination).Run(Repo(), "alice", "bob", new MigrationIssueOptions(Issues: true), cts.Token));

        Assert.DoesNotContain(sent, s => s.Body.Contains("[PR #2]"));
    }

    [Fact]
    public void Wrong_names_are_refused_before_anything_runs()
    {
        var step = Step(Source(), new FakeToolRunner(_ => FakeToolRunner.Ok("{}")));

        Assert.Throws<ArgumentException>(() => step.Run(Repo(), "alice", "alice", Both));
        Assert.Throws<ArgumentException>(() => step.Run(Repo(), "bad name", "bob", Both));
        Assert.Throws<ArgumentException>(() => step.Run(Repo("../x"), "alice", "bob", Both));
    }
}
