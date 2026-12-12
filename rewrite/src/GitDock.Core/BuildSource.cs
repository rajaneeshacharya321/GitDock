using System.IO.Compression;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <param name="IsZip">The source is a ZIP file (worked on in GitDock's own working copy), not a folder.</param>
/// <param name="IsAndroid">The source has a settings.gradle or settings.gradle.kts (top level for a folder, anywhere for a ZIP).</param>
/// <param name="Repo">The repository text to put in the form: what was already typed, the folder's own GitHub origin, or a name made from the source's name.</param>
/// <param name="Workflows">The workflow files the source already has, sorted.</param>
/// <param name="Type">The build type to pick: Android APK for an Android project, an existing workflow when there is one, else what was already chosen.</param>
/// <param name="Workflow">The workflow file to show: the best existing one, else what was already typed.</param>
public sealed record SourceInfo(
    bool IsZip, bool IsAndroid, string Repo, IReadOnlyList<string> Workflows, BuildType Type, string Workflow);

/// <summary>
/// Looks at the folder or ZIP typed in the Project card and fills in what can be known from it
/// (Init-FromSource, ps:1045-1068; Zip-HasAndroid, ps:1036; Zip-Workflows, ps:1405; Get-RepoDir, ps:1069).
/// Reads only; nothing is written.
/// </summary>
public static class BuildSource
{
    /// <summary>
    /// The small label on the project card (ps:1090-1099): the branch of a project folder, "new repository"
    /// for a folder without git, "branch: main" for a ZIP, and nothing when the source does not exist.
    /// </summary>
    public static string BranchLabel(GitRunner git, string? source)
    {
        var path = (source ?? "").Trim();
        if (path.Length == 0) return "";
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return File.Exists(path) ? "branch: main" : "";
        if (!Directory.Exists(path)) return "";
        var dotGit = Path.Combine(path, ".git");
        if (!Directory.Exists(dotGit) && !File.Exists(dotGit)) return "new repository";
        return "branch: " + (new GitRepo(git, path).CurrentBranch() ?? "(none yet)");
    }

    public static bool IsZipPath(string? source)
        => !string.IsNullOrWhiteSpace(source) && source.Trim().EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Letters, digits, dot, underscore and dash only; runs of anything else become one dash (Safe-Name, ps:768).</summary>
    public static string SafeName(string? text)
    {
        var name = Regex.Replace(text ?? "", @"[^A-Za-z0-9._-]+", "-").Trim('-', '.');
        return name.Length == 0 ? "project" : name;
    }

    /// <summary>
    /// A repository name from a folder or ZIP name: a trailing number such as "app (2)" or "app-3" is dropped
    /// (a browser's duplicate download), then <see cref="SafeName"/>.
    /// </summary>
    public static string RepoFromName(string leaf)
    {
        var clean = Regex.Replace(leaf, @"[\s_\-(]*\d+[\s_\-)]*$", "");
        return SafeName(clean.Length == 0 ? leaf : clean);
    }

    /// <summary>The folder the work happens in: the source itself, or for a ZIP a folder named after the repository under <paramref name="workRoot"/>.</summary>
    public static string WorkFolder(string source, string? repo, string workRoot)
    {
        if (!IsZipPath(source)) return source;
        var name = (repo ?? "").Split('/')[^1];
        return Path.Combine(workRoot, name.Length == 0 ? "project" : name);
    }

    /// <summary>"owner/name" from a GitHub remote address, or null when it is not a GitHub address (Get-OriginFull, ps:1078).</summary>
    public static string? RepoFromRemoteUrl(string? url)
    {
        var m = Regex.Match((url ?? "").Trim(), @"github\.com[:/]+([^/\s]+)/([^/\s]+?)(\.git)?\z", RegexOptions.CultureInvariant);
        return m.Success ? m.Groups[1].Value + "/" + m.Groups[2].Value : null;
    }

    /// <param name="source">A folder or ZIP path. A path that does not exist gives null.</param>
    /// <param name="typedRepo">What the Repository box holds now; kept when not empty.</param>
    /// <param name="currentType">The build type chosen now; only <see cref="BuildType.CommitOnly"/> is replaced.</param>
    /// <param name="currentWorkflow">The workflow file typed now; replaced only when the source has workflows and none is that name.</param>
    /// <param name="remoteUrl">Gives the origin address of a folder (null when it has none); pass null to skip the lookup.</param>
    public static SourceInfo? Inspect(string? source, string? typedRepo, BuildType currentType, string? currentWorkflow,
        Func<string, string?>? remoteUrl = null)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        var path = source.Trim();
        var isZip = IsZipPath(path);
        if (isZip ? !File.Exists(path) : !Directory.Exists(path)) return null;

        bool android;
        IReadOnlyList<string> workflows;
        if (isZip)
        {
            (android, workflows) = ReadZip(path);
        }
        else
        {
            android = Directory.EnumerateFiles(path, "settings.gradle*", SearchOption.TopDirectoryOnly)
                .Any(f => Regex.IsMatch(Path.GetFileName(f), @"^settings\.gradle(\.kts)?\z"));
            workflows = AndroidWorkflow.Find(path);
        }

        var repo = (typedRepo ?? "").Trim();
        if (repo.Length == 0 && !isZip && remoteUrl != null)
            repo = RepoFromRemoteUrl(remoteUrl(path)) ?? "";
        if (repo.Length == 0)
        {
            var leaf = isZip ? Path.GetFileNameWithoutExtension(path) : Path.GetFileName(path.TrimEnd('/', '\\'));
            repo = RepoFromName(leaf);
        }

        var workflow = string.IsNullOrWhiteSpace(currentWorkflow) ? AndroidWorkflow.DefaultFileName : currentWorkflow.Trim();
        if (workflows.Count > 0 && !workflows.Contains(workflow)) workflow = AndroidWorkflow.Best(workflows);

        var type = currentType;
        if (type == BuildType.CommitOnly)
        {
            if (android) type = BuildType.AndroidApk;
            else if (workflows.Count > 0) type = BuildType.ExistingWorkflow;
        }
        return new SourceInfo(isZip, android, repo, workflows, type, workflow);
    }

    private static (bool Android, IReadOnlyList<string> Workflows) ReadZip(string zip)
    {
        var android = false;
        var workflows = new List<string>();
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (Regex.IsMatch(name, @"(^|/)settings\.gradle(\.kts)?\z")) android = true;
                var wf = Regex.Match(name, @"(^|/)\.github/workflows/([^/]+\.ya?ml)\z", RegexOptions.IgnoreCase);
                if (wf.Success) workflows.Add(wf.Groups[2].Value);
            }
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // an unreadable ZIP is reported later, when the work starts
        }
        workflows.Sort(StringComparer.OrdinalIgnoreCase);
        return (android, workflows.Distinct().ToList());
    }
}
