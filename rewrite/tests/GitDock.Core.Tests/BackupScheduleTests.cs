using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class BackupScheduleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("gitdock-sched-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string File_ => Path.Combine(_dir, "backup-settings.json");

    [Fact]
    public void No_file_means_off_and_24_hours()
    {
        var s = new BackupSchedule(File_).Load();
        Assert.False(s.Enabled);
        Assert.Equal(24, s.Hours);
        Assert.Null(s.LastRunTime);
    }

    [Fact]
    public void Reads_a_file_written_by_the_PowerShell_app()
    {
        File.WriteAllText(File_, "{\n  \"enabled\": true,\n  \"hours\": 6,\n  \"lastRun\": \"2026-12-12T10:30:00.0000000+05:45\"\n}");
        var s = new BackupSchedule(File_).Load();
        Assert.True(s.Enabled);
        Assert.Equal(6, s.Hours);
        Assert.NotNull(s.LastRunTime);
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 10, 30, 0, new TimeSpan(5, 45, 0)).LocalDateTime, s.LastRunTime);
    }

    [Fact]
    public void Unknown_hours_and_damaged_files_fall_back()
    {
        File.WriteAllText(File_, "{\"enabled\":true,\"hours\":5}");
        Assert.Equal(24, new BackupSchedule(File_).Load().Hours);
        File.WriteAllText(File_, "not json");
        var s = new BackupSchedule(File_).Load();
        Assert.False(s.Enabled);
        Assert.Equal(24, s.Hours);
    }

    [Fact]
    public void Save_and_load_round_trip_and_keep_unknown_fields()
    {
        File.WriteAllText(File_, "{\"enabled\":false,\"hours\":24,\"future\":1}");
        var sched = new BackupSchedule(File_);
        var s = sched.Load();
        s.Enabled = true;
        s.Hours = 12;
        Assert.True(sched.Save(s));
        var again = sched.Load();
        Assert.True(again.Enabled);
        Assert.Equal(12, again.Hours);
        Assert.Contains("future", File.ReadAllText(File_));
    }

    [Fact]
    public void MarkRun_keeps_the_switch_and_sets_the_time()
    {
        var sched = new BackupSchedule(File_);
        sched.Save(new BackupSettings { Enabled = true, Hours = 1 });
        Assert.True(sched.MarkRun(new DateTime(2026, 12, 12, 8, 0, 0)));
        var s = sched.Load();
        Assert.True(s.Enabled);
        Assert.Equal(1, s.Hours);
        Assert.Equal(new DateTime(2026, 12, 12, 8, 0, 0), s.LastRunTime);
    }

    [Fact]
    public void IsDue_needs_the_switch_on_and_enough_time_passed()
    {
        var now = new DateTime(2026, 12, 12, 12, 0, 0);
        Assert.False(BackupSchedule.IsDue(new BackupSettings { Enabled = false }, now));
        Assert.True(BackupSchedule.IsDue(new BackupSettings { Enabled = true, Hours = 6 }, now));
        var recent = new BackupSettings { Enabled = true, Hours = 6, LastRun = now.AddHours(-5).ToString("o") };
        Assert.False(BackupSchedule.IsDue(recent, now));
        var old = new BackupSettings { Enabled = true, Hours = 6, LastRun = now.AddHours(-6).ToString("o") };
        Assert.True(BackupSchedule.IsDue(old, now));
    }

    [Fact]
    public void NextText_says_what_will_happen()
    {
        Assert.Equal("Automatic backups are off.", BackupSchedule.NextText(new BackupSettings()));
        Assert.StartsWith("Will start within a minute", BackupSchedule.NextText(new BackupSettings { Enabled = true }));
        var s = new BackupSettings { Enabled = true, LastRun = new DateTime(2026, 12, 12, 10, 30, 0).ToString("o") };
        Assert.Equal("Last run of all projects: 2026-12-12 10:30.", BackupSchedule.NextText(s));
    }
}
