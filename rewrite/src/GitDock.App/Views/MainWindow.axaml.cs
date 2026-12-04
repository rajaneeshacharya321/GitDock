using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GitDock.App.ViewModels;

namespace GitDock.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        BrowseButton.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(
                new FolderPickerOpenOptions { Title = "Choose a repository", AllowMultiple = false });
            if (folders.Count > 0 && DataContext is MainViewModel vm)
                vm.Open(folders[0].Path.LocalPath);
        };
        RefreshButton.Click += (_, _) => (DataContext as MainViewModel)?.Refresh();
        NavFlowButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(0);
        NavInboxButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(1);
        NavPipelineButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(2);
        NavAccountsButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(3);
        NavClubButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(4);
        NavPeopleButton.Click += (_, _) => (DataContext as MainViewModel)?.ShowPage(5);
        PeopleButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.LoadPeopleAsync();
        };
        SetPersonRoleButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            var who = vm.PersonLogin.Trim();
            if (await ConfirmAsync("Set this role?",
                    $"Give {who} the role {vm.PersonRole} in the organization of {vm.GitHubRepoName}?\n\nA person who is not a member yet gets an invitation from GitHub. Admins become organization owners.",
                    "Yes, do it"))
                await vm.SetPersonRoleAsync();
        };
        RemovePersonButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm || vm.SelectedPerson is not { } person) return;
            if (await ConfirmAsync("Remove this person?",
                    $"Remove {person.Info.Login} from the organization of {vm.GitHubRepoName}?\n\nThey lose access to all its projects. You can invite them again later.",
                    "Yes, remove"))
                await vm.RemovePersonAsync();
        };
        CheckRulesButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.CheckRulesAsync();
        };
        ApplyRulesButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            if (await ConfirmAsync("Apply the safety rules?",
                    $"Set up the club roles, the staging branch and the ticked rules on {vm.GitHubRepoName}?\n\nThis changes settings on GitHub. Only an organization owner can do it.",
                    "Yes, apply them"))
                await vm.ApplyRulesAsync();
        };
        PipelineButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.LoadPipelineAsync();
        };
        CommitButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.CommitAllAsync();
        };
        CommitCheckedButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.CommitCheckedAsync();
        };
        AccountButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.CheckAccountAsync();
        };
        ListAccountsButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.LoadAccountsAsync();
        };
        SwitchAccountButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm || vm.SelectedAccount is not { } login) return;
            if (await ConfirmAsync("Switch account?",
                    $"Use {login} from now on?\n\nThis also changes the account GitHub CLI uses in your terminal.",
                    "Yes, switch"))
                await vm.SwitchAccountAsync();
        };
        ReviewButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.SendForReviewAsync();
        };
        PrListButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.LoadPullRequestsAsync();
        };
        ApproveButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            var what = vm.SelectedPullRequest?.Display ?? "this review request";
            if (await ConfirmAsync("Approve?", $"Approve {what}?\n\nThis tells the team the work is ready to be merged."))
                await vm.ApproveAsync();
        };
        RequestChangesButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.RequestChangesAsync();
        };
        PushButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.PushAsync();
        };
        CommentButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.CommentAsync();
        };
        PromoteButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            await vm.PromoteAsync(def => Avalonia.Threading.Dispatcher.UIThread
                .InvokeAsync(() => ConfirmAsync("Promote to production?",
                    $"Open a release request from staging into {def}?\n\nNothing is merged yet: it still needs approval.",
                    "Yes, open it"))
                .GetAwaiter().GetResult());
        };
        UndoReleaseButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            await vm.UndoReleaseAsync((release, def) => Avalonia.Threading.Dispatcher.UIThread
                .InvokeAsync(() => ConfirmAsync("Undo the newest release?",
                    $"Undo the newest release (#{release.Number}, {release.Title})?\n\nThis opens a request that reverses that release on {def}. Nothing is deleted. It still needs the approvals your club rules ask for before it goes live.",
                    "Yes, open it"))
                .GetAwaiter().GetResult());
        };
        ReadChangesButton.Click += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            var title = vm.SelectedPullRequest?.Display ?? "Changes";
            if (await vm.ReadChangesAsync()) ShowText(title, vm.DiffText);
        };
        TaskButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.StartTaskAsync();
        };
        LatestButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.GetLatestAsync();
        };
    }

    /// <summary>Shows plain text (such as a diff) in a separate, read-only window.</summary>
    private void ShowText(string title, string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = new Avalonia.Media.FontFamily("Consolas, Menlo, monospace"),
        };
        var window = new Window
        {
            Title = title,
            Width = 900,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = box,
            },
        };
        window.Show(this);
    }

    /// <summary>Small Yes/No box; returns true only when the person picks Yes.</summary>
    private async Task<bool> ConfirmAsync(string title, string message, string yesText = "Yes, approve")
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var yes = new Button { Content = yesText, IsDefault = true };
        var no = new Button { Content = "Cancel", IsCancel = true };
        yes.Click += (_, _) => dialog.Close(true);
        no.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { no, yes },
                },
            },
        };
        return await dialog.ShowDialog<bool>(this);
    }
}
