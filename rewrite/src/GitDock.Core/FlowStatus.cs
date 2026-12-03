namespace GitDock.Core;

/// <summary>Commits of yours not in the base branch yet (Ahead) and new commits in it from others (Behind).</summary>
public sealed record SyncCount(int Ahead, int Behind);

/// <summary>
/// The status card of the simple flow: which branch you are on, where reviewed work is collected,
/// how many files are not sent yet, and how far you and the base branch have moved apart.
/// A port of Refresh-Flow in the PowerShell app; the texts are the same.
/// </summary>
/// <param name="Branch">The checked-out branch, or null when HEAD is detached.</param>
/// <param name="BaseBranch">Where reviewed work is collected (see <see cref="TaskRules.ChooseBase"/>).</param>
/// <param name="Changes">Paths with changes that are not committed yet.</param>
/// <param name="Sync">Null when this computer does not know the base branch on GitHub.</param>
public sealed record FlowStatus(string? Branch, string BaseBranch, int Changes, SyncCount? Sync)
{
    /// <summary>Reads the card for a project. Only reads; run a fetch first for fresh numbers.</summary>
    public static FlowStatus Read(GitRepo repo, string? githubDefault = null)
    {
        var baseBranch = repo.BaseBranch(githubDefault);
        return new FlowStatus(repo.CurrentBranch(), baseBranch, repo.ChangeCount(), repo.CompareWithBase(baseBranch));
    }

    /// <summary>True on a shared branch (main, staging ...), where work must not be sent from.</summary>
    public bool OnSharedVersion => Branch is not null && TaskRules.IsSharedBranch(Branch, BaseBranch);

    /// <summary>Whether "Back to the base branch" makes sense (not already on it).</summary>
    public bool CanGoBack => !string.Equals(Branch, BaseBranch, StringComparison.OrdinalIgnoreCase);

    public string BranchLine => Branch is null
        ? "You are not on any branch right now."
        : OnSharedVersion ? $"You are on: {Branch}  (the shared version)" : $"Your task: {Branch}";

    public string BaseLine => $"Reviewed work is collected in: {BaseBranch}";

    public string ChangesLine => Changes == 0 ? "No unsent changes." : $"{Changes} file(s) changed and not sent yet.";

    /// <summary>Empty when the base branch on GitHub is not known.</summary>
    public string SyncLine => Sync is null
        ? string.Empty
        : $"Compared with {BaseBranch}: {Sync.Ahead} of yours not in it yet, {Sync.Behind} new from others.";
}
