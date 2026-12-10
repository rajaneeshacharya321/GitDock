using System.Globalization;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>What a backup run did. <see cref="Lines"/> are plain-words log lines, one per repository plus a summary.</summary>
public sealed record MigrationBackupResult(string Folder, int Saved, int Failed, bool Cancelled, IReadOnlyList<string> Lines);

/// <summary>
/// "Backup to folder" of the Migrate page (MIG-03, ps:3523): a full mirror copy (all branches, tags and history) of
/// the ticked repositories into <c>&lt;folder&gt;/&lt;account&gt;_backup_&lt;date&gt;/&lt;name&gt;.git</c>. Only reads GitHub.
/// </summary>
public sealed class MigrationBackup
{
    private static readonly TimeSpan GitTimeout = TimeSpan.FromMinutes(20);
    private static readonly Regex RepoName = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private readonly IToolRunner _git;
    private readonly Func<string, string, string> _url;

    /// <param name="git">git signed in as the account that owns the repositories (see <see cref="MigrationCodeStep.CreateGitRunnerAs"/>).</param>
    /// <param name="url">(owner, name) to the address git uses; tests point it at local folders.</param>
    public MigrationBackup(IToolRunner git, Func<string, string, string>? url = null)
    {
        _git = git;
        _url = url ?? ((owner, name) => $"https://github.com/{owner}/{name}.git");
    }

    /// <summary>The folder one run writes into: "alice_backup_2026-12-10" inside <paramref name="parent"/>.</summary>
    public static string RunFolder(string parent, string from, DateTimeOffset date)
        => Path.Combine(parent, $"{from}_backup_{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");

    public MigrationBackupResult Run(
        string from, IReadOnlyList<MigrationRepo> repos, string parent, DateTimeOffset date,
        Action<string>? progress = null, CancellationToken cancel = default)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        var root = RunFolder(parent, from, date);
        Directory.CreateDirectory(root);

        var lines = new List<string>();
        int saved = 0, failed = 0;
        var cancelled = false;
        void Say(string line)
        {
            lines.Add(line);
            progress?.Invoke(line);
        }

        for (var i = 0; i < repos.Count; i++)
        {
            if (cancel.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
            var name = repos[i].Name;
            if (!RepoName.IsMatch(name) || name is "." or "..")
            {
                failed++;
                Say($"[{name}] FAILED: not a repository name.");
                continue;
            }
            var dest = Path.Combine(root, name + ".git");
            if (Directory.Exists(dest))
            {
                failed++;
                Say($"[{name}] FAILED: the folder {dest} is already there. Pick another folder or remove it first.");
                continue;
            }
            progress?.Invoke($"Backup {i + 1} of {repos.Count}: {name}");
            var cloned = _git.Run(root, new[] { "clone", "--mirror", _url(from, name), dest }, GitTimeout);
            if (cloned.Succeeded)
            {
                saved++;
                Say($"[{name}] saved.");
            }
            else
            {
                failed++;
                Say($"[{name}] FAILED: {cloned.Text.Trim()}");
            }
        }

        Say($"Backups are in {root} ({saved} saved, {failed} failed" + (cancelled ? ", stopped before the end" : string.Empty)
            + "). Restore one with: git clone <folder>.git");
        return new MigrationBackupResult(root, saved, failed, cancelled, lines);
    }
}
