using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>One club role as a GitHub organization team.</summary>
/// <param name="Role">The role.</param>
/// <param name="Slug">The team name on GitHub.</param>
/// <param name="Permission">What the team may do in a club project (GitHub's word: push, maintain).</param>
public sealed record ClubTeam(ClubRole Role, string Slug, string Permission);

/// <summary>How serious a line of the rules report is.</summary>
public enum RuleKind { Ok, Fail, Skip }

/// <summary>One line of the "current rules" report.</summary>
public sealed record RuleLine(RuleKind Kind, string Text);

/// <summary>Which rules are switched on for a protected branch, as GitHub reports them.</summary>
public sealed record BranchProtection(
    bool RequiresReview, int ApprovalCount, bool RequiresCodeOwners,
    bool ForcePushAllowed, bool DeletionAllowed, bool EnforceAdmins);

/// <summary>What the person ticked on the Club setup page when applying the safety rules.</summary>
/// <param name="ProtectDefaultBranch">Changes to the default branch (main) need an approval.</param>
/// <param name="ProtectStaging">Changes to staging need an approval.</param>
/// <param name="BlockForcePushAndDelete">No force-push and no deleting, on both branches.</param>
/// <param name="EnforceAdmins">The rules apply to admins too.</param>
/// <param name="CodeOwners">Only Developers and Leads can approve (writes the CODEOWNERS file).</param>
public sealed record ApplyOptions(
    bool ProtectDefaultBranch, bool ProtectStaging, bool BlockForcePushAndDelete, bool EnforceAdmins, bool CodeOwners);

/// <summary>What the person chose for one branch in Club setup.</summary>
/// <param name="RequireReview">Changes need an approval before they go in.</param>
/// <param name="BlockForcePushAndDelete">No force-push, no deleting the branch.</param>
/// <param name="EnforceAdmins">The rules apply to admins too.</param>
/// <param name="RequireCodeOwners">Approvals must come from the code owners (Developers and Leads).</param>
public sealed record ProtectionChoice(
    bool RequireReview, bool BlockForcePushAndDelete, bool EnforceAdmins, bool RequireCodeOwners);

/// <summary>
/// The pure rules of Club setup (no GitHub calls): the three teams, the CODEOWNERS text, the body of a
/// branch-protection request, the plain-language explanation of GitHub's refusals, and the wording of the
/// "current rules" report. Ported from Apply-ClubRules, Check-ClubRules and Club-Explain of the
/// PowerShell app, so the GitHub calls that come later stay thin.
/// </summary>
public static class ClubRules
{
    /// <summary>The teams of the club, lowest role first. Admins are organization owners, not a team.</summary>
    public static readonly IReadOnlyList<ClubTeam> Teams = new[]
    {
        new ClubTeam(ClubRole.Intern, RolePolicy.InternsTeam, "push"),
        new ClubTeam(ClubRole.Developer, RolePolicy.DevelopersTeam, "push"),
        new ClubTeam(ClubRole.Lead, RolePolicy.LeadsTeam, "maintain"),
    };

    /// <summary>The branch every club project gets next to its default branch.</summary>
    public const string StagingBranch = "staging";

    /// <summary>Where the CODEOWNERS file lives.</summary>
    public const string CodeOwnersPath = ".github/CODEOWNERS";

