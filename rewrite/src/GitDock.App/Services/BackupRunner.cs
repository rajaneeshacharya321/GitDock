using GitDock.Core;

namespace GitDock.App.Services;

/// <summary>
/// Backup work shared by the Backups page and the automatic timer. Runs off the UI thread: it touches no
/// UI object and returns the log text instead of logging.
/// </summary>
public static class BackupRunner
{
    /// <summary>The folder where ZIP projects are unpacked (the same as the Build page uses).</summary>
    public static string WorkRoot
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock", "work");

    private static RepoBackups Create(GhClient gh, string login)
        => new(MigrationCodeStep.CreateGitRunnerAs(gh.GetToken(login)), RepoBackups.DefaultRoot());

    /// <summary>Backs up every project's repository, then notes the time for the automatic schedule.</summary>
    /// <param name="projects">A copy of the project list (the UI thread owns the original).</param>
    public static string BackupAll(GhClient gh, GitRunner git, string login, IReadOnlyList<ProjectSettings> projects,
        string why, CancellationToken ct)
    {
        var repos = RepoBackups.ProjectRepos(projects, git, WorkRoot);
        if (repos.Count == 0)
        {
            BackupSchedule.Default().MarkRun(DateTime.Now);
            return $"Backups ({why}): none of your projects is linked to a GitHub repository yet.";
        }
        var result = Create(gh, login).BackupAll(repos, null, ct);
        BackupSchedule.Default().MarkRun(DateTime.Now);
        return $"Backups ({why}): {result.Done} done, {result.Failed} failed."
            + Environment.NewLine + string.Join(Environment.NewLine, result.Lines);
    }

    /// <summary>Backs up one repository; throws <see cref="InvalidOperationException"/> with the reason when it fails.</summary>
    public static string BackupOne(GhClient gh, string login, string full)
    {
        var result = Create(gh, login).Backup(full);
        if (!result.Ok) throw new InvalidOperationException(result.Message);
        return result.Message;
    }
}
