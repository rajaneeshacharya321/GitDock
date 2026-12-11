namespace GitDock.Core;

/// <summary>The answer of a History & Branches action: it worked or not, and a plain sentence for the log.</summary>
public sealed record BranchResult(bool Ok, string Message);

/// <summary>
/// The buttons of the History &amp; Branches page that are not part of the Simple flow: status, fetch,
/// pull, push, undo the last commit, and the branch and tag boxes (HIST-01, HIST-02). A port of the
/// click handlers of the PowerShell app (ps:2889-2972, 3301-3318). A step that fails halfway (pull,
/// merge) is cancelled cleanly so the project stays as it was.
/// </summary>
public sealed class GitBranchActions
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);

    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitBranchActions(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>A branch or tag name is accepted when it only has letters, numbers and . _ / - (the PowerShell rule), and git can use it.</summary>
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var n = name.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(n, @"^[A-Za-z0-9._/-]+$")) return false;
        if (n.StartsWith('-') || n.StartsWith('/') || n.EndsWith('/') || n.EndsWith('.')) return false;
        return !n.Contains("..") && !n.Contains("//") && !n.EndsWith(".lock", StringComparison.Ordinal);
    }

    /// <summary>"git status -sb": the branch line and one line per changed file.</summary>
    public string StatusText()
    {
        var r = Run("status", "-sb");
        Must(r, "Reading the project status");
        return r.Output.TrimEnd();
    }

    /// <summary>Asks GitHub for news from every remote and drops branches that were deleted there.</summary>
    public BranchResult Fetch()
    {
        var r = Run(NetworkTimeout, "fetch", "--all", "--prune");
        return r.Succeeded
            ? new(true, "Fetched the latest from GitHub.")
            : new(false, "Could not reach GitHub: " + r.Text);
    }

    /// <summary>Brings in GitHub's work and puts yours on top (pull --rebase). When it fails the rebase is cancelled and nothing changes.</summary>
    public BranchResult Pull()
    {
        var r = Run(NetworkTimeout, "pull", "--rebase");
        if (r.Succeeded) return new(true, string.IsNullOrWhiteSpace(r.Output) ? "Pulled." : r.Output.Trim());
        Run("rebase", "--abort");
        return new(false, "Pull failed (nothing was changed): " + r.Text);
    }

    /// <summary>Sends the current branch to GitHub and remembers the link (push -u origin HEAD).</summary>
    public BranchResult Push()
    {
        if (_repo.CurrentBranch() is null)
            return new(false, "You are not on a branch. Switch to a branch first.");
        var r = Run(NetworkTimeout, "push", "-u", "origin", "HEAD");
        return r.Succeeded ? new(true, "Pushed.") : new(false, "Push failed: " + r.Text);
    }

    /// <summary>Takes the last commit back (reset --soft HEAD~1). Every file change stays in place.</summary>
    public BranchResult UndoLastCommit()
    {
        if (!_repo.HasCommits()) return new(false, "There is no commit to undo yet.");
        if (!_repo.RefExists("HEAD~1")) return new(false, "This is the first commit; there is nothing before it to go back to.");
        var r = Run("reset", "--soft", "HEAD~1");
        return r.Succeeded
            ? new(true, "Last commit undone (your changes are kept).")
            : new(false, "Could not undo: " + r.Text);
    }

    /// <summary>Switches to an existing branch.</summary>
    public BranchResult Checkout(string branch)
    {
        if (string.IsNullOrWhiteSpace(branch)) return new(false, "Choose a branch in the box first.");
        var r = Run("checkout", branch.Trim());
        return r.Succeeded ? new(true, $"Switched to {branch.Trim()}.") : new(false, "Could not switch: " + r.Text);
    }

    /// <summary>Creates a branch from where you are now and switches to it.</summary>
    public BranchResult NewBranch(string name)
    {
        if (!IsValidName(name))
            return new(false, "Use only letters, numbers, dot, dash, underscore and slash.");
        var n = name.Trim();
        if (_repo.RefExists("refs/heads/" + n)) return new(false, $"A branch named {n} already exists.");
        var r = Run("checkout", "-b", n);
        return r.Succeeded ? new(true, $"Created and switched to {n}.") : new(false, "Could not create the branch: " + r.Text);
    }

    /// <summary>Merges another branch into the current one. A merge with conflicts is cancelled and nothing changes.</summary>
    public BranchResult Merge(string branch)
    {
        var current = _repo.CurrentBranch();
        if (string.IsNullOrWhiteSpace(branch)) return new(false, "Choose a branch in the box first.");
        if (current is null) return new(false, "You are not on a branch. Switch to a branch first.");
        if (branch.Trim() == current) return new(false, "Choose a different branch than the one you are on.");

        var r = Run("merge", branch.Trim(), "--no-edit");
        if (r.Succeeded) return new(true, $"Merged {branch.Trim()} into {current}.");
        if (_repo.RefExists("MERGE_HEAD")) Run("merge", "--abort");
        return new(false, "Merge had conflicts and was cancelled (nothing changed). Resolve it in your editor or with git. " + r.Text);
    }

    /// <summary>Deletes a local branch the safe way: git refuses when its work is not merged yet.</summary>
    public BranchResult DeleteBranch(string branch)
    {
        if (string.IsNullOrWhiteSpace(branch)) return new(false, "Choose a branch in the box first.");
        if (branch.Trim() == _repo.CurrentBranch()) return new(false, "You cannot delete the branch you are on.");
        var r = Run("branch", "-d", branch.Trim());
        return r.Succeeded
            ? new(true, $"Deleted branch {branch.Trim()}.")
            : new(false, "Not deleted (git refuses if it is not merged yet): " + r.Text);
    }

    /// <summary>The tags of this project, newest first, with their messages ("tag -n").</summary>
    public string TagsText()
    {
        var r = Run("tag", "-n", "--sort=-creatordate");
        Must(r, "Listing tags");
        return r.Output.TrimEnd();
    }

    /// <summary>Sends every tag to GitHub.</summary>
    public BranchResult PushAllTags()
    {
        var r = Run(NetworkTimeout, "push", "origin", "--tags");
        return r.Succeeded ? new(true, "All tags sent.") : new(false, "Could not send the tags: " + r.Text);
    }

    /// <summary>Deletes a tag here and on GitHub. A tag that is missing on one side is not an error.</summary>
    public BranchResult DeleteTag(string name)
    {
        if (!IsValidName(name)) return new(false, "Type the tag name to delete.");
        var n = name.Trim();
        var local = Run("tag", "-d", n);
        var remote = Run(NetworkTimeout, "push", "origin", "--delete", n);
        if (!local.Succeeded && !remote.Succeeded)
            return new(false, $"Tag {n} was not found here or on GitHub.");
        return new(true, $"Tag {n} deleted" + (remote.Succeeded ? " (here and on GitHub)." : " here; GitHub did not have it or could not be reached."));
    }

    private GitResult Run(params string[] args)
        => _git.Run(_repo.Directory, args);

    private GitResult Run(TimeSpan timeout, params string[] args)
        => _git.Run(_repo.Directory, args, timeout);

    private static void Must(GitResult result, string what)
    {
        if (!result.Succeeded) throw new GitException(what, result);
    }
}
