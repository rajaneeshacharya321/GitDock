using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ClubClientGetRoleTests
{
    private static ClubClient Client(GitHubScript script) => new(new GhClient(script.Runner));

    private static GitHubScript Member(string state = "active", string role = "member")
        => new GitHubScript().Answer("GET orgs/club/memberships/sam", $"{{\"state\":\"{state}\",\"role\":\"{role}\"}}");

    [Fact]
    public void Not_a_member_has_no_role()
        => Assert.Null(Client(new GitHubScript()).GetRole("club", "sam"));

    [Fact]
    public void A_pending_invitation_has_no_role()
        => Assert.Null(Client(Member(state: "pending")).GetRole("club", "sam"));

    [Fact]
    public void A_member_of_no_club_team_has_no_role()
        => Assert.Null(Client(Member()).GetRole("club", "sam"));

    [Fact]
    public void Developer_team_makes_a_developer()
    {
        var script = Member().Answer("GET orgs/club/teams/club-developers/memberships/sam", "{\"state\":\"active\"}");
        Assert.Equal(ClubRole.Developer, Client(script).GetRole("club", "sam"));
    }

    [Fact]
    public void The_highest_team_wins()
    {
        var script = Member()
            .Answer("GET orgs/club/teams/club-interns/memberships/sam", "{\"state\":\"active\"}")
            .Answer("GET orgs/club/teams/club-leads/memberships/sam", "{\"state\":\"active\"}");
        Assert.Equal(ClubRole.Lead, Client(script).GetRole("club", "sam"));
    }

    [Fact]
    public void A_pending_team_membership_does_not_count()
    {
        var script = Member().Answer("GET orgs/club/teams/club-leads/memberships/sam", "{\"state\":\"pending\"}");
        Assert.Null(Client(script).GetRole("club", "sam"));
    }

    [Fact]
    public void An_organization_owner_is_an_admin()
        => Assert.Equal(ClubRole.Admin, Client(Member(role: "admin")).GetRole("club", "sam"));
}
