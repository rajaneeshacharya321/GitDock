namespace GitDock.Core;

/// <summary>How "Send for review" ended.</summary>
/// <param name="Branch">The task branch that was sent.</param>
/// <param name="Url">The review request's address (empty if GitHub did not give one).</param>
/// <param name="UpdatedExisting">True when an open request already existed and now shows the new work.</param>
/// <param name="Saved">True when unsaved changes were saved as a new commit first.</param>
public sealed record SendResult(string Branch, string Url, bool UpdatedExisting, bool Saved)
{
    public string Message => UpdatedExisting
        ? $"Your open review request was updated with the new work: {Url}"
        : $"Sent for review: {Url}";
}

/// <summary>
/// The steps of the Simple flow that need both git and GitHub, ported from the button handlers of the
/// PowerShell app. Refusals the person can fix themselves throw <see cref="InvalidOperationException"/>
/// with a plain explanation; a refused secret check throws <see cref="OperationCanceledException"/>;
/// git or gh failing throws <see cref="GitException"/>.
/// </summary>
public sealed class TaskFlow
{
    private readonly GitRepo _repo;
    private readonly GitActions _actions;
    private readonly GhClient _gh;

    public TaskFlow(GitRepo repo, GitActions actions, GhClient gh)
    {
        _repo = repo;
        _actions = actions;
        _gh = gh;
    }

    /// <summary>
    /// Saves the person's changes, sends the task branch to GitHub and opens a review request into
    /// <paramref name="baseBranch"/>, or updates the one already open for this task. Does not fetch:
    /// call <see cref="GitActions.Fetch"/> first so the comparison with the base is fresh.
    /// <paramref name="confirmSecrets"/> is asked when files look like secrets; false stops without saving.
    /// </summary>
    /// <param name="repo">The GitHub project, "owner/name".</param>
    public SendResult SendForReview(
        string repo, string baseBranch, string title, string? body, Func<IReadOnlyList<string>, bool> confirmSecrets)
    {
        var branch = _repo.CurrentBranch()
            ?? throw new InvalidOperationException("You are not on a branch. Click \"Start a task\" first.");
        if (TaskRules.IsSharedBranch(branch, baseBranch))
            throw new InvalidOperationException(
                $"You are on {branch}, the shared version. Click \"Start a task\" first so your work gets its own place " +
                "(your changes come along), then send it for review.");
        if (string.IsNullOrWhiteSpace(title))
            throw new InvalidOperationException("Type a short title for your reviewer first.");
        if (!_repo.RefExists("refs/remotes/origin/" + baseBranch))
            throw new InvalidOperationException($"GitHub has no branch called {baseBranch} to send your work to.");

        _actions.StageAll();
        var staged = _actions.StagedPaths();

        var big = SendChecks.TooBig(_repo.Directory, staged);
        if (big.Count > 0)
        {
            _actions.Unstage();
            throw new InvalidOperationException(
                $"These files are over GitHub's 100 MB limit: {string.Join(", ", big)}. " +
                "Add them to .gitignore (or remove them) and try again.");
        }

        var secrets = SendChecks.Secrets(staged);
        if (secrets.Count > 0 && !confirmSecrets(secrets))
        {
            _actions.Unstage();
            throw new OperationCanceledException("Nothing was saved or sent.");
        }

        var saved = _actions.CommitStaged(title.Trim()) is not null;

        var ahead = _repo.CompareWithBase(baseBranch)?.Ahead ?? 0;
        if (ahead < 1)
            throw new InvalidOperationException(
                $"Nothing to send yet: your task has no changes compared with {baseBranch}. Make some changes first.");

        _actions.Push(branch);

        PullRequestInfo? open;
        try { open = _gh.FindOpenPullRequest(repo, branch); }
        catch (GitException) { open = null; } // could not look: open a new one, GitHub refuses a duplicate anyway

        if (open is not null) return new SendResult(branch, open.Url, UpdatedExisting: true, saved);

        var url = _gh.CreatePullRequest(repo, branch, baseBranch, title, body ?? string.Empty);
        return new SendResult(branch, url, UpdatedExisting: false, saved);
    }
}
