using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GhApiTests
{
    // ---- Api ----

    [Fact]
    public void Api_without_a_body_sends_method_and_address_and_returns_the_answer()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("{\"id\":5}"));

        var answer = new GhClient(runner).Api("get", "orgs/club/teams/club-leads");

        Assert.Equal("{\"id\":5}", answer);
        Assert.Equal(
            new[] { "api", "--method", "GET", "orgs/club/teams/club-leads", "--hostname", "github.com" },
            runner.Calls.Single().Args);
    }

    [Fact]
    public void Api_with_a_body_hands_it_over_as_a_file_and_removes_it_afterwards()
    {
        string? file = null;
        string? seen = null;
        var runner = new FakeToolRunner(args =>
        {
            file = args[args.ToList().IndexOf("--input") + 1];
            seen = File.ReadAllText(file);
            return FakeToolRunner.Ok();
        });

        new GhClient(runner).Api("PUT", "orgs/club/teams/club-leads/memberships/sam", "{\"role\":\"member\"}");

        Assert.Equal("{\"role\":\"member\"}", seen);
        Assert.False(File.Exists(file));
        var args2 = runner.Calls.Single().Args;
        Assert.Equal(new[] { "api", "--method", "PUT", "orgs/club/teams/club-leads/memberships/sam", "--hostname", "github.com", "--input" }, args2.Take(7));
    }

    [Fact]
    public void Api_throws_with_the_address_and_githubs_words_when_refused()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403: Must have admin rights")));

        var ex = Assert.Throws<GitException>(() => gh.Api("PUT", "repos/club/app/branches/main/protection", "{}"));

        Assert.Contains("GitHub call PUT repos/club/app/branches/main/protection failed", ex.Message);
        Assert.Contains("Must have admin rights", ex.Message);
    }

    [Fact]
    public void Api_removes_the_body_file_even_when_refused()
    {
        string? file = null;
        var runner = new FakeToolRunner(args =>
        {
            file = args[args.ToList().IndexOf("--input") + 1];
            return FakeToolRunner.Fail("HTTP 422");
        });

        Assert.Throws<GitException>(() => new GhClient(runner).Api("POST", "orgs/club/teams", "{}"));

        Assert.False(File.Exists(file));
    }

    // ---- TryApi ----

    [Fact]
    public void TryApi_gives_null_when_refused_and_the_answer_otherwise()
    {
        var refused = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 404: Not Found")));
        var fine = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok("{}")));
        var empty = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Ok()));

        Assert.Null(refused.TryApi("GET", "orgs/club/teams/none"));
        Assert.Equal("{}", fine.TryApi("GET", "orgs/club/teams/club-leads"));
        Assert.Equal("", empty.TryApi("DELETE", "orgs/club/teams/club-leads/memberships/sam"));
    }

    // ---- ApiList / TryApiList / ParseList ----

    [Fact]
    public void ApiList_asks_for_every_page_and_flattens_them()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("[[{\"login\":\"a\"},{\"login\":\"b\"}],[{\"login\":\"c\"}]]"));

        var list = new GhClient(runner).ApiList("orgs/club/members?per_page=100");

        Assert.Equal(new[] { "a", "b", "c" }, list.Select(x => x.GetProperty("login").GetString()));
        Assert.Equal(
            new[] { "api", "--paginate", "--slurp", "orgs/club/members?per_page=100", "--hostname", "github.com" },
            runner.Calls.Single().Args);
    }

    [Fact]
    public void ApiList_throws_when_refused_but_TryApiList_gives_an_empty_list()
    {
        var gh = new GhClient(new FakeToolRunner(_ => FakeToolRunner.Fail("HTTP 403")));

        Assert.Throws<GitException>(() => gh.ApiList("orgs/club/invitations"));
        Assert.Empty(gh.TryApiList("orgs/club/invitations"));
    }

    [Fact]
    public void ParseList_items_stay_valid_after_parsing()
    {
        var list = GhClient.ParseList("[[{\"name\":\"x\"}]]");

        Assert.Equal("x", Assert.Single(list).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("[]")]
    [InlineData("[[]]")]
    [InlineData("{\"message\":\"x\"}")]
    public void ParseList_gives_an_empty_list_when_there_are_no_items(string? json)
        => Assert.Empty(GhClient.ParseList(json));

    [Fact]
    public void ParseList_understands_a_plain_list_of_items_too()
    {
        var list = GhClient.ParseList("[{\"id\":1},{\"id\":2}]");

        Assert.Equal(new[] { 1, 2 }, list.Select(x => x.GetProperty("id").GetInt32()));
    }
}
