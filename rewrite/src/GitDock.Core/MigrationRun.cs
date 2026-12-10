using System.Globalization;
using System.Text;

namespace GitDock.Core;

/// <summary>
/// The check boxes of the Migrate page (ps:2289 Get-MigOptions). Defaults match the old app: issues, pull
/// requests, collaborators and "make everything private" start off; everything else starts on.
/// </summary>
public sealed record MigrationOptions
{
    public bool Wiki { get; init; } = true;
    public bool Releases { get; init; } = true;
    public bool Labels { get; init; } = true;
    public bool Issues { get; init; }
    public bool PullRequests { get; init; }
    public bool Variables { get; init; } = true;
    public bool Collaborators { get; init; }
    public bool Pages { get; init; } = true;
    public bool Stars { get; init; } = true;
    public bool Gists { get; init; } = true;
    public bool MakePrivate { get; init; }

    /// <summary>When the new account already has the repository: false = skip it, true = force the old content over it.</summary>
    public bool Overwrite { get; init; }

    /// <summary>True when the run creates things one by one that can send notifications (the extra warning of the old app).</summary>
    public bool IsSlowAndNoisy => Issues || PullRequests || Collaborators;
}

/// <summary>What a whole run did: the Markdown report and the counts.</summary>
public sealed record MigrationOutcome(string Report, int Done, int Failed, bool Cancelled);

/// <summary>
/// Every step of a migration, already bound to the two accounts. <see cref="MigrationSteps"/> is the real one;
/// tests use a fake that records the order of the calls.
/// </summary>
public interface IMigrationSteps
{
    /// <summary>The login GitHub reports for the stored sign-in of the old (true) or new (false) account.</summary>
    string WhoAmI(bool source);

    /// <summary>Throws with a plain-words reason when git cannot read the old repository.</summary>
    void CheckDownload(MigrationRepo repo, string workFolder);

    MigrationCodeResult CopyCode(MigrationRepo repo, string workFolder, bool overwrite, bool makePrivate);
    IReadOnlyList<string> CopyWiki(MigrationRepo repo, string workFolder);
    IReadOnlyList<string> CopyLabels(MigrationRepo repo);
    IReadOnlyList<string> CopyReleases(MigrationRepo repo, string workFolder, CancellationToken cancel);
    IReadOnlyList<string> CopyIssues(MigrationRepo repo, MigrationIssueOptions options, CancellationToken cancel);
    IReadOnlyList<string> CopyVariables(MigrationRepo repo);
    IReadOnlyList<string> CopyCollaborators(MigrationRepo repo);
    IReadOnlyList<string> CopyPages(MigrationRepo repo);
    IReadOnlyList<string> Archive(MigrationRepo repo);

    IReadOnlyList<string> CopyAccount(
        MigrationAccountOptions options, IReadOnlySet<string> alreadyCopiedGists, Action<string> gistCopied,
        CancellationToken cancel);
}

/// <summary>
/// Runs a whole migration (MIG-02/MIG-03): checks the two sign-ins, copies every repository in the order of
/// Migrate-One (code, wiki, labels, releases, issues, variables, collaborators, Pages, archive), then the
/// account-level things once, and writes the Markdown report. Ported from Invoke-Migration and Describe-Plan
/// of the PowerShell app. This CHANGES the new account; the old one is only read.
/// </summary>
public sealed class MigrationRun
{
    private readonly IMigrationSteps _steps;
    private readonly string _from;
    private readonly string _to;

    public MigrationRun(IMigrationSteps steps, string from, string to)
    {
        if (!ClubClient.IsValidLogin(from)) throw new ArgumentException($"\"{from}\" is not a GitHub user name.", nameof(from));
        if (!ClubClient.IsValidLogin(to)) throw new ArgumentException($"\"{to}\" is not a GitHub user name.", nameof(to));
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The two accounts must be different.", nameof(to));
        _steps = steps;
        _from = from;
        _to = to;
    }

    /// <summary>The question asked before a run starts (ps:3514-3516).</summary>
    public static string ConfirmText(string from, string to, int count, MigrationOptions options)
    {
        var text = $"Copy {count} repositories from {from} to {to}?\n\nNothing is deleted or changed on {from}. "
            + $"The copies are created on {to}.";
        if (options.IsSlowAndNoisy)
            text += "\n\nIssues, comments and invitations are created one by one. This is slow and can send notifications.";
        return text + "\n\nYou can stop at any time. Continue?";
    }

