using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ClubPeopleTests
{
    private static ClubClient Client(GitHubScript script) => new(new GhClient(script.Runner));

    private static string Page(params string[] logins)
        => "[[" + string.Join(",", logins.Select(l => "{\"login\":\"" + l + "\"}")) + "]]";

    private static GitHubScript Club()
        => new GitHubScript()
            .Answer("--slurp orgs/club/members?role=admin&per_page=100", Page("kim"))
            .Answer("--slurp orgs/club/members?per_page=100", Page("ann", "kim", "lee", "sam"))
            .Answer("--slurp orgs/club/teams/club-interns/members?per_page=100", Page("ann"))
            .Answer("--slurp orgs/club/teams/club-developers/members?per_page=100", Page("sam"))
            .Answer("--slurp orgs/club/teams/club-leads/members?per_page=100", Page("kim", "lee"));

    // ---- ListPeople ----

    [Fact]
    public void ListPeople_gives_each_member_their_highest_role_highest_first()
    {
        var people = Client(Club()).ListPeople("club");

        Assert.Equal(
            new[] { ("kim", ClubRole.Admin), ("lee", ClubRole.Lead), ("sam", ClubRole.Developer), ("ann", ClubRole.Intern) },
            people.Select(p => (p.Login, p.Role!.Value)));
        Assert.All(people, p => Assert.False(p.Pending));
    }

    [Fact]
    public void ListPeople_puts_members_without_a_club_team_before_pending_invitations()
    {
        var script = new GitHubScript()
            .Answer("--slurp orgs/club/members?role=admin&per_page=100", "[[]]")
            .Answer("--slurp orgs/club/members?per_page=100", Page("sam"))
            .Answer("--slurp orgs/club/invitations?per_page=100",
                "[[{\"login\":\"new-person\"},{\"login\":null,\"email\":\"x@example.com\"},{\"login\":\"sam\"}]]");

        var people = Client(script).ListPeople("club");

        Assert.Equal(new[] { "sam", "new-person" }, people.Select(p => p.Login));
        Assert.Equal(new[] { false, true }, people.Select(p => p.Pending));
        Assert.All(people, p => Assert.Null(p.Role));
        Assert.Equal("No club role yet", people[0].RoleText);
        Assert.Equal("Invitation pending", people[1].RoleText);
    }

    [Fact]
    public void ListPeople_matches_names_without_regard_to_case()
    {
        var script = new GitHubScript()
            .Answer("--slurp orgs/club/members?role=admin&per_page=100", "[[]]")
            .Answer("--slurp orgs/club/members?per_page=100", Page("Rajaneesh-Acharya"))
            .Answer("--slurp orgs/club/teams/club-developers/members?per_page=100", Page("rajaneesh-acharya"));

        var person = Assert.Single(Client(script).ListPeople("club"));

        Assert.Equal(ClubRole.Developer, person.Role);
        Assert.Equal("Rajaneesh-Acharya", person.Login);
    }

    [Fact]
    public void ListPeople_throws_when_github_refuses_the_member_list()
    {
        var script = new GitHubScript();
        script.Routes["--slurp orgs/club/members?role=admin&per_page=100"] = FakeToolRunner.Fail("HTTP 403: Forbidden");

        Assert.Throws<GitException>(() => Client(script).ListPeople("club"));
    }

    [Fact]
    public void ListPeople_is_read_only()
    {
        var script = Club();

        Client(script).ListPeople("club");

        Assert.All(script.Keys, k => Assert.StartsWith("--slurp ", k));
    }

    // ---- RemovePerson ----

    [Fact]
    public void RemovePerson_deletes_the_membership()
    {
        var script = new GitHubScript().Answer("DELETE orgs/club/memberships/sam", "");

        Client(script).RemovePerson("club", "sam");

        Assert.Equal(new[] { "DELETE orgs/club/memberships/sam" }, script.Keys);
    }

    [Fact]
    public void RemovePerson_passes_on_a_refusal()
    {
        var script = new GitHubScript();
        script.Routes["DELETE orgs/club/memberships/kim"] = FakeToolRunner.Fail("HTTP 403: Cannot remove the last owner");

        Assert.Throws<GitException>(() => Client(script).RemovePerson("club", "kim"));
    }

    // ---- login check ----

    [Theory]
    [InlineData("sam", true)]
    [InlineData("Rajaneesh-Acharya", true)]
    [InlineData("a", true)]
    [InlineData("user123", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("../orgs", false)]
    [InlineData("two words", false)]
    [InlineData("-leading", false)]
    [InlineData("trailing-", false)]
    [InlineData("double--hyphen", false)]
    [InlineData("under_score", false)]
    [InlineData("sam\n", false)]
    public void IsValidLogin_follows_githubs_rules(string? login, bool expected)
        => Assert.Equal(expected, ClubClient.IsValidLogin(login));

    [Fact]
    public void IsValidLogin_allows_39_characters_but_not_40()
    {
        Assert.True(ClubClient.IsValidLogin(new string('a', 39)));
        Assert.False(ClubClient.IsValidLogin(new string('a', 40)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../x")]
    [InlineData("a b")]
    public void A_bad_name_is_refused_before_anything_is_sent(string login)
    {
        var script = new GitHubScript();
        var club = Client(script);

        var ex1 = Assert.Throws<InvalidOperationException>(() => club.RemovePerson("club", login));
        var ex2 = Assert.Throws<InvalidOperationException>(() => club.SetRole("club", login, ClubRole.Developer));

        Assert.Contains("is not a GitHub user name", ex1.Message);
        Assert.Contains("is not a GitHub user name", ex2.Message);
        Assert.Empty(script.Calls);
    }
}
