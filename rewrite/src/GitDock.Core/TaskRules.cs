using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>
/// Pure rules of the "Simple flow" (Start a task / Send for review / Get latest), ported from the
/// PowerShell app (Flow-Slug, Flow-IsShared, Flow-Base and the branch naming of "Start a task").
/// No git calls here: callers pass in what they already know about the repository.
/// </summary>
public static class TaskRules
{
    public const string TaskPrefix = "task/";
    public const int MaxSlugLength = 40;

    /// <summary>Branches that hold shared work and must never be used as a task branch.</summary>
    private static readonly string[] SharedNames = { "main", "master", "staging", "develop" };

    /// <summary>
    /// Turns the words a person typed into a branch-safe slug: lower case, letters and digits only,
    /// single dashes between words, at most 40 characters, never starting or ending with a dash.
    /// Returns an empty string when nothing usable is left.
    /// </summary>
    public static string Slug(string? text)
    {
        var s = Regex.Replace((text ?? string.Empty).ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (s.Length > MaxSlugLength) s = s[..MaxSlugLength].Trim('-');
        return s;
    }

    /// <summary>
    /// True for branches that GitDock must refuse to send work from: the base branch itself and the
    /// usual shared names (main, master, staging, develop). Comparison ignores upper/lower case.
    /// </summary>
    public static bool IsSharedBranch(string? branch, string baseBranch)
    {
        if (string.IsNullOrEmpty(branch)) return false;
        if (string.Equals(branch, baseBranch, StringComparison.OrdinalIgnoreCase)) return true;
        return SharedNames.Contains(branch, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The branch that reviewed work flows into: staging when the club project has one; otherwise the
    /// branch the remote's HEAD points to; otherwise main, then master, when they exist; otherwise the
    /// default branch GitHub reports; otherwise "main".
    /// </summary>
    /// <param name="remoteBranches">Names of the branches on GitHub (without "origin/").</param>
    /// <param name="remoteHead">What origin/HEAD points to, if known (without "origin/").</param>
    /// <param name="githubDefault">The default branch reported by GitHub, if it was asked.</param>
    public static string ChooseBase(IReadOnlyCollection<string> remoteBranches, string? remoteHead, string? githubDefault)
    {
        if (Has(remoteBranches, "staging")) return "staging";
        if (!string.IsNullOrWhiteSpace(remoteHead)) return remoteHead.Trim();
        foreach (var name in new[] { "main", "master" })
            if (Has(remoteBranches, name)) return name;
        if (!string.IsNullOrWhiteSpace(githubDefault)) return githubDefault.Trim();
        return "main";
    }

    /// <summary>
    /// The name for a new task branch: "task/" plus the slug of what the person typed. An empty slug
    /// becomes "task-yyyyMMdd-HHmm" from <paramref name="now"/>. If the name is already taken
    /// (<paramref name="exists"/>), "-2", "-3", ... is added until it is free.
    /// </summary>
    public static string NewTaskBranch(string? typedName, Func<string, bool> exists, DateTime now)
    {
        var slug = Slug(typedName);
        if (slug.Length == 0) slug = "task-" + now.ToString("yyyyMMdd-HHmm", System.Globalization.CultureInfo.InvariantCulture);

        var name = TaskPrefix + slug;
        var n = 2;
        while (exists(name))
        {
            name = TaskPrefix + slug + "-" + n;
            n++;
        }
        return name;
    }

    private static bool Has(IReadOnlyCollection<string> branches, string name)
        => branches.Contains(name, StringComparer.OrdinalIgnoreCase);
}
