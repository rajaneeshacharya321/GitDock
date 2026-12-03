namespace GitDock.Core;

/// <summary>
/// Questions and simple answers about one local repository: which branch, what changed, which
/// branches exist here and on GitHub. A port of the small helpers of the PowerShell app (Flow-Ref,
/// Flow-Base, Flow-Dirty ...). Everything here only reads; nothing changes the repository.
/// Questions with a natural "no" (does this branch exist?) return false or null; a command that
/// should simply work but does not throws <see cref="GitException"/>.
/// </summary>
public sealed class GitRepo
{
    private const string Origin = "origin";
    private static readonly string[] Quiet = { "-c", "core.quotepath=false" };

    private readonly GitRunner _git;

    public GitRepo(GitRunner git, string directory)
    {
        _git = git;
        Directory = directory;
    }

    /// <summary>The project folder.</summary>
    public string Directory { get; }

    /// <summary>True when the folder is inside a git working tree.</summary>
    public bool IsRepository()
    {
        if (!System.IO.Directory.Exists(Directory)) return false;
        var r = Run("rev-parse", "--is-inside-work-tree");
        return r.Succeeded && r.Output.Trim() == "true";
    }

    /// <summary>The branch that is checked out, or null when HEAD is detached (not on any branch).</summary>
    public string? CurrentBranch()
    {
        var r = Run("symbolic-ref", "--short", "-q", "HEAD");
        if (!r.Succeeded) return null;
        var name = r.Output.Trim();
        return name.Length == 0 ? null : name;
    }

    /// <summary>False in a brand-new repository that has no commit yet.</summary>
    public bool HasCommits() => RefExists("HEAD");

    /// <summary>True when the reference (a branch, a tag, "HEAD", "refs/remotes/origin/staging") exists.</summary>
    public bool RefExists(string reference)
        => Run("rev-parse", "--verify", "--quiet", reference).Succeeded;

    /// <summary>The full id of the commit HEAD points to.</summary>
    public string HeadCommit()
    {
        var r = Run("rev-parse", "HEAD");
        Must(r, "Reading the current commit");
        return r.Output.Trim();
    }

    /// <summary>Names of the branches in this folder, e.g. "main" and "task/fix-menu".</summary>
    public IReadOnlyList<string> LocalBranches()
    {
        var r = Run("for-each-ref", "--format=%(refname:short)", "refs/heads");
        Must(r, "Listing branches");
        return Lines(r.Output);
    }

    /// <summary>
    /// Names of the branches this computer knows on GitHub (as of the last fetch), without the
    /// "origin/" prefix and without the "HEAD" pointer.
    /// </summary>
    public IReadOnlyList<string> RemoteBranches()
    {
        var prefix = "refs/remotes/" + Origin + "/";
        var r = Run("for-each-ref", "--format=%(refname)", "refs/remotes/" + Origin);
        Must(r, "Listing branches on GitHub");
        return Lines(r.Output)
            .Where(x => x.StartsWith(prefix, StringComparison.Ordinal))
            .Select(x => x[prefix.Length..])
            .Where(x => x != "HEAD")
            .ToList();
    }

    /// <summary>The branch origin/HEAD points to (without "origin/"), or null when not known.</summary>
    public string? RemoteHead()
    {
        var r = Run("symbolic-ref", "--short", "-q", "refs/remotes/" + Origin + "/HEAD");
        if (!r.Succeeded) return null;
        var text = r.Output.Trim();
        var prefix = Origin + "/";
        return text.StartsWith(prefix, StringComparison.Ordinal) && text.Length > prefix.Length
            ? text[prefix.Length..].Trim()
            : null;
    }

    /// <summary>
    /// The branch that reviewed work flows into (see <see cref="TaskRules.ChooseBase"/>).
    /// <paramref name="githubDefault"/> is only used when this computer cannot tell.
    /// </summary>
    public string BaseBranch(string? githubDefault = null)
        => TaskRules.ChooseBase(RemoteBranches(), RemoteHead(), githubDefault);

    /// <summary>The changes in the working folder (staged, unstaged and untracked), one entry per path.</summary>
    public IReadOnlyList<StatusEntry> Status()
    {
        var r = Run("status", "--porcelain=v1", "-z");
        Must(r, "Reading the project status");
        return StatusParser.Parse(r.Output);
    }

    /// <summary>How many paths have unsaved changes (what the "unsent changes" hint counts).</summary>
    public int ChangeCount() => Status().Count;

    /// <summary>
    /// How far HEAD and the base branch on GitHub (as of the last fetch) have moved apart: commits of
    /// yours not in it yet, and commits in it that you do not have. Null when this computer does not
    /// know the base branch on GitHub.
    /// </summary>
    public SyncCount? CompareWithBase(string baseBranch)
    {
        if (!RefExists("refs/remotes/" + Origin + "/" + baseBranch)) return null;
        var r = Run("rev-list", "--left-right", "--count", Origin + "/" + baseBranch + "...HEAD");
        if (!r.Succeeded) return null;
        var parts = r.Output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2 && int.TryParse(parts[0], out var behind) && int.TryParse(parts[1], out var ahead)
            ? new SyncCount(ahead, behind)
            : null;
    }

    /// <summary>The URL of origin, or null when the project has no GitHub connection.</summary>
    public string? OriginUrl()
    {
        var r = Run("remote", "get-url", Origin);
        if (!r.Succeeded) return null;
        var url = r.Output.Trim();
        return url.Length == 0 ? null : url;
    }

    /// <summary>The GitHub project ("owner/name") origin points to, or null when origin is missing or not on GitHub.</summary>
    public string? GitHubRepo() => ParseGitHubRepo(OriginUrl());

    /// <summary>
    /// "owner/name" out of a GitHub address: https://github.com/owner/name(.git), git@github.com:owner/name.git,
    /// ssh://git@github.com/owner/name. Null for anything else (Get-OriginFull of the PowerShell app).
    /// </summary>
    public static string? ParseGitHubRepo(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(
            url.Trim().TrimEnd('/'), @"github\.com[:/]+([^/\s]+)/([^/\s]+?)(\.git)?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value + "/" + m.Groups[2].Value : null;
    }

    private GitResult Run(params string[] args)
        => _git.Run(Directory, Quiet.Concat(args).ToArray());

    private static void Must(GitResult result, string what)
    {
        if (!result.Succeeded) throw new GitException(what, result);
    }

    private static List<string> Lines(string text)
        => text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
}
