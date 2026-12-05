using CommunityToolkit.Mvvm.ComponentModel;

namespace GitDock.App.Shell;

/// <summary>Base of every page view-model. Pages are created on first open and told when they are shown.</summary>
public abstract class PageViewModel : ObservableObject
{
    /// <summary>The page title shown at the top of the page.</summary>
    public abstract string Title { get; }

    /// <summary>Called each time the page is shown (read-only refresh work goes here).</summary>
    public virtual Task OnShownAsync() => Task.CompletedTask;
}
