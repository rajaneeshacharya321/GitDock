using CommunityToolkit.Mvvm.ComponentModel;

namespace GitDock.App.Shell;

/// <summary>Base of every page view-model. Pages are created on first open and told when they are shown.</summary>
public abstract class PageViewModel : ObservableObject
{
    /// <summary>The page title shown at the top of the page.</summary>
    public abstract string Title { get; }

    /// <summary>Called each time the page is shown (read-only refresh work goes here).</summary>
    public virtual Task OnShownAsync() => Task.CompletedTask;

    /// <summary>Called after an account switch: drop everything that was read as the previous account.</summary>
    public virtual void OnSessionReset() { }

    /// <summary>Called before the project list is saved: put what was typed into the current project.</summary>
    public virtual void OnSaving() { }
}
