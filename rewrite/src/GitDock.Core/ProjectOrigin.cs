namespace GitDock.Core;

/// <summary>Points an existing project at another GitHub repository (REPO-02 "Use for project").</summary>
public static class ProjectOrigin
{
    /// <summary>Adds or replaces "origin". Only the local setting changes; no files and nothing on GitHub.</summary>
    public static RepoActionResult Use(GitRunner git, string folder, string owner, string name)
    {
        if (!RepoActions.IsValidName(owner) || !RepoActions.IsValidName(name))
            return new(false, "That repository name is not valid.");
        var repo = new GitRepo(git, folder);
        if (!repo.IsRepository()) return new(false, "This folder is not a git repository yet: " + folder);
        var url = $"https://github.com/{owner}/{name}.git";
        var r = git.Run(folder, ["remote", repo.OriginUrl() == null ? "add" : "set-url", "origin", url]);
        return r.Succeeded
            ? new(true, $"This project now points at {owner}/{name}.")
            : new(false, "Could not change the link: " + r.Text.Trim());
    }
}
