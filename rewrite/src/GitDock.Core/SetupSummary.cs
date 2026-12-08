namespace GitDock.Core;

/// <summary>The one button of the setup card that matters now.</summary>
public enum SetupAction
{
    /// <summary>Not signed in: "Sign in to GitHub".</summary>
    SignIn,
    /// <summary>Signed in but everyday permissions are missing: "Grant permissions".</summary>
    GrantPermissions,
    /// <summary>All good: "Sign in again".</summary>
    SignInAgain,
}

/// <summary>
/// The text and button states of the setup card (ACC-04), as pure data so they can be tested. Ported from
/// Refresh-Accounts and Update-Status of the PowerShell app.
/// </summary>
/// <param name="GitLine">"✓  version" or "✗".</param>
/// <param name="GhLine">"✓  version" or "✗".</param>
/// <param name="AccountLine">The active login, or "not signed in".</param>
/// <param name="PermissionsLine">What is granted or missing, in plain words.</param>
/// <param name="ToolsLine">The short status line: tools and sign-in.</param>
/// <param name="CanInstallTools">True when Git or GitHub CLI is missing.</param>
/// <param name="CanSignIn">True when GitHub CLI exists (signing in needs it).</param>
/// <param name="Action">Which sign-in button to show.</param>
public sealed record SetupSummary(
    string GitLine, string GhLine, string AccountLine, string PermissionsLine, string ToolsLine,
    bool CanInstallTools, bool CanSignIn, SetupAction Action)
{
    private const string Tick = "\u2713";
    private const string Cross = "\u2717";

    /// <param name="gitVersion">The Git version, or null when Git is not installed.</param>
    /// <param name="ghVersion">The GitHub CLI version, or null when it is not installed.</param>
    /// <param name="account">The active account, or null when not signed in.</param>
    public static SetupSummary Describe(string? gitVersion, string? ghVersion, GhAccount? account)
    {
        var hasGit = !string.IsNullOrWhiteSpace(gitVersion);
        var hasGh = !string.IsNullOrWhiteSpace(ghVersion);

        var gitLine = hasGit ? Tick + "  " + gitVersion!.Trim() : Cross;
        var ghLine = hasGh ? Tick + "  " + ghVersion!.Trim() : Cross;

        string accountLine, permissions;
        var action = SetupAction.SignIn;
        if (account is null)
        {
            accountLine = "not signed in";
            permissions = "-";
        }
        else
        {
            accountLine = account.Login;
            if (account.Missing.Count > 0)
            {
                permissions = "missing " + string.Join(", ", account.Missing) + "  - click Grant permissions";
                action = SetupAction.GrantPermissions;
            }
            else
            {
                permissions = "everything GitDock needs is granted"
                    + (account.HasTeamScope ? string.Empty : "  (team permission for Club setup: not granted)");
                action = SetupAction.SignInAgain;
            }
        }

        var who = account is null
            ? "not signed in"
            : "signed in as " + account.Login + (account.Missing.Count > 0 ? "  (some permissions missing - see Accounts)" : string.Empty);
        var tools = $"Git {(hasGit ? Tick : Cross)}     GitHub CLI {(hasGh ? Tick : Cross)}     {who}";

        return new SetupSummary(gitLine, ghLine, accountLine, permissions, tools, !hasGit || !hasGh, hasGh, action);
    }
}
