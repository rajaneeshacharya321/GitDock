namespace GitDock.Core;

/// <summary>What the checks before a build run found. <see cref="Message"/> is the reason when not Ok.</summary>
public sealed record PreflightResult(bool Ok, string Message, string Login = "", long UserId = 0);

/// <summary>
/// The "Tools" step before Commit &amp; Build uploads anything (BUILD-09, Do-Build ps:1450-1464):
/// Git and GitHub CLI are there, someone is signed in, a build has the workflow permission,
/// and Git is set up to use that sign-in. Only call it when the run uploads.
/// </summary>
public static class BuildPreflight
{
    public static PreflightResult Check(bool build, Func<string?> gitVersion, Func<string?> ghVersion,
        Func<(GhAccount? Account, string Note)> readAccount, Func<GitResult> setupGit)
    {
        if (gitVersion() is null) return new(false, "Git is needed and was not found.");
        if (ghVersion() is null) return new(false, "GitHub CLI (gh) is needed and was not found.");

        var (account, note) = readAccount();
        if (account is null)
            return new(false, string.IsNullOrWhiteSpace(note) ? "Please sign in to GitHub first (Accounts page)." : note);
        if (build && !account.HasWorkflow)
            return new(false, "GitHub needs the \"workflow\" permission. Grant it on the Accounts page.");
        if (!long.TryParse(account.Id, out var id))
            return new(false, "GitHub did not give the account's number. Sign in again on the Accounts page.");

        var setup = setupGit();
        if (setup.ExitCode != 0) return new(false, ("Git credential setup failed. " + setup.Error).Trim());
        return new(true, "Tools and sign-in are ready.", account.Login, id);
    }
}
