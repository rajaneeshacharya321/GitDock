using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Real git with a local folder standing in for the account.</summary>
public sealed class MigrationBackupTests : IDisposable
{
    private static readonly DateTimeOffset Day = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly TempRepo _temp = new();
    private readonly string _parent;

    public MigrationBackupTests()
    {
        _parent = Path.Combine(Path.GetDirectoryName(_temp.Path)!, "backups");
        _temp.Commit("a.txt", "one");
        _temp.Git("branch", "dev");
        _temp.Git("tag", "-a", "v1", "-m", "v1");
        _temp.ConnectOrigin("main", "dev", "v1");
    }

    public void Dispose() => _temp.Dispose();

    private static MigrationRepo Repo(string name) => new(name, false, false, false, 1, null);

    private MigrationBackup Backup(string existing = "app")
        => new(_temp.Runner, (_, name) => name == existing ? _temp.RemotePath : Path.Combine(_parent, "missing"));

    [Fact]
    public void Run_saves_a_full_mirror_per_repository()
    {
        var result = Backup().Run("alice", new[] { Repo("app") }, _parent, Day);

        Assert.Equal(Path.Combine(_parent, "alice_backup_2026-12-10"), result.Folder);
        Assert.Equal(1, result.Saved);
        Assert.Equal(0, result.Failed);
        var mirror = Path.Combine(result.Folder, "app.git");
        Assert.Equal(_temp.Git("rev-parse", "main"), _temp.GitIn(mirror, "rev-parse", "main"));
        Assert.Equal(_temp.Git("rev-parse", "dev"), _temp.GitIn(mirror, "rev-parse", "dev"));
        Assert.Contains("v1", _temp.GitIn(mirror, "tag"));
        Assert.Contains("[app] saved.", result.Lines);
    }

    [Fact]
    public void Run_reports_a_failed_repository_and_goes_on()
    {
        var result = Backup().Run("alice", new[] { Repo("gone"), Repo("app") }, _parent, Day);

        Assert.Equal(1, result.Saved);
        Assert.Equal(1, result.Failed);
        Assert.Contains(result.Lines, l => l.StartsWith("[gone] FAILED:", StringComparison.Ordinal));
        Assert.Contains("[app] saved.", result.Lines);
    }

    [Fact]
    public void Run_does_not_touch_a_folder_that_is_already_there()
    {
        var first = Backup().Run("alice", new[] { Repo("app") }, _parent, Day);
        File.WriteAllText(Path.Combine(first.Folder, "app.git", "mine.txt"), "keep");

        var second = Backup().Run("alice", new[] { Repo("app") }, _parent, Day);

        Assert.Equal(1, second.Failed);
        Assert.Contains(second.Lines, l => l.Contains("already there", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(first.Folder, "app.git", "mine.txt")));
    }

    [Fact]
    public void Run_stops_when_cancelled_before_a_repository()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = Backup().Run("alice", new[] { Repo("app") }, _parent, Day, cancel: cts.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(0, result.Saved);
        Assert.False(Directory.Exists(Path.Combine(result.Folder, "app.git")));
    }

    [Theory]
    [InlineData("..")]
    [InlineData("a/b")]
    public void Run_refuses_a_bad_repository_name(string name)
    {
        var result = Backup().Run("alice", new[] { Repo(name) }, _parent, Day);

        Assert.Equal(1, result.Failed);
        Assert.Equal(0, result.Saved);
    }

    [Fact]
    public void Run_refuses_a_bad_account_name()
    {
        Assert.Throws<ArgumentException>(() => Backup().Run("../x", new[] { Repo("app") }, _parent, Day));
        Assert.False(Directory.Exists(_parent));
    }
}
