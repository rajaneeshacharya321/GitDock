using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>Forking, syncing, starring and watching repositories (REPO-04; ps: btnRpFork, btnRpSync, btnRpStar, Add-RepoMenu).</summary>
public sealed class RepoSocial(IToolRunner gh)
{
    private const string BadSpec = "Please type a repository like owner/name or paste its GitHub link.";

    /// <summary>"owner/name" from owner/name or a GitHub link (https://github.com/owner/name(.git), extra path parts ignored). Null when it is neither.</summary>
    public static string? ParseSpec(string? text)
    {
        var x = (text ?? "").Trim().TrimEnd('/');
        x = Regex.Replace(x, @"^(https?://)?(www\.)?github\.com/", "", RegexOptions.IgnoreCase);
        x = Regex.Replace(x, @"\.git$", "", RegexOptions.IgnoreCase);
        var parts = x.Split('/');
        return parts.Length >= 2 && RepoActions.IsValidName(parts[0]) && RepoActions.IsValidName(parts[1])
            ? parts[0] + "/" + parts[1]
            : null;
    }

    /// <summary>Copies a repository into the signed-in account without downloading it.</summary>
    public RepoManageResult Fork(string? text)
    {
        if (ParseSpec(text) is not { } spec) return new(false, BadSpec);
        var r = Run(["repo", "fork", spec, "--clone=false"]);
        return r.Succeeded
            ? new(true, "Forked " + spec + " into your account.")
            : new(false, "Could not fork it: " + Reason(r));
    }

    /// <summary>Brings a fork up to date with the repository it was forked from.</summary>
    public RepoManageResult SyncFork(string full)
    {
        if (!RepoManage.IsValidFullName(full)) return Invalid();
        var r = Run(["repo", "sync", full]);
        return r.Succeeded
            ? new(true, full + " is now up to date with the repository it was forked from.")
            : new(false, "Could not sync it (is it a fork?): " + Reason(r));
    }

    public RepoManageResult SetStar(string full, bool star)
    {
        if (!RepoManage.IsValidFullName(full)) return Invalid();
        var r = Run(["api", "--method", star ? "PUT" : "DELETE", "user/starred/" + full]);
        return r.Succeeded
            ? new(true, (star ? "Starred " : "Unstarred ") + full + ".")
            : new(false, "Could not " + (star ? "star" : "unstar") + " it: " + Reason(r));
    }

    public RepoManageResult SetWatch(string full, bool watch)
    {
        if (!RepoManage.IsValidFullName(full)) return Invalid();
        var args = watch
            ? new[] { "api", "--method", "PUT", "repos/" + full + "/subscription", "-F", "subscribed=true" }
            : ["api", "--method", "DELETE", "repos/" + full + "/subscription"];
        var r = Run(args);
        return r.Succeeded
            ? new(true, (watch ? "Watching " : "Stopped watching ") + full + ".")
            : new(false, "Could not " + (watch ? "watch" : "stop watching") + " it: " + Reason(r));
    }

    private GitResult Run(string[] args) => gh.Run(AppContext.BaseDirectory, args);

    private static RepoManageResult Invalid() => new(false, "That repository name is not valid.");

    private static string Reason(GitResult r)
        => (string.IsNullOrWhiteSpace(r.Error) ? r.Output : r.Error).Trim();
}
