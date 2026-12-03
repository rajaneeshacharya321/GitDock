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
            if (DataContext is MainViewModel vm) await vm.ApproveAsync();
        };
        RequestChangesButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.RequestChangesAsync();
        };
        PushButton.Click += async (_, _) =>
        {
            if (DataContext is MainViewModel vm) await vm.PushAsync();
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
}
