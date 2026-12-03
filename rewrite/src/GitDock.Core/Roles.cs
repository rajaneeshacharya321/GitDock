namespace GitDock.Core;

/// <summary>The four club roles. Order matters: a higher value can do everything a lower one can.</summary>
public enum ClubRole
{
    Intern = 0,
    Developer = 1,
    Lead = 2,
    Admin = 3,
}

/// <summary>
/// What each role may do inside GitDock. Pure logic: no GitHub calls, no screens.
/// Mirrors the role table in the README. GitHub still enforces the real rules
/// (protected branches, required approvals); this only decides what GitDock offers.
/// </summary>
public static class RolePolicy
{
    public const string InternsTeam = "club-interns";
    public const string DevelopersTeam = "club-developers";
    public const string LeadsTeam = "club-leads";

    /// <summary>Everyone can work on their own branches and send work for review.</summary>
    public static bool CanSendForReview(ClubRole role) => true;

    /// <summary>Developers and above can review and approve other people's work.</summary>
    public static bool CanApproveWork(ClubRole role) => role >= ClubRole.Developer;

    /// <summary>Leads and above can promote staging to main (production) and undo a release.</summary>
    public static bool CanPromote(ClubRole role) => role >= ClubRole.Lead;

    /// <summary>Only Admins (organization owners) manage people, roles and safety rules.</summary>
    public static bool CanManageClub(ClubRole role) => role == ClubRole.Admin;

    /// <summary>
    /// The GitHub organization team a role is placed in. Admins are organization owners
    /// and are also placed in the Leads team, as the README describes.
    /// </summary>
    public static string TeamFor(ClubRole role) => role switch
    {
        ClubRole.Intern => InternsTeam,
        ClubRole.Developer => DevelopersTeam,
        ClubRole.Lead => LeadsTeam,
        ClubRole.Admin => LeadsTeam,
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    /// <summary>
    /// Works out a person's role from their team memberships and whether they own the
    /// organization. Returns null when they belong to none of the club's teams.
    /// Team names are compared without regard to upper/lower case.
    /// </summary>
    public static ClubRole? FromTeams(IEnumerable<string> teams, bool isOrganizationOwner)
    {
        if (isOrganizationOwner) return ClubRole.Admin;

        ClubRole? best = null;
        foreach (var team in teams)
        {
            ClubRole? found =
                string.Equals(team, LeadsTeam, StringComparison.OrdinalIgnoreCase) ? ClubRole.Lead :
                string.Equals(team, DevelopersTeam, StringComparison.OrdinalIgnoreCase) ? ClubRole.Developer :
                string.Equals(team, InternsTeam, StringComparison.OrdinalIgnoreCase) ? ClubRole.Intern :
                null;
            if (found is not null && (best is null || found > best)) best = found;
        }
        return best;
    }
}
