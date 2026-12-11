using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitHistoryTests
{
    private static GitHistory History(TempRepo t) => new(t.Runner, t.Repo);

    [Fact]
    public void Recent_lists_the_newest_commit_first_with_all_four_columns()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one\n", "first");
        t.Commit("b.txt", "two\n", "second commit");

        var rows = History(t).Recent();

        Assert.Equal(2, rows.Count);
        Assert.Equal("second commit", rows[0].Message);
        Assert.Equal("first", rows[1].Message);
        Assert.Equal("Test", rows[0].Author);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", rows[0].Date);
        Assert.Equal(t.Repo.HeadCommit()[..rows[0].Id.Length], rows[0].Id);
    }

    [Fact]
    public void Recent_stops_at_the_count()
    {
        using var t = new TempRepo();
        for (var i = 1; i <= 5; i++) t.Commit($"f{i}.txt", $"{i}\n", $"commit {i}");

        var rows = History(t).Recent(3);

        Assert.Equal(new[] { "commit 5", "commit 4", "commit 3" }, rows.Select(r => r.Message));
    }

    [Fact]
    public void Recent_is_empty_for_a_project_without_commits_or_a_count_below_one()
    {
        using var t = new TempRepo();
        Assert.Empty(History(t).Recent());

        t.Commit("a.txt", "one\n");
        Assert.Empty(History(t).Recent(0));
    }

    [Fact]
    public void Parse_keeps_tabs_inside_the_message_and_skips_short_lines()
    {
        var rows = GitHistory.Parse("abc1234\t2026-12-11\tAnn\tfix\ttabbed\r\nbroken line\r\n\r\ndef5678\t2026-12-10\tBo\tok");

        Assert.Equal(2, rows.Count);
        Assert.Equal("fix\ttabbed", rows[0].Message);
        Assert.Equal("def5678", rows[1].Id);
    }
}
