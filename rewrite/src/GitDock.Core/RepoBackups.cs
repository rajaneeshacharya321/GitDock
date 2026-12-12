using System.Globalization;

namespace GitDock.Core;

/// <summary>One backup folder: which repository, when it was last backed up, how big it is.</summary>
public sealed record BackupRow(string Repo, DateTime When, double Megabytes, string Folder, string Path)
{
    /// <summary>The list line, for example "me/app - 2026-12-12 10:30 - 4.2 MB".</summary>
    public string Line => $"{Repo}  -  {When.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}  -  {Megabytes.ToString("0.0", CultureInfo.InvariantCulture)} MB";
}

/// <param name="Folder">The mirror folder; null when nothing was written.</param>
public sealed record BackupResult(bool Ok, string Message, string? Folder = null);

/// <param name="Lines">Plain-words log lines, one per repository.</param>
public sealed record BackupAllResult(int Done, int Failed, IReadOnlyList<string> Lines)
{
    public string Summary => $"Backups: {Done} done, {Failed} failed.";
}

/// <summary>
/// Mirror copies of GitHub repositories (BAK-01; ps:4380-4412, 4466-4483). Every repository gets one folder
/// "owner__name.git" under <c>root</c> holding all branches, tags and history. The first backup is
/// <c>git clone --mirror</c>, later ones <c>git remote update</c>. Only reads from GitHub; never throws for a
/// failing command.
/// </summary>
/// <param name="git">git signed in as the account that may read the repositories (see
/// <see cref="MigrationCodeStep.CreateGitRunnerAs"/>).</param>
/// <param name="root">The folder that holds the backups.</param>
/// <param name="url">(owner/name) to the address git uses; tests point it at local folders.</param>
/// <param name="now">The clock, for the "last backup" mark.</param>
public sealed class RepoBackups(IToolRunner git, string root, Func<string, string>? url = null, Func<DateTime>? now = null)
{
    private const string MarkFile = "gitdock-last-backup.txt";
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(20);

    /// <summary>The usual place: Documents\GitDock Backups.</summary>
    public static string DefaultRoot()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GitDock Backups");

    public string Root => root;

    /// <summary>"owner/name" when the text is one (letters, numbers, dot, dash, underscore); otherwise null.</summary>
    public static string? CheckFull(string? text)
    {
        var parts = (text ?? "").Trim().Split('/');
        return parts.Length == 2 && RepoActions.IsValidName(parts[0]) && RepoActions.IsValidName(parts[1])
            ? parts[0] + "/" + parts[1]
            : null;
    }

    /// <summary>The folder name of a repository: "owner/name" becomes "owner__name.git".</summary>
    public static string FolderName(string full) => full.Replace('/', '_').Insert(full.IndexOf('/'), "_") + ".git";

    /// <summary>Back from a folder name to "owner/name"; the first double underscore is the separator.</summary>
    public static string RepoFromFolderName(string folder)
    {
        var name = folder.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? folder[..^4] : folder;
        var at = name.IndexOf("__", StringComparison.Ordinal);
        return at < 0 ? name : name[..at] + "/" + name[(at + 2)..];
    }

    public string Dir(string full) => Path.Combine(root, FolderName(full));

    /// <summary>Creates the backup of one repository, or brings an existing one up to date.</summary>
    public BackupResult Backup(string? repo)
    {
        if (CheckFull(repo) is not { } full) return new(false, "That is not a repository name (owner/name).");
        var dest = Dir(full);
        var exists = File.Exists(Path.Combine(dest, "HEAD"));
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(false, "Could not make the backup folder: " + ex.Message);
        }

        GitResult r;
        if (exists)
        {
            r = git.Run(dest, ["remote", "update"], GitTimeout);
        }
        else
        {
            // A half-made folder from a failed first try would block the clone.
            if (Directory.Exists(dest) && !Directory.EnumerateFileSystemEntries(dest).Any()) TryDelete(dest);
            if (Directory.Exists(dest) || File.Exists(dest))
                return new(false, "Backup of " + full + " failed: the folder is in the way: " + dest);
            var address = url?.Invoke(full) ?? $"https://github.com/{full}.git";
            r = git.Run(root, ["clone", "--mirror", address, dest], GitTimeout);
            if (!r.Succeeded) TryDelete(dest);
        }
        if (!r.Succeeded) return new(false, "Backup of " + full + " failed: " + r.Text.Trim());

        try
        {
            File.WriteAllText(Path.Combine(dest, MarkFile), (now?.Invoke() ?? DateTime.Now).ToString("o", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the copy is fine without its mark */ }
        return new(true, $"Backup of {full} {(exists ? "updated" : "created")}: {dest}", dest);
    }

    /// <summary>Backs up each repository in turn. A failed one is counted and the rest go on; a cancel throws.</summary>
    public BackupAllResult BackupAll(IEnumerable<string?> repos, Action<string>? log = null, CancellationToken ct = default)
    {
        var lines = new List<string>();
        int done = 0, failed = 0;
        foreach (var full in DistinctRepos(repos))
        {
            ct.ThrowIfCancellationRequested();
            log?.Invoke("Backing up " + full + "...");
            var r = Backup(full);
            if (r.Ok) done++; else failed++;
            lines.Add(r.Message);
            log?.Invoke(r.Message);
        }
        return new(done, failed, lines);
    }

    /// <summary>
    /// The GitHub repository of each project (ps:4472): what its work folder's origin points at, otherwise the repository
    /// saved in the project. Projects without either are left out; each repository appears once.
    /// </summary>
    public static IReadOnlyList<string> ProjectRepos(IEnumerable<ProjectSettings> projects, GitRunner git, string workRoot)
    {
        var found = new List<string?>();
        foreach (var p in projects)
        {
            string? full = null;
            var folder = BuildSource.WorkFolder(p.Source, p.Repo, workRoot);
            if (Directory.Exists(folder))
            {
                var repo = new GitRepo(git, folder);
                if (repo.IsRepository()) full = BuildSource.RepoFromRemoteUrl(repo.OriginUrl());
            }
            found.Add(full ?? p.Repo);
        }
        return DistinctRepos(found);
    }

    /// <summary>The valid repository names once each (upper and lower case count as the same), in the given order.</summary>
    public static IReadOnlyList<string> DistinctRepos(IEnumerable<string?> repos)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var text in repos)
            if (CheckFull(text) is { } full && seen.Add(full)) list.Add(full);
        return list;
    }

    /// <summary>The backups found in the folder, sorted by name. Empty when there is none.</summary>
    public IReadOnlyList<BackupRow> List()
    {
        var rows = new List<BackupRow>();
        if (!Directory.Exists(root)) return rows;
        try
        {
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories("*.git").OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
            {
                var when = dir.LastWriteTime;
                try
                {
                    var mark = Path.Combine(dir.FullName, MarkFile);
                    if (File.Exists(mark)
                        && DateTime.TryParse(File.ReadAllText(mark).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var read))
                        when = read.Kind == DateTimeKind.Utc ? read.ToLocalTime() : read;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                rows.Add(new BackupRow(RepoFromFolderName(dir.Name), when, Math.Round(SizeOf(dir) / 1048576.0, 1), dir.Name, dir.FullName));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return rows;
    }

    private static long SizeOf(DirectoryInfo dir)
    {
        long sum = 0;
        try
        {
            foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories)) sum += f.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return sum;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal); // git leaves read-only object files
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
