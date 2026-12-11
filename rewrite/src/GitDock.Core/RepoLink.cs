using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What <see cref="RepoLink.Ensure"/> did about the GitHub side of a project.</summary>
public enum RepoLinkKind
{
    /// <summary>The folder already pointed at a GitHub repository; nothing was connected or created.</summary>
    AlreadyLinked,
    /// <summary>The repository already existed on GitHub and the folder was connected to it.</summary>
    LinkedExisting,
    /// <summary>The repository did not exist; it was created and connected.</summary>
    Created,
}

/// <param name="Ok">False when something that had to work did not; see <paramref name="Message"/>.</param>
/// <param name="Message">The reason when not Ok; otherwise the last log line.</param>
/// <param name="Repo">The repository the project now belongs to ("owner/name"). It can differ from what was
/// asked for when the folder was already linked to another one.</param>
/// <param name="Lines">What to write to the log, in order (the Write-Log lines of ps:1337-1386).</param>
public sealed record RepoLinkResult(bool Ok, string Message, string Repo, RepoLinkKind Kind, IReadOnlyList<string> Lines);

/// <summary>
/// Makes sure a project folder is a git repository connected to a GitHub repository: starts git when
/// needed, connects to the repository when GitHub already has it, creates it (private or public)
/// when not, lines a brand-new local history up with the one on GitHub, and sets the commit name and
/// e-mail when none is set. A port of Ensure-Repo (ps:1337-1386). The GitHub CLI is only asked
/// about the repository and to create it; the folder is changed through git.
/// </summary>
public sealed class RepoLink
{
    private static readonly TimeSpan NetworkTimeout = TimeSpan.FromMinutes(5);
    private static readonly Regex RepoText = new(@"^[A-Za-z0-9._-]+(/[A-Za-z0-9._-]+)?$", RegexOptions.Compiled);

    private readonly GitRunner _git;
    private readonly IToolRunner _gh;
    private readonly Func<string, string> _remoteUrl;

    /// <param name="remoteUrl">The address git connects to for "owner/name". Tests point it at a local
    /// repository; the default is the GitHub web address.</param>
    public RepoLink(GitRunner git, IToolRunner gh, Func<string, string>? remoteUrl = null)
    {
        _git = git;
        _gh = gh;
        _remoteUrl = remoteUrl ?? (full => $"https://github.com/{full}.git");
    }

    /// <summary>
    /// True for "my-project" or "owner/my-project" (letters, numbers, dot, dash, underscore; the PowerShell
    /// rule, ps:1440). A text that starts with a dash is refused too, so gh can never read it as an option.
    /// </summary>
    public static bool IsValidRepoText(string? text)
        => text is not null && RepoText.IsMatch(text.Trim()) && !text.Trim().StartsWith('-');

    /// <summary>"owner/name" for what the person typed: a bare name gets the signed-in login in front.</summary>
    public static string FullName(string text, string login)
    {
        var t = text.Trim();
        return t.Contains('/') ? t : login + "/" + t;
    }

    /// <param name="folder">The project folder (created when missing).</param>
    /// <param name="repo">"name" or "owner/name", as typed.</param>
    /// <param name="login">The signed-in GitHub account.</param>
    /// <param name="userId">Its numeric id (for the private commit e-mail).</param>
    /// <param name="isPrivate">Used only when the repository has to be created.</param>
    public RepoLinkResult Ensure(string folder, string repo, string login, long userId, bool isPrivate)
    {
        var lines = new List<string>();
        if (!IsValidRepoText(repo))
            return Fail(repo, "Repository must look like my-project or owner/my-project (letters, numbers, dot, dash, underscore).", lines);
        if (!ClubClient.IsValidLogin(login))
            return Fail(repo, $"\"{login}\" is not a GitHub user name.", lines);

        var full = FullName(repo, login);
        Directory.CreateDirectory(folder);

        var fresh = false;
        if (!Directory.Exists(Path.Combine(folder, ".git")) && !File.Exists(Path.Combine(folder, ".git")))
        {
            var init = Git(folder, "init");
            if (!init.Succeeded) return Fail(full, "git init failed: " + init.Text, lines);
            Git(folder, "checkout", "-B", "main");
            fresh = true;
        }

        var kind = RepoLinkKind.AlreadyLinked;
        var remoteExists = false;
        var origin = new GitRepo(_git, folder).GitHubRepo();
        if (origin is not null)
        {
            if (!string.Equals(origin, full, StringComparison.OrdinalIgnoreCase))
                lines.Add($"This project is already linked to {origin} - using that repository.");
            full = origin;
            remoteExists = true;
        }
        else
        {
            remoteExists = Gh(folder, "repo", "view", full).Succeeded;
            if (remoteExists)
            {
                lines.Add($"Repository {full} found - linking to it.");
                var add = Git(folder, "remote", "add", "origin", _remoteUrl(full));
                if (!add.Succeeded) return Fail(full, "git remote add failed: " + add.Text, lines);
                kind = RepoLinkKind.LinkedExisting;
            }
            else
            {
                lines.Add($"Creating repository {full} ...");
                var create = Gh(folder, "repo", "create", full, isPrivate ? "--private" : "--public",
                    "--source", ".", "--remote", "origin");
                if (!create.Succeeded) return Fail(full, "Create repository failed: " + create.Text, lines);
                kind = RepoLinkKind.Created;
            }
        }

        if (fresh && remoteExists) LineUp(folder, full, lines);

        if (Git(folder, "config", "--get", "user.name").Output.Trim().Length == 0)
            Git(folder, "config", "user.name", login);
        if (Git(folder, "config", "--get", "user.email").Output.Trim().Length == 0)
            Git(folder, "config", "user.email", $"{userId}+{login}@users.noreply.github.com");

        return new RepoLinkResult(true, lines.Count > 0 ? lines[^1] : $"Using {full}.", full, kind, lines);
    }

    /// <summary>
    /// Puts a new local history on the branch GitHub already uses, so the first push is a normal one.
    /// The files stay exactly as they are. Skipped quietly when GitHub cannot be reached.
    /// </summary>
    private void LineUp(string folder, string full, List<string> lines)
    {
        var view = Gh(folder, "repo", "view", full, "--json", "defaultBranchRef", "--jq", ".defaultBranchRef.name");
        var branch = view.Output.Trim();
        if (branch.Length == 0 || !GitBranchActions.IsValidName(branch)) return;

        if (!Git(folder, NetworkTimeout, "fetch", "origin", branch).Succeeded) return;
        Git(folder, "checkout", "-B", branch);
        if (Git(folder, "reset", "origin/" + branch).Succeeded)
            lines.Add($"Linked to the existing history on branch {branch}.");
    }

    private GitResult Git(string folder, params string[] args) => _git.Run(folder, args);

    private GitResult Git(string folder, TimeSpan timeout, params string[] args) => _git.Run(folder, args, timeout);

    private GitResult Gh(string folder, params string[] args) => _gh.Run(folder, args, NetworkTimeout);

    private static RepoLinkResult Fail(string repo, string message, List<string> lines)
        => new(false, message, repo, RepoLinkKind.AlreadyLinked, lines);
}
