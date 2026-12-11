namespace GitDock.Core;

/// <summary>How "Get latest" ended.</summary>
public enum GetLatestOutcome
{
    /// <summary>Nothing new was waiting.</summary>
    UpToDate,
    /// <summary>New work was brought in.</summary>
    Updated,
    /// <summary>The merge hit a conflict; it was cancelled and the project is as it was.</summary>
    Conflict,
    /// <summary>There was nothing to compare with (no such branch on GitHub as far as this computer knows).</summary>
    NothingToGet,
    /// <summary>Git refused for another reason; see the message.</summary>
    Failed,
}

public sealed record GetLatestResult(GetLatestOutcome Outcome, string Message);

/// <summary>
/// The changing steps of the Simple flow (Start a task, save, send, Get latest), ported from the
/// Flow-* functions of the PowerShell app. Sits on top of <see cref="GitRunner"/> and
/// <see cref="GitRepo"/>. It never pushes to a shared branch: callers check
/// <see cref="TaskRules.IsSharedBranch"/> first (that rule stays in one place).
/// </summary>
public sealed class GitActions
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);

    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitActions(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>
    /// Asks GitHub for news (<c>fetch origin --prune</c>). Returns false when GitHub cannot be
    /// reached; the message says why, so the caller can carry on with what the computer already knows.
    /// </summary>
    public bool Fetch(out string message)
    {
        var r = Run(NetworkTimeout, "fetch", "origin", "--prune");
        message = r.Succeeded ? string.Empty : r.Text;
        return r.Succeeded;
    }

    /// <summary>Sets the commit name and e-mail of this project only when none is set yet.</summary>
    public void EnsureIdentity(string name, string email)
    {
        if (!HasConfig("user.name")) Must(Run("config", "user.name", name), "Setting the commit name");
        if (!HasConfig("user.email")) Must(Run("config", "user.email", email), "Setting the commit e-mail");
    }

    /// <summary>
    /// Creates and switches to a new task branch ("task/" + the typed words), starting from the newest
    /// known version of <paramref name="baseBranch"/> (GitHub's copy when there is one). Changes that
    /// are not saved yet come along. Returns the branch name.
    /// </summary>
    public string StartTask(string? typedName, string baseBranch, DateTime now)
    {
        var start = "refs/remotes/origin/" + baseBranch;
        if (!_repo.RefExists(start)) start = "refs/heads/" + baseBranch;
        if (!_repo.RefExists(start))
            throw new InvalidOperationException($"There is no '{baseBranch}' branch to start from yet.");

        var name = TaskRules.NewTaskBranch(typedName, n => _repo.RefExists("refs/heads/" + n), now);
        Must(Run("checkout", "-b", name, "--no-track", start), "Starting the task");
        return name;
    }

    /// <summary>
    /// Saves every change (new, changed and removed files) as one commit. Returns the new commit id,
    /// or null when there was nothing to save.
    /// </summary>
    public string? CommitAll(string message)
    {
        StageAll();
        return CommitStaged(message);
    }

    /// <summary>Collects every change (new, changed and removed files) for the next save.</summary>
    public void StageAll() => Must(Run("add", "-A"), "Collecting the changes");

    /// <summary>Collects one file's changes (new, changed or removed) for the next save.</summary>
    public void Stage(string path) => Must(Run("add", "-A", "--", path), "Collecting " + path);

    /// <summary>Takes one file out of the next save; the file itself is not touched.</summary>
    public void Unstage(string path)
    {
        // Before the first commit there is no HEAD to reset to, so the file is just removed from the index.
        var r = _repo.HasCommits()
            ? Run("reset", "-q", "--", path)
            : Run("rm", "--cached", "-q", "-r", "--", path);
        Must(r, "Taking " + path + " out of the save");
    }

    /// <summary>The paths collected for the next save, exactly as git stores them (forward slashes).</summary>
    public IReadOnlyList<string> StagedPaths()
    {
        var r = Run("diff", "--cached", "--name-only", "-z");
        Must(r, "Listing the collected changes");
        return r.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    /// <summary>Puts the collected changes back to "not collected"; the files themselves are not touched.</summary>
    public void Unstage() => Run("reset", "-q");

    /// <summary>Saves what is collected as one commit. Returns the new commit id, or null when nothing is collected.</summary>
    public string? CommitStaged(string message)
    {
        // Exit code 0 = nothing is staged.
        if (Run("diff", "--cached", "--quiet").Succeeded) return null;
        Must(Run("commit", "-m", message), "Saving the changes");
        return _repo.HeadCommit();
    }

    /// <summary>
    /// Sends a branch to GitHub and remembers the link (<c>push -u origin</c>). Returns false when GitHub
    /// already had everything, so a push-started build will not run (see <see cref="BuildRuns.Trigger"/>).
    /// </summary>
    public bool Push(string branch)
    {
        var r = Run(NetworkTimeout, "push", "-u", "origin", branch);
        Must(r, "Sending the work to GitHub");
        return !(r.Output + " " + r.Error).Contains("Everything up-to-date", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The "Pull first" step of a build (ps:1527): replays the new commits on top of GitHub's copy of
    /// <paramref name="branch"/>. Does nothing when GitHub has no such branch yet, or cannot be reached
    /// (the push then says why). A conflict is cancelled, so the project is as it was.
    /// </summary>
    public BranchResult PullRebase(string branch)
    {
        var remote = Run(NetworkTimeout, "ls-remote", "--heads", "origin", branch);
        if (!remote.Succeeded || remote.Output.Trim().Length == 0) return new(true, "Nothing to pull.");

        var r = Run(NetworkTimeout, "pull", "--rebase", "origin", branch);
        if (r.Succeeded) return new(true, "Pulled the remote changes.");
        Run("rebase", "--abort");
        return new(false, "Could not combine with the changes already on GitHub (conflict?). Nothing was pushed. " + r.Text);
    }

    /// <summary>Switches to an existing branch.</summary>
    public void SwitchTo(string branch)
        => Must(Run("checkout", branch), $"Switching to {branch}");

    /// <summary>
    /// Brings in the newest shared work. On a task branch the newest <paramref name="baseBranch"/> is
    /// merged into it; on a shared branch only a plain catch-up (fast-forward) is allowed. Unsaved
    /// changes are set aside and put back. A merge that hits a conflict is cancelled cleanly. Does not
    /// contact GitHub: call <see cref="Fetch"/> first.
    /// </summary>
    public GetLatestResult GetLatest(string baseBranch)
    {
        var current = _repo.CurrentBranch();
        if (current is null)
            return new(GetLatestOutcome.Failed, "You are not on a branch. Switch to a branch first.");

        var shared = TaskRules.IsSharedBranch(current, baseBranch);
        var source = "refs/remotes/origin/" + (shared ? current : baseBranch);
        if (!_repo.RefExists(source))
            return new(GetLatestOutcome.NothingToGet, "GitHub has no matching branch to get news from.");

        var before = _repo.HeadCommit();
        var r = shared
            ? Run("merge", "--ff-only", "--autostash", source)
            : Run("merge", "--autostash", "--no-edit", source);

        if (r.Succeeded)
        {
            return _repo.HeadCommit() == before
                ? new(GetLatestOutcome.UpToDate, "Already up to date.")
                : new(GetLatestOutcome.Updated, "Brought in the newest shared work.");
        }

        if (_repo.RefExists("MERGE_HEAD"))
        {
            Run("merge", "--abort");
            return new(GetLatestOutcome.Conflict,
                "Your work and the shared work changed the same lines. Nothing was changed; ask for help to combine them.");
        }
        return new(GetLatestOutcome.Failed, r.Text);
    }

    private bool HasConfig(string key)
        => Run("config", "--get", key).Output.Trim().Length > 0;

    private GitResult Run(params string[] args)
        => _git.Run(_repo.Directory, args);

    private GitResult Run(TimeSpan timeout, params string[] args)
        => _git.Run(_repo.Directory, args, timeout);

    private static void Must(GitResult result, string what)
    {
        if (!result.Succeeded) throw new GitException(what, result);
    }
}
