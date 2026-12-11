namespace GitDock.Core;

/// <summary>
/// "Reset hard" (HIST-06): makes the project exactly like a picked commit. A port of the click handler at ps:3330-3339.
/// A safety branch is created first, so the commits that are left behind can be found again.
/// The safety branch cannot hold uncommitted changes: those are lost.
/// </summary>
public sealed class GitResetActions
{
    /// <summary>The word the user has to type, in capitals.</summary>
    public const string ConfirmWord = "RESET";

    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitResetActions(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>Creates a safety branch, then resets to the commit. Nothing happens unless the word matches exactly.</summary>
    public BranchResult ResetHard(string id, string? typedWord)
    {
        if (typedWord != ConfirmWord) return new(false, "Reset cancelled.");
        if (!GitCommitActions.IsValidCommitId(id)) return new(false, "Select a commit in the list first.");
        var n = id.Trim();
        if (!Run("rev-parse", "--verify", "--quiet", n + "^{commit}").Succeeded)
            return new(false, $"There is no commit {n} in this project.");

        var stem = "gitdock-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        var backup = stem;
        for (var i = 2; _repo.RefExists("refs/heads/" + backup); i++) backup = $"{stem}-{i}";

        var b = Run("branch", backup);
        if (!b.Succeeded) return new(false, "Nothing was reset: the safety branch could not be created. " + b.Text);

        var r = Run("reset", "--hard", n);
        return r.Succeeded
            ? new(true, $"Project reset to {n}. If you change your mind, switch to the branch {backup}.")
            : new(false, $"Reset failed (the safety branch {backup} was created): " + r.Text);
    }

    private GitResult Run(params string[] args)
        => _git.Run(_repo.Directory, args);
}
