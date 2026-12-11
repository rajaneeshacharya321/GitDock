namespace GitDock.Core;

/// <summary>One line of the commit table: short id, date (yyyy-MM-dd), author and the first line of the message.</summary>
public sealed record CommitRow(string Id, string Date, string Author, string Message);

/// <summary>Reads the recent commits of the open project for the commit table (HIST-03). Port of Refresh-History (ps:1745).</summary>
public sealed class GitHistory
{
    /// <summary>How many commits the table shows (the PowerShell app shows 80).</summary>
    public const int DefaultCount = 80;

    private readonly GitRunner _git;
    private readonly GitRepo _repo;

    public GitHistory(GitRunner git, GitRepo repo)
    {
        _git = git;
        _repo = repo;
    }

    /// <summary>The newest commits of the current branch, newest first. A project without commits gives an empty list.</summary>
    public IReadOnlyList<CommitRow> Recent(int count = DefaultCount)
    {
        if (count < 1) return Array.Empty<CommitRow>();
        if (!_repo.HasCommits()) return Array.Empty<CommitRow>();
        var r = _git.Run(_repo.Directory, new[]
        {
            "log", "-n", count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--date=short", "--pretty=format:%h%x09%ad%x09%an%x09%s",
        });
        if (!r.Succeeded) throw new GitException("Reading the history", r);
        return Parse(r.Output);
    }

    /// <summary>Turns the tab-separated "git log" text into rows. Lines with fewer than four fields are skipped.</summary>
    public static IReadOnlyList<CommitRow> Parse(string text)
    {
        var rows = new List<CommitRow>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            var f = line.Split('\t', 4);
            if (f.Length < 4) continue;
            rows.Add(new CommitRow(f[0], f[1], f[2], f[3]));
        }
        return rows;
    }
}