    /// <summary>The plan preview (ps:2302 Describe-Plan): what will be copied and what GitHub does not allow.</summary>
    public static string Plan(string from, string to, IReadOnlyList<MigrationRepo> repos, MigrationOptions options)
    {
        var lines = new List<string>
        {
            "MIGRATION PLAN",
            $"  from  {from}",
            $"  to    {to}",
            string.Empty,
            string.Create(CultureInfo.InvariantCulture,
                $"Repositories: {repos.Count}   (about {Math.Round(repos.Sum(r => r.SizeKb) / 1024.0, 1)} MB of code)"),
        };
        foreach (var repo in repos)
            lines.Add($"   - {repo.Name}  ({(repo.IsPrivate || options.MakePrivate ? "private" : "public")})");

        lines.Add(string.Empty);
        lines.Add("Copied for every repository:");
        lines.Add("   - all branches, tags and the complete commit history (dates and authors unchanged)");
        void Add(bool on, string what)
        {
            if (on) lines.Add("   - " + what);
        }
        Add(options.Wiki, "wiki");
        Add(options.Releases, "releases with their files");
        Add(options.Labels, "labels");
        Add(options.Issues, "issues and comments");
        Add(options.PullRequests, "pull requests, as closed records");
        Add(options.Variables, "Actions variables");
        Add(options.Collaborators, "collaborators (invitations are sent)");
        Add(options.Pages, "GitHub Pages setting");

        lines.Add(string.Empty);
        lines.Add("For the whole account:");
        Add(options.Stars, "starred repositories and followed users");
        Add(options.Gists, "gists (current content)");
        if (!options.Stars && !options.Gists) lines.Add("   - nothing");

        lines.Add(string.Empty);
        lines.Add($"If a repository already exists on {to}: "
            + (options.Overwrite ? "it is overwritten to match (force push)" : "it is skipped"));
        lines.Add(string.Empty);
        lines.Add("WHAT GITHUB DOES NOT ALLOW (so it is listed in the report instead):");
        lines.Add("   - back-dating issues, comments, releases: they get today as their date, with the original date written inside");
        lines.Add("   - secrets (values are never readable), webhooks, deploy keys, branch-protection rules, Projects, Discussions, Packages");
        lines.Add("   - commit dates are preserved, but GitHub credits commits to whichever account owns the commit EMAIL:");
        lines.Add($"     add the old commit email to {to} under Settings > Emails, or your contribution graph stays empty");
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Runs the migration. Throws before anything is changed when a sign-in is wrong or the old account cannot
    /// be read; after that, a failing repository is noted and the others go on.
    /// </summary>
    /// <param name="workRoot">An empty temporary folder; each repository gets its own sub-folder, deleted afterwards.</param>
    /// <param name="copiedGists">Ids of gists copied in an earlier run (from <see cref="MigrationStore"/>).</param>
    /// <param name="gistCopied">Called with each newly copied gist id, so the caller can save it at once.</param>
    /// <param name="progress">Called with a short plain-words line for the log at every repository.</param>
    public MigrationOutcome Run(
        IReadOnlyList<MigrationRepo> repos,
        MigrationOptions options,
        string workRoot,
        IReadOnlySet<string> copiedGists,
        Action<string> gistCopied,
        Action<string> progress,
        DateTimeOffset started,
        CancellationToken cancel = default)
    {
        CheckSignIns(repos, workRoot, progress);

        var report = new List<string>
        {
            $"# Migration report: {_from} -> {_to}",
            "Started " + started.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            string.Empty,
        };
        int done = 0, failed = 0;
        var cancelled = false;
        for (var i = 0; i < repos.Count; i++)
        {
            var repo = repos[i];
            report.Add($"### {_from}/{repo.Name}  ->  {_to}/{repo.Name}");
            if (cancel.IsCancellationRequested)
            {
                report.Add("- CANCELLED");
                cancelled = true;
                break;
            }
            progress($"Repository {i + 1} of {repos.Count}: {repo.Name}");
            var folder = Path.Combine(workRoot, i.ToString(CultureInfo.InvariantCulture));
            try
            {
                Directory.CreateDirectory(folder);
                CopyOne(repo, options, folder, report, cancel);
                done++;
            }
            catch (OperationCanceledException)
            {
                report.Add("- CANCELLED");
                cancelled = true;
                break;
            }
            catch (Exception ex)
            {
                failed++;
                report.Add("- FAILED: " + ex.Message);
                progress($"[{repo.Name}] FAILED: {ex.Message}");
            }
            finally
            {
                TryDelete(folder);
            }
        }

        if (!cancelled && (options.Stars || options.Gists))
        {
            report.Add(string.Empty);
            report.Add("### Stars, following and gists");
            try
            {
                var lines = _steps.CopyAccount(
                    new MigrationAccountOptions(options.Stars, options.Gists), copiedGists, gistCopied, cancel);
                report.AddRange(lines.Select(Line));
                if (lines.Count == 0) report.Add("- nothing to copy");
            }
            catch (OperationCanceledException)
            {
                report.Add("- CANCELLED");
                cancelled = true;
            }
        }

        report.Add(string.Empty);
        report.Add("## Still to do by hand");
        report.Add($"- Add your old commit email to {_to} (Settings > Emails) so the copied commits count for the new account.");
        report.Add("- Re-enter repository secrets and any webhooks / deploy keys.");
        report.Add("- Check branch protection, Projects, Discussions and Packages.");
        report.Add($"- Update the git remote of local folders: git remote set-url origin https://github.com/{_to}/<repo>.git");
        report.Add(string.Empty);
        report.Add($"Finished: {done} repositories processed, {failed} failed." + (cancelled ? " Stopped before the end." : string.Empty));
        return new MigrationOutcome(string.Join("\n", report) + "\n", done, failed, cancelled);
    }

    private void CheckSignIns(IReadOnlyList<MigrationRepo> repos, string workRoot, Action<string> progress)
    {
        var source = _steps.WhoAmI(true);
        var destination = _steps.WhoAmI(false);
        progress($"Sign-ins found: old account = {source}, new account = {destination}");
        if (!string.Equals(source, _from, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The sign-in stored for \"{_from}\" belongs to \"{source}\". Sign that account in again on the Accounts page.");
        if (!string.Equals(destination, _to, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The sign-in stored for \"{_to}\" belongs to \"{destination}\". Sign that account in again on the Accounts page.");
        if (repos.Count == 0) return;
        _steps.CheckDownload(repos[0], workRoot);
        progress("Download access to the old account works.");
    }

    private void CopyOne(MigrationRepo repo, MigrationOptions options, string folder, List<string> report, CancellationToken cancel)
    {
        var code = _steps.CopyCode(repo, folder, options.Overwrite, options.MakePrivate);
        report.AddRange(code.Notes.Select(Line));
        if (code.Skipped) return;
        var existed = code.AlreadyExisted;

        if (options.Wiki && repo.HasWiki) report.AddRange(_steps.CopyWiki(repo, folder).Select(Line));
        if (options.Labels) report.AddRange(_steps.CopyLabels(repo).Select(Line));
        if (existed && (options.Releases || options.Issues || options.PullRequests))
            report.Add(Line(MigrationText.ExistingRepositoryNote));
        cancel.ThrowIfCancellationRequested();
        if (options.Releases && !existed) report.AddRange(_steps.CopyReleases(repo, folder, cancel).Select(Line));
        if ((options.Issues || options.PullRequests) && !existed)
            report.AddRange(_steps.CopyIssues(repo, new MigrationIssueOptions(options.Issues, options.PullRequests), cancel).Select(Line));
        cancel.ThrowIfCancellationRequested();
        if (options.Variables) report.AddRange(_steps.CopyVariables(repo).Select(Line));
        if (options.Collaborators) report.AddRange(_steps.CopyCollaborators(repo).Select(Line));
        if (options.Pages && repo.HasPages) report.AddRange(_steps.CopyPages(repo).Select(Line));
        report.AddRange(_steps.Archive(repo).Select(Line));
    }

    /// <summary>Report lines are Markdown list items; a step's line may already start with "- ".</summary>
    private static string Line(string note) => note.StartsWith("- ", StringComparison.Ordinal) ? note : "- " + note;

    private static void TryDelete(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal); // git marks pack files read-only
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// The files a migration keeps (ps:1840 $MigDir): the Markdown reports and, per pair of accounts, the ids of the
/// gists already copied, so a second run makes no duplicates.
/// </summary>
public static class MigrationStore
{
    /// <summary>"Documents/GitDock Migrations" (the home folder when the system has no Documents folder).</summary>
    public static string DefaultFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(documents, "GitDock Migrations");
    }

    public static string GistStateFile(string folder, string from, string to)
        => Path.Combine(folder, $"gists_{Safe(from)}_to_{Safe(to)}.txt");

    public static HashSet<string> ReadGists(string folder, string from, string to)
    {
        var file = GistStateFile(folder, from, to);
        return File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);
    }

    public static void AddGist(string folder, string from, string to, string id)
    {
        Directory.CreateDirectory(folder);
        File.AppendAllText(GistStateFile(folder, from, to), id + "\n", new UTF8Encoding(false));
    }

    /// <summary>Writes the report as UTF-8 without BOM and returns its full path.</summary>
    public static string SaveReport(string folder, string from, string to, string report, DateTimeOffset started)
    {
        Directory.CreateDirectory(folder);
        var stamp = started.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
        var file = Path.Combine(folder, $"{stamp}_{Safe(from)}-to-{Safe(to)}.md");
        File.WriteAllText(file, report, new UTF8Encoding(false));
        return file;
    }

    // Logins are checked before a run; this only keeps a bad value from leaving the folder.
    private static string Safe(string login)
        => ClubClient.IsValidLogin(login) ? login : throw new ArgumentException($"\"{login}\" is not a GitHub user name.", nameof(login));
}
