using GitDock.Core;

namespace GitDock.App.ViewModels;

/// <summary>One person of the club in the People list: their name and role in plain words.</summary>
public sealed class PersonItem
{
    public PersonItem(ClubPerson person) => Info = person;

    public ClubPerson Info { get; }

    public string Display => $"{Info.Login}  -  {Info.RoleText}";
}
