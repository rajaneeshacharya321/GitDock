namespace GitDock.App.Services;

/// <summary>All dialogs go through here, so view-models never touch windows.</summary>
public interface IDialogService
{
    /// <summary>Yes/No box; true only when the person picks Yes. <paramref name="yesText"/> is the verb on the Yes button.</summary>
    Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes");

    /// <summary>Shows plain text (such as a diff) in a separate read-only window.</summary>
    void ShowText(string title, string text);
    /// <summary>Asks a Yes/No question from a job's work thread and waits for the answer.</summary>
    bool ConfirmFromBackground(string title, string message, string yesText = "Yes");

    /// <summary>Lets the person pick an existing folder. Null when they cancel.</summary>
    Task<string?> PickFolderAsync(string title);

    /// <summary>Lets the person pick one file. <paramref name="extensions"/> are like "zip" or "png" (no dot); none means any file. Null when they cancel.</summary>
    Task<string?> PickFileAsync(string title, params string[] extensions);

    /// <summary>Lets the person pick one or more files of any kind. Empty when they cancel.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync(string title);

    /// <summary>Puts text on the clipboard. False when that is not possible.</summary>
    Task<bool> CopyTextAsync(string text);
}

/// <summary>Used until a window supplies the real service: every question is answered No.</summary>
public sealed class DenyDialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes") => Task.FromResult(false);
    public void ShowText(string title, string text) { }
    public bool ConfirmFromBackground(string title, string message, string yesText = "Yes") => false;
    public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    public Task<string?> PickFileAsync(string title, params string[] extensions) => Task.FromResult<string?>(null);
    public Task<IReadOnlyList<string>> PickFilesAsync(string title) => Task.FromResult<IReadOnlyList<string>>([]);
    public Task<bool> CopyTextAsync(string text) => Task.FromResult(false);
}
