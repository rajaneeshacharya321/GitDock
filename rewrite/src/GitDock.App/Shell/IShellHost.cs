using System.ComponentModel;
using GitDock.App.Services;
using GitDock.Core;

namespace GitDock.App.Shell;

/// <summary>What a page may use from the shell: tools, dialogs, the one-job-at-a-time runner and the log.</summary>
public interface IShellHost : INotifyPropertyChanged
{
    GhClient Gh { get; }

    /// <summary>The git runner of the shell; pass it to Core classes such as <c>GitActions</c>.</summary>
    GitRunner Git { get; }

    IDialogService Dialogs { get; }

    /// <summary>The browser and the visible sign-in window.</summary>
    IExternalLauncher Launcher { get; }
    bool IsBusy { get; }

    /// <summary>Makes a folder the open project.</summary>
    void Open(string path);

    /// <summary>The picked project of the project list; null when the list is empty.</summary>
    ProjectSettings? CurrentProject { get; }

    /// <summary>The project list, for pages that act on every project.</summary>
    IReadOnlyList<ProjectSettings> Projects { get; }

    /// <summary>Asks open pages for what was typed, then writes the project list.</summary>
    void SaveProjects();

    /// <summary>True when a project is open and no job is running (what most project buttons need).</summary>
    bool CanAct { get; }

    /// <summary>The changed files of the open project, re-read after every job. Empty when no project is open.</summary>
    IReadOnlyList<StatusEntry> ChangedFiles { get; }

    /// <summary>"owner/repo" of the open project's GitHub origin; null when no project is open or it has no origin.</summary>
    string? GitHubRepoFullName { get; }

    /// <summary>The checked-out branch of the open project; "(no branch)" when detached, empty when no project is open.</summary>
    string Branch { get; }

    /// <summary>GitHub user name of the signed-in person; null until the sign-in was checked.</summary>
    string? Login { get; }

    /// <summary>The signed-in person's club role in the open project's organization; null when unknown.</summary>
    ClubRole? Role { get; }

    /// <summary>Plain-words sign-in line, for example "Signed in as x (Developer)".</summary>
    string AccountText { get; }

    /// <summary>
    /// Runs slow work off the UI thread, logs its message or error and re-reads the project. Returns true when the
    /// work finished without an error; false when it failed or another job was running.
    /// </summary>
    Task<bool> RunJobAsync(string title, Func<string> work);

    /// <summary>
    /// Like <see cref="RunJobAsync"/> but the work gets the open project. Returns false (and does nothing) when no
    /// project is open or another job is running.
    /// </summary>
    Task<bool> RunProjectJobAsync(string title, Func<GitRepo, string> work);

    /// <summary>
    /// Like <see cref="RunJobAsync"/> but the work gets a token that is cancelled by <see cref="CancelJob"/>.
    /// The work should check the token between steps. A cancelled job logs "Cancelled." and returns false.
    /// </summary>
    Task<bool> RunCancellableJobAsync(string title, Func<CancellationToken, string> work);

    /// <summary>True while a cancellable job is running.</summary>
    bool CanCancel { get; }

    /// <summary>Asks the running cancellable job to stop; does nothing when there is none.</summary>
    void CancelJob();

    /// <summary>Asks GitHub CLI who is signed in and, for a club project, the person's role.</summary>
    Task CheckAccountAsync();

    /// <summary>Forgets everything read as the previous account (role, lists) after an account switch.</summary>
    void ResetSession();

    void AddLog(string line);
}
