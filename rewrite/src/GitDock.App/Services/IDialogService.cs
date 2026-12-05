namespace GitDock.App.Services;

/// <summary>All dialogs go through here, so view-models never touch windows.</summary>
public interface IDialogService
{
    /// <summary>Yes/No box; true only when the person picks Yes. <paramref name="yesText"/> is the verb on the Yes button.</summary>
    Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes");

    /// <summary>Shows plain text (such as a diff) in a separate read-only window.</summary>
    void ShowText(string title, string text);
}

/// <summary>Used until a window supplies the real service: every question is answered No.</summary>
public sealed class DenyDialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes") => Task.FromResult(false);
    public void ShowText(string title, string text) { }
}
