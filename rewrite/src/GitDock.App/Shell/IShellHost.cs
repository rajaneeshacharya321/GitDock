using System.ComponentModel;
using GitDock.App.Services;
using GitDock.Core;

namespace GitDock.App.Shell;

/// <summary>What a page may use from the shell: tools, dialogs, the one-job-at-a-time runner and the log.</summary>
public interface IShellHost : INotifyPropertyChanged
{
    GhClient Gh { get; }
    IDialogService Dialogs { get; }
    bool IsBusy { get; }

    /// <summary>Plain-words sign-in line, for example "Signed in as x (Developer)".</summary>
    string AccountText { get; }

    /// <summary>
    /// Runs slow work off the UI thread, logs its message or error and re-reads the project. Returns true when the
    /// work finished without an error; false when it failed or another job was running.
    /// </summary>
    Task<bool> RunJobAsync(string title, Func<string> work);

    /// <summary>Asks GitHub CLI who is signed in and, for a club project, the person's role.</summary>
    Task CheckAccountAsync();

    /// <summary>Forgets everything read as the previous account (role, lists) after an account switch.</summary>
    void ResetSession();

    void AddLog(string line);
}
