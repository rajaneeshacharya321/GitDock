using Avalonia.Controls;
using Avalonia.Platform.Storage;
using GitDock.App.Services;
using GitDock.App.ViewModels;

namespace GitDock.App.Views;

public partial class MainWindow : Window
{
    /// <summary>The dialogs of this window; the view-model gets the same service.</summary>
    public IDialogService Dialogs { get; }

    public MainWindow()
    {
        Dialogs = new WindowDialogService(this);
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
    }
}
