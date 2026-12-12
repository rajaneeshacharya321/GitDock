using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitDock.App.Shell;
using GitDock.Core;

namespace GitDock.App.Pages.Repos;

public sealed record RepoRow(string Name, string Details, string Description, string Url);

/// <summary>Repositories: pick an owner, list, open on GitHub (REPO-01).</summary>
public sealed partial class ReposViewModel : PageViewModel
{
    private readonly IShellHost _host;

    public ReposViewModel(IShellHost host)
    {
        _host = host;
        _host.PropertyChanged += OnHostChanged;
    }

    public override string Title => "Repositories";

    [ObservableProperty] private IReadOnlyList<string> _owners = [];
    [ObservableProperty] private string? _owner;
    [ObservableProperty] private IReadOnlyList<RepoRow> _rows = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    private RepoRow? _selected;

    partial void OnOwnerChanged(string? value) => Rows = [];

    private bool CanLoad() => !_host.IsBusy;

    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadAsync()
    {
        var me = _host.Login;
        if (string.IsNullOrEmpty(me)) return;
        var owner = Owner ?? me;
        IReadOnlyList<string> owners = [];
        IReadOnlyList<RepoRow> rows = [];
        var ok = await _host.RunJobAsync("Load repositories", () =>
        {
            owners = [me, .. RepoList.Organizations(_host.Gh)];
            rows = RepoList.Load(_host.Gh, me, owner)
                .Select(r => new RepoRow(r.Name, RepoList.Details(r), r.Description ?? "",
                    $"https://github.com/{owner}/{r.Name}"))
                .ToList();
            return $"{rows.Count} repositories for {owner}.";
        });
        if (!ok) return;
        Owners = owners;
        Owner = owner;
        Rows = rows;
    }

    private bool CanOpen() => Selected != null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void Open() => _host.Launcher.OpenUrl(Selected!.Url);

    public override void OnSessionReset()
    {
        Owners = [];
        Owner = null;
        Rows = [];
    }

    private void OnHostChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IShellHost.IsBusy)) LoadCommand.NotifyCanExecuteChanged();
    }
}