    private static readonly Regex PlanLimit =
        new(@"Upgrade to GitHub|upgrade your plan|make this repository public", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex NotAllowed =
        new(@"admin:org|Must have admin rights|Resource not accessible|HTTP 403", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// The CODEOWNERS file: only Developers and Leads of the organization can approve changes (with the
    /// "code owner reviews" rule on). Line breaks are plain \n, the text ends with one.
    /// </summary>
    public static string CodeOwners(string org)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(org);
        return "# Written by GitDock. Only these teams can approve changes.\n"
             + $"* @{org}/{RolePolicy.DevelopersTeam} @{org}/{RolePolicy.LeadsTeam}\n";
    }

    /// <summary>
    /// Whether a branch gets a protection request at all: when no rule was chosen for it and force-push
    /// blocking is off, it is left exactly as it is.
    /// </summary>
    public static bool ShouldProtect(ProtectionChoice choice) => choice.RequireReview || choice.BlockForcePushAndDelete;

    /// <summary>
    /// The JSON body for GitHub's "update branch protection" call. Required reviews are one approval, old
    /// approvals are dropped when the work changes, and open conversations must be resolved; all of that
    /// only when reviews are required.
    /// </summary>
    public static string ProtectionBody(ProtectionChoice choice)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNull("required_status_checks");
            w.WriteBoolean("enforce_admins", choice.EnforceAdmins);

            if (choice.RequireReview)
            {
                w.WriteStartObject("required_pull_request_reviews");
                w.WriteNumber("required_approving_review_count", 1);
                w.WriteBoolean("dismiss_stale_reviews", true);
                w.WriteBoolean("require_code_owner_reviews", choice.RequireCodeOwners);
                w.WriteEndObject();
            }
            else
            {
                w.WriteNull("required_pull_request_reviews");
            }

            w.WriteNull("restrictions");
            w.WriteBoolean("allow_force_pushes", !choice.BlockForcePushAndDelete);
            w.WriteBoolean("allow_deletions", !choice.BlockForcePushAndDelete);
            w.WriteBoolean("required_conversation_resolution", choice.RequireReview);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Turns GitHub's refusals into a sentence a beginner can act on: a paid plan is needed for rules on
    /// private projects, or the person must own the organization and grant the team permission. Anything
    /// else is returned unchanged.
    /// </summary>
    public static string Explain(string? message)
    {
        var text = message ?? string.Empty;
        if (PlanLimit.IsMatch(text))
            return "GitHub only allows protection rules on PRIVATE projects with a paid plan. Make the project public, or upgrade (students can apply for GitHub Education). Details: " + text;
        if (NotAllowed.IsMatch(text))
            return "GitHub said no. You must be an OWNER of this organization, and the \"Grant team permission\" step must be done. Details: " + text;
        return text;
    }

    /// <summary>
    /// Reads GitHub's answer to "get branch protection". Null when there is nothing to read (the branch
    /// is not protected, or does not exist).
    /// </summary>
    public static BranchProtection? ParseProtection(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        var requiresReview = false;
        var count = 0;
        var codeOwners = false;
        if (root.TryGetProperty("required_pull_request_reviews", out var rv) && rv.ValueKind == JsonValueKind.Object)
        {
            requiresReview = true;
            if (rv.TryGetProperty("required_approving_review_count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var n))
                count = n;
            codeOwners = rv.TryGetProperty("require_code_owner_reviews", out var co) && co.ValueKind == JsonValueKind.True;
        }

        return new BranchProtection(
            requiresReview, count, codeOwners,
            Enabled(root, "allow_force_pushes"), Enabled(root, "allow_deletions"), Enabled(root, "enforce_admins"));
    }

    /// <summary>The "current rules" lines for one branch. <paramref name="protection"/> null = not protected.</summary>
    public static IReadOnlyList<RuleLine> Describe(string branch, BranchProtection? protection)
    {
        var lines = new List<RuleLine>();
        if (protection is null)
        {
            lines.Add(new(RuleKind.Fail, $"{branch}: NOT protected (or it does not exist). Anyone with write access can push straight to it."));
            return lines;
        }

        if (protection.RequiresReview)
        {
            lines.Add(new(RuleKind.Ok, $"{branch}: needs {protection.ApprovalCount} approval(s) before a change goes in"));
            lines.Add(protection.RequiresCodeOwners
                ? new(RuleKind.Ok, $"{branch}: approvals must come from the code owners (Developers / Leads)")
                : new(RuleKind.Fail, $"{branch}: anyone with write access can approve"));
        }
        else
        {
            lines.Add(new(RuleKind.Fail, $"{branch}: changes can go in without an approval"));
        }

        lines.Add(protection.ForcePushAllowed
            ? new(RuleKind.Fail, $"{branch}: force-push is ALLOWED")
            : new(RuleKind.Ok, $"{branch}: force-push is blocked"));
        lines.Add(protection.DeletionAllowed
            ? new(RuleKind.Fail, $"{branch}: the branch can be deleted")
            : new(RuleKind.Ok, $"{branch}: the branch cannot be deleted"));
        lines.Add(protection.EnforceAdmins
            ? new(RuleKind.Ok, $"{branch}: rules apply to admins too")
            : new(RuleKind.Skip, $"{branch}: admins can override the rules"));
        return lines;
    }

    /// <summary>The report line for one team's access to the project. <paramref name="roleName"/> null = no access.</summary>
    public static RuleLine DescribeTeamAccess(string slug, string? roleName)
        => roleName is null
            ? new(RuleKind.Fail, $"Team {slug} has no access to this project yet")
            : new(RuleKind.Ok, $"Team {slug} has access ({roleName})");

    /// <summary>The report line for the CODEOWNERS file.</summary>
    public static RuleLine DescribeCodeOwners(bool exists, string defaultBranch)
        => exists
            ? new(RuleKind.Ok, $"CODEOWNERS file exists on {defaultBranch}")
            : new(RuleKind.Fail, $"No CODEOWNERS file on {defaultBranch} (Interns could approve changes)");

    private static bool Enabled(JsonElement root, string name)
        => root.TryGetProperty(name, out var p)
           && p.ValueKind == JsonValueKind.Object
           && p.TryGetProperty("enabled", out var e)
           && e.ValueKind == JsonValueKind.True;
}
