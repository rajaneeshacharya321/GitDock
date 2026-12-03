using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RolePolicyTests
{
    [Theory]
    [InlineData(ClubRole.Intern)]
    [InlineData(ClubRole.Developer)]
    [InlineData(ClubRole.Lead)]
    [InlineData(ClubRole.Admin)]
    public void Everyone_can_send_work_for_review(ClubRole role)
        => Assert.True(RolePolicy.CanSendForReview(role));

    [Fact]
    public void Interns_cannot_approve_but_developers_and_above_can()
    {
        Assert.False(RolePolicy.CanApproveWork(ClubRole.Intern));
        Assert.True(RolePolicy.CanApproveWork(ClubRole.Developer));
        Assert.True(RolePolicy.CanApproveWork(ClubRole.Lead));
        Assert.True(RolePolicy.CanApproveWork(ClubRole.Admin));
    }

    [Fact]
    public void Only_leads_and_admins_can_promote()
    {
        Assert.False(RolePolicy.CanPromote(ClubRole.Intern));
        Assert.False(RolePolicy.CanPromote(ClubRole.Developer));
        Assert.True(RolePolicy.CanPromote(ClubRole.Lead));
        Assert.True(RolePolicy.CanPromote(ClubRole.Admin));
    }

    [Fact]
    public void Only_admins_manage_the_club()
    {
        Assert.False(RolePolicy.CanManageClub(ClubRole.Lead));
        Assert.True(RolePolicy.CanManageClub(ClubRole.Admin));
    }

    [Fact]
    public void Admins_are_placed_in_the_leads_team()
    {
        Assert.Equal("club-interns", RolePolicy.TeamFor(ClubRole.Intern));
        Assert.Equal("club-developers", RolePolicy.TeamFor(ClubRole.Developer));
        Assert.Equal("club-leads", RolePolicy.TeamFor(ClubRole.Lead));
        Assert.Equal("club-leads", RolePolicy.TeamFor(ClubRole.Admin));
    }

    [Fact]
    public void Organization_owner_is_always_admin()
        => Assert.Equal(ClubRole.Admin, RolePolicy.FromTeams(new[] { "club-interns" }, isOrganizationOwner: true));

    [Fact]
    public void Highest_team_wins()
        => Assert.Equal(ClubRole.Lead, RolePolicy.FromTeams(new[] { "club-interns", "club-leads", "club-developers" }, false));

    [Fact]
    public void Team_names_ignore_upper_and_lower_case()
        => Assert.Equal(ClubRole.Developer, RolePolicy.FromTeams(new[] { "Club-Developers" }, false));

    [Fact]
    public void No_club_team_means_no_role()
    {
        Assert.Null(RolePolicy.FromTeams(new[] { "some-other-team" }, false));
        Assert.Null(RolePolicy.FromTeams(Array.Empty<string>(), false));
    }
}
