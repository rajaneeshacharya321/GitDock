using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class RepoBackupsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-bak-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (!Directory.Exists(_root)) return;
            foreach (var f in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("me/app", "me/app")]
    [InlineData("  me/my.repo_1 ", "me/my.repo_1")]
    [InlineData("me", null)]
    [InlineData("a/b/c", null)]
    [InlineData("-x/app", null)]
    [InlineData("me/..", null)]
    [InlineData("me/a b", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void CheckFull_accepts_only_owner_slash_name(string? text, string? expected)
        => Assert.Equal(expected, RepoBackups.CheckFull(text));

    [Fact]
    public void Folder_names_round_trip_and_match_the_PowerShell_app()
    {
        Assert.Equal("me__app.git", RepoBackups.FolderName("me/app"));
        Assert.Equal("me/app", RepoBackups.RepoFromFolderName("me__app.git"));
        Assert.Equal("me/my__repo", RepoBackups.RepoFromFolderName(RepoBackups.FolderName("me/my__repo")));
    }

    [Fact]
    public void Backup_creates_a_mirror_then_updates_it()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.ConnectOrigin("main");
        var backups = new RepoBackups(t.Runner, _root, _ => t.RemotePath, () => new DateTime(2026, 12, 12, 10, 30, 0));

        var first = backups.Backup("me/app");
        Assert.True(first.Ok, first.Message);
        Assert.Contains("created", first.Message);
        Assert.True(File.Exists(Path.Combine(first.Folder!, "HEAD")));
        Assert.True(File.Exists(Path.Combine(first.Folder!, "gitdock-last-backup.txt")));

        t.Git("checkout", "-b", "extra");
        t.Commit("b.txt", "two");
        t.Git("push", "origin", "extra");

        var second = backups.Backup("me/app");
        Assert.True(second.Ok, second.Message);
        Assert.Contains("updated", second.Message);
        var branches = t.GitIn(first.Folder!, "branch", "--list");
        Assert.Contains("extra", branches);
    }

    [Fact]
    public void A_failed_first_backup_leaves_no_folder_behind()
    {
        using var t = new TempRepo();
        var backups = new RepoBackups(t.Runner, _root, _ => Path.Combine(_root, "nowhere.git"));

        var r = backups.Backup("me/app");

        Assert.False(r.Ok);
        Assert.Contains("me/app", r.Message);
        Assert.False(Directory.Exists(Path.Combine(_root, "me__app.git")));
        Assert.Empty(backups.List());
    }

    [Fact]
    public void Backup_refuses_a_bad_name_without_touching_the_disk()
    {
        using var t = new TempRepo();
        var backups = new RepoBackups(t.Runner, _root, _ => t.RemotePath);

        Assert.False(backups.Backup("not a repo").Ok);
        Assert.False(Directory.Exists(_root));
    }

    [Fact]
    public void List_shows_repo_time_and_size_sorted_by_name()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.ConnectOrigin("main");
        var when = new DateTime(2026, 12, 12, 10, 30, 0);
        var backups = new RepoBackups(t.Runner, _root, _ => t.RemotePath, () => when);
        Assert.True(backups.Backup("zed/app").Ok);
        Assert.True(backups.Backup("amy/tool").Ok);

        var rows = backups.List();

        Assert.Equal(["amy/tool", "zed/app"], rows.Select(r => r.Repo));
        Assert.Equal(when, rows[0].When);
        Assert.True(rows[0].Megabytes >= 0);
        Assert.Equal("amy__tool.git", rows[0].Folder);
        Assert.StartsWith("amy/tool  -  2026-12-12 10:30  -  ", rows[0].Line);
    }

    [Fact]
    public void ProjectRepos_uses_origin_then_the_saved_repo_once_each()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("remote", "add", "origin", "https://github.com/me/app.git");
        var projects = new[]
        {
            new ProjectSettings { Name = "a", Source = t.Path, Repo = "stale/name" },
            new ProjectSettings { Name = "b", Source = t.Path },
            new ProjectSettings { Name = "c", Source = Path.Combine(_root, "missing"), Repo = "me/other" },
            new ProjectSettings { Name = "d", Source = Path.Combine(_root, "none") },
        };

        var repos = RepoBackups.ProjectRepos(projects, t.Runner, _root);

        Assert.Equal(["me/app", "me/other"], repos);
    }

    [Fact]
    public void List_of_a_missing_folder_is_empty()
        => Assert.Empty(new RepoBackups(new GitRunner(), _root).List());

    [Fact]
    public void BackupAll_skips_duplicates_and_bad_names_and_counts_failures()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.ConnectOrigin("main");
        var backups = new RepoBackups(t.Runner, _root, full => full.StartsWith("bad/") ? Path.Combine(_root, "none.git") : t.RemotePath);
        var log = new List<string>();

        var r = backups.BackupAll(["me/app", "ME/APP", null, "nonsense", "bad/one", "me/other"], log.Add);

        Assert.Equal(2, r.Done);
        Assert.Equal(1, r.Failed);
        Assert.Equal("Backups: 2 done, 1 failed.", r.Summary);
        Assert.Equal(3, r.Lines.Count);
        Assert.Contains(log, l => l == "Backing up me/app...");
    }

    [Fact]
    public void BackupAll_stops_when_cancelled()
    {
        using var t = new TempRepo();
        var backups = new RepoBackups(t.Runner, _root, _ => t.RemotePath);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() => backups.BackupAll(["me/app"], null, cts.Token));
    }
}
