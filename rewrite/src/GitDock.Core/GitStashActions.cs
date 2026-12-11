namespace GitDock.Core;

/// <summary>
/// "Put changes aside" and "bring them back" (stash and pop, HIST-05). A port of the click handlers at ps:3319-3329.
/// New files are put aside too.
/// </summary>
public sealed class GitStashActions
{
    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitStashActions(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>Puts all uncommitted changes aside, new files included, so the folder is clean.</summary>
    public BranchResult Stash()
    {
        if (!_repo.HasCommits()) return new(false, "Save a first commit before putting changes aside.");
        var before = Count();
        var r = Run("stash", "push", "-u", "-m", "GitDock " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        if (!r.Succeeded) return new(false, "Could not put the changes aside: " + r.Text);
        return Count() > before
            ? new(true, "Your changes are put aside. Use Bring changes back to get them again.")
            : new(true, "There are no changes to put aside.");
    }

    /// <summary>Brings the newest set-aside changes back. When that fails, they stay set aside.</summary>
    public BranchResult Pop()
    {
        if (Count() == 0) return new(false, "There is nothing set aside.");
        var r = Run("stash", "pop");
        return r.Succeeded
            ? new(true, "The set-aside changes are back.")
            : new(false, "Could not bring the changes back cleanly. They are still kept aside, and some files may now show conflict marks. " + r.Text);
    }

    private int Count()
    {
        var r = Run("stash", "list");
        if (!r.Succeeded) throw new GitException("Reading the set-aside changes", r);
        return r.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private GitResult Run(params string[] args)
        => _git.Run(_repo.Directory, args);
}
