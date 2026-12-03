namespace GitDock.App.ViewModels;

/// <summary>One changed file in the list: a checkbox that says whether it is part of the next save.</summary>
public sealed class ChangeItem : ObservableBase
{
    private readonly Action<ChangeItem, bool> _onToggled;
    private bool _isStaged;

    public ChangeItem(string path, string code, bool isStaged, Action<ChangeItem, bool> onToggled)
    {
        Path = path;
        Code = code;
        _isStaged = isStaged;
        _onToggled = onToggled;
    }

    public string Path { get; }

    /// <summary>The two status letters from git (index, work tree), for example "M " or "??".</summary>
    public string Code { get; }

    public bool IsStaged
    {
        get => _isStaged;
        set { if (Set(ref _isStaged, value)) _onToggled(this, value); }
    }
}
