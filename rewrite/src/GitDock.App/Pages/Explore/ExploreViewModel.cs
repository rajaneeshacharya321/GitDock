using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Explore;

/// <summary>Search GitHub and read notifications (EXP-01/02).</summary>
public sealed partial class ExploreViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public ExploreViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Explore";

    public IReadOnlyList<string> Kinds => ExploreActions.KindTexts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsQuery))]
    [NotifyPropertyChangedFor(nameof(IsNotifications))]
    private int _kindIndex;

    [ObservableProperty] private string _query = "";

    [ObservableProperty] private IReadOnlyList<ExploreRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    [NotifyCanExecuteChangedFor(nameof(ForkCommand))]
    [NotifyCanExecuteChangedFor(nameof(StarCommand))]
    [NotifyCanExecuteChangedFor(nameof(WatchCommand))]
    [NotifyCanExecuteChangedFor(nameof(CloneCommand))]
    private ExploreRow? _selected;

    private ExploreKind Kind => (ExploreKind)Math.Clamp(KindIndex, 0, ExploreActions.KindTexts.Count - 1);

    public bool IsNotifications => Kind == ExploreKind.Notifications;

    public bool NeedsQuery => !IsNotifications;

    private bool CanRead() => !_host.IsBusy;

    private bool CanPick() => !_host.IsBusy && Selected != null;

    partial void OnKindIndexChanged(int value)
    {
        Rows = [];
        Selected = null;
        if (IsNotifications && CanRead()) _ = SearchAsync();
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task SearchAsync()
    {
        var (kind, query) = (Kind, Query);
        ExploreList? list = null;
        await _host.RunJobAsync(kind == ExploreKind.Notifications ? "Read notifications" : "Search", () =>
        {
            list = new ExploreActions(GhClient.CreateRunner()).Search(kind, query);
            return list.Message;
        });
        if (list is not { Ok: true } || kind != Kind) return;
        Rows = list.Rows;
        Selected = null;
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private void Open()
    {
        if (Selected is { Url.Length: > 0 } row) _host.Launcher.OpenUrl(row.Url);
    }

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task ForkAsync() => ActAsync("Fork", full => new RepoSocial(GhClient.CreateRunner()).Fork(full));

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task StarAsync() => ActAsync("Star", full => new RepoSocial(GhClient.CreateRunner()).SetStar(full, true));

    [RelayCommand(CanExecute = nameof(CanPick))]
    private Task WatchAsync() => ActAsync("Watch", full => new RepoSocial(GhClient.CreateRunner()).SetWatch(full, true));

    [RelayCommand(CanExecute = nameof(CanPick))]
    private async Task CloneAsync()
    {
        if (Selected is not { } row) return;
        var parts = row.Full.Split('/');
        if (parts.Length != 2) return;
        if (await _host.Dialogs.PickFolderAsync("Where to clone " + row.Full) is not { } parent) return;
        RepoActionResult? result = null;
        await _host.RunJobAsync("Clone", () =>
        {
            result = new RepoActions(GhClient.CreateRunner()).Clone(parts[0], parts[1], parent);
            return result.Message;
        });
        if (result is { Ok: true, Folder: { } folder }) _host.Open(folder);
    }

    [RelayCommand(CanExecute = nameof(CanRead))]
    private async Task MarkAllReadAsync()
    {
        if (!await _host.Dialogs.ConfirmAsync("Mark all read", "Mark every GitHub notification as read?", "Mark read")) return;
        RepoManageResult? result = null;
        await _host.RunJobAsync("Mark all read", () =>
        {
            result = new ExploreActions(GhClient.CreateRunner()).MarkAllRead();
            return result.Message;
        });
        if (result is { Ok: true } && IsNotifications) await SearchAsync();
    }

    private async Task ActAsync(string title, Func<string, RepoManageResult> act)
    {
        if (Selected is not { } row) return;
        await _host.RunJobAsync(title, () => act(row.Full).Message);
    }

    public override void OnSessionReset()
    {
        Rows = [];
        Selected = null;
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IShellHost.IsBusy)) return;
        SearchCommand.NotifyCanExecuteChanged();
        MarkAllReadCommand.NotifyCanExecuteChanged();
        OpenCommand.NotifyCanExecuteChanged();
        ForkCommand.NotifyCanExecuteChanged();
        StarCommand.NotifyCanExecuteChanged();
        WatchCommand.NotifyCanExecuteChanged();
        CloneCommand.NotifyCanExecuteChanged();
    }
}
