using GitDock.Core;

namespace GitDock.App.ViewModels;

/// <summary>One review request in the list, with the line the list shows.</summary>
public sealed record PullRequestItem(PullRequestInfo Info)
{
    public string Display =>
        $"#{Info.Number}  {Info.Title}  ({Info.Author}, {Info.HeadBranch}){(Info.IsDraft ? " [draft]" : "")}";
}
