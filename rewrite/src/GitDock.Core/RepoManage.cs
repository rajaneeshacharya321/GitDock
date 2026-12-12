namespace GitDock.Core;

/// <summary>Outcome of a repository change. <paramref name="NeedsDeleteScope"/>: GitHub wants the delete_repo permission first.</summary>
public sealed record RepoManageResult(bool Ok, string Message, bool NeedsDeleteScope = false);

/// <summary>
/// Changing an existing repository on GitHub (REPO-03; ps: btnRpVis, btnRpDel): visibility, delete,
/// rename, archive. Every call changes real GitHub state, so the UI asks first (danger levels in design-system.md).
/// </summary>
public sealed class RepoManage(IToolRunner gh)
{
    /// <summary>True for "owner/name" where both parts follow the repository-name rule.</summary>
    public static bool IsValidFullName(string? full)
    {
        var parts = (full ?? "").Split('/');
        return parts.Length == 2 && RepoActions.IsValidName(parts[0]) && RepoActions.IsValidName(parts[1]);
    }

    /// <summary>The words that make the person confirm a delete: the full name, as in the old app.</summary>
    public static bool DeleteConfirmed(string full, string? typed)
        => typed != null && string.Equals(typed.Trim(), full, StringComparison.OrdinalIgnoreCase);

    public RepoManageResult SetVisibility(string full, bool makePublic)
    {
        if (!IsValidFullName(full)) return Invalid();
        var to = makePublic ? "public" : "private";
        var r = Run(["repo", "edit", full, "--visibility", to, "--accept-visibility-change-consequences"]);
        return r.Succeeded
            ? new(true, full + " is now " + to + ".")
            : new(false, "Could not change the visibility: " + Reason(r));
    }

    public RepoManageResult Delete(string full, string? typedName)
    {
        if (!IsValidFullName(full)) return Invalid();
        if (!DeleteConfirmed(full, typedName))
            return new(false, "The name did not match - nothing was deleted.");
        var r = Run(["repo", "delete", full, "--yes"]);
        if (r.Succeeded) return new(true, "Deleted " + full + ".");
        var text = r.Error + " " + r.Output;
        return text.Contains("delete_repo", StringComparison.OrdinalIgnoreCase)
            ? new(false, "GitHub needs one more permission (delete_repo) to delete a repository.", true)
            : new(false, "Could not delete it: " + Reason(r));
    }

    public RepoManageResult Rename(string full, string newName)
    {
        if (!IsValidFullName(full)) return Invalid();
        newName = (newName ?? "").Trim();
        if (!RepoActions.IsValidName(newName))
            return new(false, "Use only letters, numbers, dot, dash and underscore.");
        var owner = full.Split('/')[0];
        if (string.Equals(full, owner + "/" + newName, StringComparison.Ordinal))
            return new(false, "That is already its name.");
        var r = Run(["repo", "rename", newName, "-R", full, "--yes"]);
        return r.Succeeded
            ? new(true, full + " is now called " + owner + "/" + newName + ".")
            : new(false, "Could not rename it: " + Reason(r));
    }

    /// <summary>Archived repositories are read-only on GitHub until they are unarchived. Uses the API like the old app (gh 2.48 has no unarchive).</summary>
    public RepoManageResult SetArchived(string full, bool archive)
    {
        if (!IsValidFullName(full)) return Invalid();
        var r = Run(["api", "--method", "PATCH", "repos/" + full, "-F", archive ? "archived=true" : "archived=false"]);
        return r.Succeeded
            ? new(true, full + (archive ? " is archived (read-only)." : " is active again."))
            : new(false, "Could not " + (archive ? "archive" : "unarchive") + " it: " + Reason(r));
    }

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static RepoManageResult Invalid() => new(false, "That repository name is not valid.");

    private static string Reason(GitResult r)
        => (string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error).Trim();
}
