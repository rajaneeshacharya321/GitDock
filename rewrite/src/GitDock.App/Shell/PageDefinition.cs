namespace GitDock.App.Shell;

/// <summary>One sidebar page: where it sits, what it needs, and how to build it.</summary>
public sealed record PageDefinition(
    string Id,
    string Title,
    string Section,
    bool NeedsProject,
    bool NeedsSignIn,
    Func<PageViewModel> Factory);
