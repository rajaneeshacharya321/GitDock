using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class StatusParserTests
{
    [Fact]
    public void Empty_text_gives_no_entries()
    {
        Assert.Empty(StatusParser.Parse(null));
        Assert.Empty(StatusParser.Parse(""));
    }

    [Fact]
    public void Reads_modified_added_and_untracked()
    {
        var list = StatusParser.Parse(" M a.txt\0A  b.txt\0?? c.txt\0");
        Assert.Equal(3, list.Count);

        Assert.Equal(' ', list[0].Index);
        Assert.Equal('M', list[0].WorkTree);
        Assert.Equal("a.txt", list[0].Path);
        Assert.True(list[0].IsUnstaged);
        Assert.False(list[0].IsStaged);

        Assert.True(list[1].IsStaged);
        Assert.False(list[1].IsUnstaged);

        Assert.True(list[2].IsUntracked);
        Assert.True(list[2].IsUnstaged);
        Assert.False(list[2].IsStaged);
    }

    [Fact]
    public void A_rename_takes_the_old_path_from_the_next_field()
    {
        var list = StatusParser.Parse("R  new name.txt\0old name.txt\0?? x.txt\0");
        Assert.Equal(2, list.Count);
        Assert.Equal("new name.txt", list[0].Path);
        Assert.Equal("old name.txt", list[0].OriginalPath);
        Assert.True(list[0].IsStaged);
        Assert.Equal("x.txt", list[1].Path);
        Assert.Null(list[1].OriginalPath);
    }

    [Theory]
    [InlineData("UU")]
    [InlineData("AA")]
    [InlineData("DD")]
    [InlineData("AU")]
    [InlineData("UD")]
    [InlineData("DU")]
    [InlineData("UA")]
    public void Merge_conflicts_are_recognised(string xy)
    {
        var entry = Assert.Single(StatusParser.Parse(xy + " f.txt\0"));
        Assert.True(entry.IsConflicted);
        Assert.False(entry.IsStaged);
        Assert.False(entry.IsUnstaged);
    }

    [Theory]
    [InlineData("MM")]
    [InlineData("AM")]
    [InlineData("MD")]
    public void A_file_changed_on_both_sides_is_staged_and_unstaged(string xy)
    {
        var entry = Assert.Single(StatusParser.Parse(xy + " f.txt\0"));
        Assert.False(entry.IsConflicted);
        Assert.True(entry.IsStaged);
        Assert.True(entry.IsUnstaged);
    }

    [Fact]
    public void Paths_are_kept_as_they_are()
    {
        var entry = Assert.Single(StatusParser.Parse("?? sp ace/\"quoted\" é.txt\0"));
        Assert.Equal("sp ace/\"quoted\" é.txt", entry.Path);
    }

    [Fact]
    public void Ignored_files_are_recognised()
    {
        var entry = Assert.Single(StatusParser.Parse("!! bin/\0"));
        Assert.True(entry.IsIgnored);
        Assert.False(entry.IsStaged);
        Assert.False(entry.IsUnstaged);
    }

    [Fact]
    public void Odd_fragments_are_skipped_not_thrown_on()
    {
        Assert.Empty(StatusParser.Parse("xx\0\0M\0"));
    }
}

public class GitRunnerTests
{
    [Fact]
    public void A_missing_program_gives_a_plain_result_instead_of_an_exception()
    {
        var runner = new GitRunner("definitely-not-a-real-git-program");
        var r = runner.Run(Path.GetTempPath(), "status");
        Assert.False(r.Succeeded);
        Assert.Equal(-1, r.ExitCode);
        Assert.Contains("Could not start git", r.Error);
    }

    [Fact]
    public void A_missing_folder_gives_a_plain_result_instead_of_an_exception()
    {
        using var t = new TempRepo();
        var r = t.Runner.Run(Path.Combine(t.Path, "no", "such", "folder"), "status");
        Assert.False(r.Succeeded);
        Assert.Equal(-1, r.ExitCode);
    }

    [Fact]
    public void Output_and_exit_code_are_captured()
    {
        using var t = new TempRepo();
        var ok = t.Runner.Run(t.Path, "--version");
        Assert.True(ok.Succeeded);
        Assert.StartsWith("git version", ok.Output);

        var bad = t.Runner.Run(t.Path, "rev-parse", "--verify", "--quiet", "no-such-ref");
        Assert.False(bad.Succeeded);
        Assert.NotEqual(0, bad.ExitCode);
        Assert.False(bad.TimedOut);
    }

    [Fact]
    public void Arguments_with_spaces_and_quotes_arrive_unchanged()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one", "a message with \"quotes\" and spaces");
        var subject = t.Runner.Run(t.Path, "log", "-1", "--format=%s").Output.Trim();
        Assert.Equal("a message with \"quotes\" and spaces", subject);
    }

    [Fact]
    public void Text_joins_error_and_output()
    {
        var r = new GitResult(1, "out", "err");
        Assert.Equal("err out", r.Text);
    }
}

