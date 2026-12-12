using System.Text.RegularExpressions;

namespace GitDock.Core;

public sealed record RepoActionResult(bool Ok, string Message, string? Folder = null);

/// <summary>Creating and cloning repositories (REPO-02, ps: New repo, Clone-RepoTo).</summary>
public sealed class RepoActions(IToolRunner gh)
{
    public static bool IsValidName(string? name)
        => name is { Length: > 0 } && name is not ("." or "..") && !name.StartsWith('-')
           && Regex.IsMatch(name, @"^[A-Za-z0-9._-]+\z");

    public RepoActionResult Create(string owner, string name, bool isPrivate)
    {
        if (!IsValidName(owner) || !IsValidName(name))
            return new(false, "Use only letters, numbers, dot, dash and underscore.");
        var full = owner + "/" + name;
        var r = gh.Run(AppContext.BaseDirectory, ["repo", "create", full, isPrivate ? "--private" : "--public"]);
        return r.Succeeded ? new(true, "Created " + full + ".") : new(false, "Could not create it: " + r.Error.Trim());
    }

    /// <summary>Clones into a new folder named after the repository, inside <paramref name="parent"/>.</summary>
    public RepoActionResult Clone(string owner, string name, string parent)
    {
        if (!IsValidName(owner) || !IsValidName(name)) return new(false, "That repository name is not valid.");
        var folder = Path.Combine(parent, name);
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            return new(false, "This folder already exists and is not empty: " + folder);
        var r = gh.Run(parent, ["repo", "clone", owner + "/" + name, folder], TimeSpan.FromMinutes(20));
        return r.Succeeded
            ? new(true, "Cloned to " + folder, folder)
            : new(false, "Could not clone: " + r.Error.Trim());
    }

    /// <summary>Full mirror (all branches, tags, history) into "name.git" inside <paramref name="parent"/>.</summary>
    public RepoActionResult Backup(string owner, string name, string parent)
    {
        if (!IsValidName(owner) || !IsValidName(name)) return new(false, "That repository name is not valid.");
        var folder = Path.Combine(parent, name + ".git");
        if (File.Exists(folder) || Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            return new(false, "This folder already exists and is not empty: " + folder);
        var r = gh.Run(parent, ["repo", "clone", owner + "/" + name, folder, "--", "--mirror"], TimeSpan.FromMinutes(20));
        return r.Succeeded
            ? new(true, "Backup saved to " + folder + " (all branches, tags and history).", folder)
            : new(false, "Could not back it up: " + r.Error.Trim());
    }
}
