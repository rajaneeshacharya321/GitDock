using CommunityToolkit.Mvvm.ComponentModel;

namespace GitDock.App.Shell;

/// <summary>One sidebar button, made from a registered page.</summary>
public sealed partial class NavItem : ObservableObject
{
    public NavItem(PageDefinition definition)
    {
        Id = definition.Id;
        Title = definition.Title;
    }

    public string Id { get; }
    public string Title { get; }

    /// <summary>True for the page that is shown now (the button is drawn bold).</summary>
    [ObservableProperty]
    private bool _isActive;
}

/// <summary>A titled group of sidebar buttons.</summary>
public sealed record NavSection(string Title, IReadOnlyList<NavItem> Items);