public class GitRepoTests
{
    [Fact]
    public void A_plain_folder_is_not_a_repository_and_a_repo_is()
    {
        using var t = new TempRepo();
        Assert.True(t.Repo.IsRepository());

        var plain = Path.Combine(Path.GetTempPath(), "gitdock-plain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(plain);
        try
        {
            Assert.False(new GitRepo(t.Runner, plain).IsRepository());
            Assert.False(new GitRepo(t.Runner, Path.Combine(plain, "missing")).IsRepository());
        }
        finally
        {
            Directory.Delete(plain, true);
        }
    }

    [Fact]
    public void A_new_repository_has_a_branch_name_but_no_commit()
    {
        using var t = new TempRepo();
        Assert.Equal("main", t.Repo.CurrentBranch());
        Assert.False(t.Repo.HasCommits());
        Assert.False(t.Repo.RefExists("refs/heads/main"));
        Assert.Empty(t.Repo.LocalBranches());
        Assert.Empty(t.Repo.Status());
    }

    [Fact]
    public void After_a_commit_the_branch_and_head_are_known()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        Assert.True(t.Repo.HasCommits());
        Assert.True(t.Repo.RefExists("refs/heads/main"));
        Assert.Equal(t.Git("rev-parse", "HEAD").Trim(), t.Repo.HeadCommit());
        Assert.Equal(new[] { "main" }, t.Repo.LocalBranches());
    }

    [Fact]
    public void Local_branches_include_names_with_a_slash()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("checkout", "-b", "task/fix-menu");
        Assert.Equal("task/fix-menu", t.Repo.CurrentBranch());
        Assert.Equal(new[] { "main", "task/fix-menu" }, t.Repo.LocalBranches().OrderBy(x => x).ToArray());
    }

    [Fact]
    public void A_detached_head_has_no_current_branch()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("checkout", "--detach");
        Assert.Null(t.Repo.CurrentBranch());
    }

    [Fact]
    public void Status_sees_modified_untracked_staged_and_renamed_files()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Commit("old name.txt", "same text for the rename to be detected");

        t.Write("a.txt", "changed");                    // modified, not staged
        t.Write("new file.txt", "x");                   // untracked, with a space
        t.Write("café.txt", "y");                       // untracked, accent
        t.Git("mv", "old name.txt", "renamed.txt");     // staged rename

        var status = t.Repo.Status();
        Assert.Equal(4, status.Count);

        var modified = status.Single(s => s.Path == "a.txt");
        Assert.True(modified.IsUnstaged);
        Assert.False(modified.IsStaged);

        Assert.True(status.Single(s => s.Path == "new file.txt").IsUntracked);
        Assert.True(status.Single(s => s.Path == "café.txt").IsUntracked);

        var renamed = status.Single(s => s.Path == "renamed.txt");
        Assert.True(renamed.IsStaged);
        Assert.Equal("old name.txt", renamed.OriginalPath);

        Assert.Equal(4, t.Repo.ChangeCount());
    }

    [Fact]
    public void A_clean_folder_has_no_changes()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        Assert.Empty(t.Repo.Status());
        Assert.Equal(0, t.Repo.ChangeCount());
    }

    [Fact]
    public void A_merge_conflict_shows_up_as_conflicted()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "base\n");
        t.Git("checkout", "-b", "other");
        t.Commit("a.txt", "from other\n");
        t.Git("checkout", "main");
        t.Commit("a.txt", "from main\n");

        var merge = t.Runner.Run(t.Path, "merge", "other");
        Assert.False(merge.Succeeded);

        var entry = Assert.Single(t.Repo.Status());
        Assert.True(entry.IsConflicted);
        Assert.Equal("a.txt", entry.Path);
    }

    [Fact]
    public void Without_origin_nothing_is_known_about_github()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        Assert.Null(t.Repo.OriginUrl());
        Assert.Empty(t.Repo.RemoteBranches());
        Assert.Null(t.Repo.RemoteHead());
        Assert.Equal("main", t.Repo.BaseBranch());
        Assert.Equal("trunk", t.Repo.BaseBranch("trunk"));
    }

    [Fact]
    public void Remote_branches_come_without_the_origin_prefix()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("branch", "staging");
        t.Git("branch", "task/from-someone");
        t.ConnectOrigin("main", "staging", "task/from-someone");

        Assert.Equal(t.RemotePath, t.Repo.OriginUrl());
        Assert.Equal(
            new[] { "main", "staging", "task/from-someone" },
            t.Repo.RemoteBranches().OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Remote_head_is_read_when_it_is_set()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.ConnectOrigin("main");
        Assert.Null(t.Repo.RemoteHead());

        t.Git("remote", "set-head", "origin", "main");
        Assert.Equal("main", t.Repo.RemoteHead());
        Assert.DoesNotContain("HEAD", t.Repo.RemoteBranches());
    }

    [Fact]
    public void Base_branch_is_staging_when_the_club_project_has_one()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("branch", "staging");
        t.ConnectOrigin("main", "staging");
        t.Git("remote", "set-head", "origin", "main");

        Assert.Equal("staging", t.Repo.BaseBranch());
    }

    [Fact]
    public void Base_branch_follows_the_remote_head_without_staging()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.Git("branch", "-m", "trunk");
        t.ConnectOrigin("trunk");
        t.Git("remote", "set-head", "origin", "trunk");

        Assert.Equal("trunk", t.Repo.BaseBranch());
    }

    [Fact]
    public void Base_branch_falls_back_to_main_when_origin_head_is_not_set()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        t.ConnectOrigin("main");

        Assert.Equal("main", t.Repo.BaseBranch());
    }

    [Fact]
    public void A_command_that_must_work_throws_with_gits_message()
    {
        using var t = new TempRepo();
        var notARepo = new GitRepo(t.Runner, Path.GetTempPath());
        // Path.GetTempPath() is not inside a repository on a normal PC; skip the check if it is.
        if (notARepo.IsRepository()) return;

        var ex = Assert.Throws<GitException>(() => notARepo.Status());
        Assert.Contains("Reading the project status failed", ex.Message);
        Assert.False(ex.Result.Succeeded);
    }
}
