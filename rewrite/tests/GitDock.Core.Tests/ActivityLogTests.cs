using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ActivityLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("gitdock-log-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Append_writes_one_dated_line_and_Newest_reverses()
    {
        var log = new ActivityLog(Path.Combine(_dir, "sub", "activity.log"));
        Assert.Empty(log.Newest());
        log.Append("first\r\nsecond half", new DateTime(2026, 12, 12, 9, 5, 3));
        log.Append("later", new DateTime(2026, 12, 12, 9, 6, 0));
        Assert.Equal(new[] { "2026-12-12 09:06:00  later", "2026-12-12 09:05:03  first second half" }, log.Newest());
        Assert.Single(log.Newest(1));
    }

    [Fact]
    public void A_big_file_is_cut_to_the_last_lines()
    {
        var log = new ActivityLog(Path.Combine(_dir, "a.log"), maxBytes: 200, keepLines: 3);
        for (var i = 0; i < 20; i++) log.Append("line " + i);
        var lines = log.Newest();
        Assert.True(lines.Count <= 7);
        Assert.EndsWith("line 19", lines[0]);
    }

    [Theory]
    [InlineData("token ghp_abcdefghij0123456789 end", "token *** end")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdef", "***")]
    [InlineData("push https://x-access-token:secret@github.com/a/b failed", "push https://***@github.com/a/b failed")]
    [InlineData("mail me@example.com about https://github.com/a/b", "mail me@example.com about https://github.com/a/b")]
    public void Redact_blanks_secrets(string input, string expected)
        => Assert.Equal(expected, ActivityLog.Redact(input));
}
