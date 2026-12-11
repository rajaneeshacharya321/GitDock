namespace GitDock.Core;

/// <summary>
/// The buttons that work on one picked commit of the commit table: show, undo with a new commit (revert),
/// copy onto this branch (cherry-pick) and tag (HIST-04). A port of the click handlers at ps:3266-3300.
/// A revert or copy that hits conflicts is cancelled cleanly so the project stays as it was.
/// </summary>
public sealed class GitCommitActions
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);

    /// <summary>The PowerShell app shows at most this many lines of a commit.</summary>
    public const int MaxShownLines = 5000;

    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitCommitActions(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>A commit id is 4 to 40 hex characters (the short id of the table or a full one). Nothing else reaches git.</summary>
    public static bool IsValidCommitId(string? id)
        => !string.IsNullOrWhiteSpace(id)
           && System.Text.RegularExpressions.Regex.IsMatch(id.Trim(), "^[0-9a-fA-F]{4,40}$");

    /// <summary>The full text of one commit: who, when, message, changed files and the patch. Long text is cut after 5000 lines.</summary>
    public string ShowCommit(string id)
    {
        if (!IsValidCommitId(id)) throw new ArgumentException("Select a commit in the list first.");
        var r = _git.Run(_repo.Directory, new[] { "show", "--stat", "--patch", "--format=fuller", id.Trim() });
        if (!r.Succeeded) throw new GitException("Showing the commit", r);
        var lines = r.Output.Split('\n');
        if (lines.Length <= MaxShownLines) return r.Output.TrimEnd();
        return string.Join("\n", lines.Take(MaxShownLines)).TrimEnd()
               + $"\n\n... (cut after {MaxShownLines} lines)";
    }

    /// <summary>Adds a new commit that undoes the picked one. With conflicts it is cancelled and nothing changes.</summary>
    public BranchResult Revert(string id)
    {
        if (!IsValidCommitId(id)) return new(false, "Select a commit in the list first.");
        var n = id.Trim();
        var r = Run("revert", "--no-edit", n);
        if (r.Succeeded) return new(true, $"Commit {n} undone (a new commit was created). Use Push to send it.");
        Run("revert", "--abort");
        return new(false, "Could not undo it automatically (cancelled, nothing changed): " + r.Text);
    }

    /// <summary>Copies the picked commit onto the current branch. With conflicts it is cancelled and nothing changes.</summary>
    public BranchResult CherryPick(string id)
    {
        if (!IsValidCommitId(id)) return new(false, "Select a commit in the list first.");
        var n = id.Trim();
        var r = Run("cherry-pick", n);
        if (r.Succeeded) return new(true, $"Commit {n} copied onto this branch.");
        Run("cherry-pick", "--abort");
        return new(false, "Could not copy it without conflicts (cancelled, nothing changed): " + r.Text);
    }

    /// <summary>
    /// Creates an annotated tag (on the picked commit, or on where you are now when <paramref name="id"/> is empty).
    /// The message defaults to the tag name. With <paramref name="push"/> the tag is also sent to GitHub.
    /// </summary>
    public BranchResult CreateTag(string name, string? message, string? id, bool push)
    {
        if (!GitBranchActions.IsValidName(name))
            return new(false, "Use only letters, numbers, dot, dash, underscore and slash.");
        if (!string.IsNullOrWhiteSpace(id) && !IsValidCommitId(id))
            return new(false, "That is not a commit id. Select a commit in the list or leave it empty.");
        var n = name.Trim();
        if (_repo.RefExists("refs/tags/" + n)) return new(false, $"A tag named {n} already exists.");

        var text = string.IsNullOrWhiteSpace(message) ? n : message.Trim();
        var args = new List<string> { "tag", "-a", n, "-m", text };
        if (!string.IsNullOrWhiteSpace(id)) args.Add(id.Trim());
        var r = Run(args.ToArray());
        if (!r.Succeeded) return new(false, "Could not create the tag: " + r.Text);
        if (!push) return new(true, $"Tag {n} created.");

        var p = _git.Run(_repo.Directory, new[] { "push", "origin", n }, NetworkTimeout);
        return p.Succeeded
            ? new(true, $"Tag {n} created and sent to GitHub.")
            : new(false, $"Tag {n} was created here, but sending it to GitHub failed: " + p.Text);
    }

    private GitResult Run(params string[] args)
        => _git.Run(_repo.Directory, args);
}
