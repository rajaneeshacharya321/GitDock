using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class LastFolderStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-lfs-" + Guid.NewGuid().ToString("N"));

    public LastFolderStoreTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private string SettingsFile => Path.Combine(_root, "data", "app-settings.json");

    [Fact]
    public void Nothing_saved_gives_null() =>
        Assert.Null(new LastFolderStore(SettingsFile).Load());

    [Fact]
    public void Saved_folder_comes_back()
    {
        var project = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
        var store = new LastFolderStore(SettingsFile);
        store.Save(project);
        Assert.Equal(project, new LastFolderStore(SettingsFile).Load());
    }

    [Fact]
    public void Folder_that_no_longer_exists_gives_null()
    {
        var store = new LastFolderStore(SettingsFile);
        store.Save(Path.Combine(_root, "gone"));
        Assert.Null(store.Load());
    }

    [Fact]
    public void Damaged_file_gives_null_and_can_be_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, "{ not json");
        var store = new LastFolderStore(SettingsFile);
        Assert.Null(store.Load());

        var project = Directory.CreateDirectory(Path.Combine(_root, "p2")).FullName;
        store.Save(project);
        Assert.Equal(project, store.Load());
    }

    [Fact]
    public void Other_settings_are_kept_when_saving()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, "{ \"other\": 5 }");
        var project = Directory.CreateDirectory(Path.Combine(_root, "p3")).FullName;
        new LastFolderStore(SettingsFile).Save(project);
        Assert.Contains("\"other\"", File.ReadAllText(SettingsFile));
    }

    [Fact]
    public void Unwritable_location_does_not_throw()
    {
        var blocker = Path.Combine(_root, "file.txt");
        File.WriteAllText(blocker, "x");
        // a folder cannot be created below a file
        new LastFolderStore(Path.Combine(blocker, "sub", "s.json")).Save(_root);
    }
}
