using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitActionsTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 9, 30, 0);

    private static GitActions Actions(TempRepo t) => new(t.Runner, t.Repo);

    /// <summary>A second person's copy of the project, cloned from the stand-in GitHub.</summary>
    private static string Colleague(TempRepo t, string branch)
    {
        var dir = Path.Combine(Path.GetDirectoryName(t.Path)!, "colleague");
        t.GitIn(Path.GetDirectoryName(t.Path)!, "clone", "--branch", branch, t.RemotePath, "colleague");
        t.GitIn(dir, "config", "user.name", "Colleague");
        t.GitIn(dir, "config", "user.email", "colleague@example.com");
        t.GitIn(dir, "config", "commit.gpgsign", "false");
        t.GitIn(dir, "config", "core.autocrlf", "false");
        return dir;
    }

    private static void ColleagueCommits(TempRepo t, string dir, string branch, string file, string text)
    {
        File.WriteAllText(Path.Combine(dir, file), text);
        t.GitIn(dir, "add", "--", file);
        t.GitIn(dir, "commit", "-m", "colleague change");
        t.GitIn(dir, "push", "origin", branch);
    }

    /// <summary>A project with main and staging on "GitHub" and this computer up to date.</summary>
    private static TempRepo ClubProject()
    {
        var t = new TempRepo();
        t.Commit("a.txt", "one\n");
        t.Git("branch", "staging");
        t.ConnectOrigin("main", "staging");
        t.Git("remote", "set-head", "origin", "main");
        return t;
    }

    [Fact]
    public void Fetch_reports_failure_without_origin()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        Assert.False(Actions(t).Fetch(out var message));
        Assert.NotEmpty(message);
    }

    [Fact]
    public void Fetch_works_with_origin()
    {
        using var t = ClubProject();
        Assert.True(Actions(t).Fetch(out var message));
        Assert.Equal(string.Empty, message);
    }

    [Fact]
    public void PullRebase_puts_my_commit_on_top_of_the_new_one()
    {
        using var t = ClubProject();
        ColleagueCommits(t, Colleague(t, "main"), "main", "b.txt", "theirs\n");
        t.Commit("c.txt", "mine\n");

        Assert.True(Actions(t).PullRebase("main").Ok);

        Assert.True(File.Exists(Path.Combine(t.Path, "b.txt")));
        Assert.Equal("1", t.Git("rev-list", "--count", "origin/main..HEAD").Trim());
    }

    [Fact]
    public void PullRebase_cancels_a_conflict()
    {
        using var t = ClubProject();
        ColleagueCommits(t, Colleague(t, "main"), "main", "a.txt", "theirs\n");
        t.Commit("a.txt", "mine\n");
        var before = t.Git("rev-parse", "HEAD").Trim();

        var result = Actions(t).PullRebase("main");

        Assert.False(result.Ok);
        Assert.Contains("Nothing was pushed", result.Message);
        Assert.Equal(before, t.Git("rev-parse", "HEAD").Trim());
        Assert.Equal(string.Empty, t.Git("status", "--porcelain").Trim());
    }

    [Fact]
    public void PullRebase_skips_a_branch_GitHub_does_not_have()
    {
        using var t = ClubProject();
        var result = Actions(t).PullRebase("new-branch");
        Assert.True(result.Ok);
        Assert.Equal("Nothing to pull.", result.Message);
    }

    [Fact]
    public void Identity_is_only_set_when_missing()
    {
        using var t = new TempRepo(); // TempRepo already sets Test / test@example.com
        Actions(t).EnsureIdentity("Someone Else", "else@example.com");
        Assert.Equal("Test", t.Git("config", "--get", "user.name").Trim());

        t.Git("config", "--unset", "user.name");
        Actions(t).EnsureIdentity("Someone Else", "else@example.com");
        Assert.Equal("Someone Else", t.Git("config", "--get", "user.name").Trim());
        Assert.Equal("test@example.com", t.Git("config", "--get", "user.email").Trim());
    }

    [Fact]
    public void Start_task_branches_from_staging_on_github()
    {
        using var t = ClubProject();
        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "b.txt", "new on staging\n");
        Assert.True(Actions(t).Fetch(out _));

        var name = Actions(t).StartTask("Fix the menu!", t.Repo.BaseBranch(), Now);

        Assert.Equal("task/fix-the-menu", name);
        Assert.Equal(name, t.Repo.CurrentBranch());
        Assert.True(File.Exists(Path.Combine(t.Path, "b.txt")));
        Assert.Equal(t.Git("rev-parse", "origin/staging").Trim(), t.Repo.HeadCommit());
    }

    [Fact]
    public void Start_task_gives_a_free_name_when_taken()
    {
        using var t = ClubProject();
        var first = Actions(t).StartTask("same words", "staging", Now);
        t.Git("checkout", "main");
        var second = Actions(t).StartTask("same words", "staging", Now);

        Assert.Equal("task/same-words", first);
        Assert.Equal("task/same-words-2", second);
    }

    [Fact]
    public void Start_task_uses_the_date_when_no_words_are_left()
    {
        using var t = ClubProject();
        Assert.Equal("task/task-20261204-0930", Actions(t).StartTask("!!!", "staging", Now));
    }

    [Fact]
    public void Start_task_keeps_unsaved_changes()
    {
        using var t = ClubProject();
        t.Write("draft.txt", "not saved yet");
        t.Write("a.txt", "edited\n");

        Actions(t).StartTask("keep going", "staging", Now);

        Assert.Equal(2, t.Repo.ChangeCount());
        Assert.Equal("edited\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
    }

    [Fact]
    public void Start_task_without_the_base_branch_explains_itself()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        var ex = Assert.Throws<InvalidOperationException>(() => Actions(t).StartTask("x", "staging", Now));
        Assert.Contains("staging", ex.Message);
    }

    [Fact]
    public void Commit_all_returns_null_when_nothing_changed()
    {
        using var t = ClubProject();
        Assert.Null(Actions(t).CommitAll("nothing"));
    }

    [Fact]
    public void Commit_all_saves_new_changed_and_removed_files()
    {
        using var t = ClubProject();
        t.Commit("gone.txt", "bye\n");
        t.Write("a.txt", "changed\n");
        t.Write("new file.txt", "fresh\n");
        File.Delete(Path.Combine(t.Path, "gone.txt"));

        var id = Actions(t).CommitAll("Saved from the app");

        Assert.NotNull(id);
        Assert.Equal(t.Repo.HeadCommit(), id);
        Assert.Empty(t.Repo.Status());
        Assert.Equal("Saved from the app", t.Git("log", "-1", "--format=%s").Trim());
        Assert.Equal(
            new[] { "a.txt", "gone.txt", "new file.txt" },
            t.Git("show", "--name-only", "--format=", "HEAD")
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .OrderBy(x => x).ToArray());
    }

    [Fact]
    public void Push_sends_the_task_branch_and_links_it()
    {
        using var t = ClubProject();
        var name = Actions(t).StartTask("send me", "staging", Now);
        t.Write("work.txt", "done\n");
        Actions(t).CommitAll("my work");

        Actions(t).Push(name);

        Assert.Contains(name, t.Repo.RemoteBranches());
        Assert.Equal(t.Repo.HeadCommit(), t.Git("--git-dir", t.RemotePath, "rev-parse", name).Trim());
        Assert.Equal("origin", t.Git("config", "--get", $"branch.{name}.remote").Trim());
    }

    [Fact]
    public void Push_throws_with_gits_message_when_it_fails()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        var ex = Assert.Throws<GitException>(() => Actions(t).Push("main"));
        Assert.Contains("Sending the work to GitHub failed", ex.Message);
    }

    [Fact]
    public void Switch_to_changes_the_branch()
    {
        using var t = ClubProject();
        Actions(t).SwitchTo("staging");
        Assert.Equal("staging", t.Repo.CurrentBranch());
    }

    [Fact]
    public void Get_latest_on_a_task_merges_the_newest_staging()
    {
        using var t = ClubProject();
        var task = Actions(t).StartTask("my task", "staging", Now);
        t.Write("mine.txt", "mine\n");
        Actions(t).CommitAll("mine");

        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "theirs.txt", "theirs\n");
        Assert.True(Actions(t).Fetch(out _));

        var result = Actions(t).GetLatest("staging");

        Assert.Equal(GetLatestOutcome.Updated, result.Outcome);
        Assert.Equal(task, t.Repo.CurrentBranch());
        Assert.True(File.Exists(Path.Combine(t.Path, "theirs.txt")));
        Assert.True(File.Exists(Path.Combine(t.Path, "mine.txt")));
    }

    [Fact]
    public void Get_latest_says_up_to_date_when_nothing_is_new()
    {
        using var t = ClubProject();
        Actions(t).StartTask("quiet", "staging", Now);
        var result = Actions(t).GetLatest("staging");
        Assert.Equal(GetLatestOutcome.UpToDate, result.Outcome);
    }

    [Fact]
    public void Get_latest_puts_unsaved_changes_back()
    {
        using var t = ClubProject();
        Actions(t).StartTask("unsaved", "staging", Now);
        t.Write("draft.txt", "still here\n");

        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "theirs.txt", "theirs\n");
        Assert.True(Actions(t).Fetch(out _));

        var result = Actions(t).GetLatest("staging");

        Assert.Equal(GetLatestOutcome.Updated, result.Outcome);
        Assert.Equal("still here\n", File.ReadAllText(Path.Combine(t.Path, "draft.txt")));
        Assert.True(File.Exists(Path.Combine(t.Path, "theirs.txt")));
    }

    [Fact]
    public void Get_latest_cancels_cleanly_on_a_conflict()
    {
        using var t = ClubProject();
        Actions(t).StartTask("clash", "staging", Now);
        t.Commit("a.txt", "my version\n", "mine");
        var before = t.Repo.HeadCommit();

        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "a.txt", "their version\n");
        Assert.True(Actions(t).Fetch(out _));

        var result = Actions(t).GetLatest("staging");

        Assert.Equal(GetLatestOutcome.Conflict, result.Outcome);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Empty(t.Repo.Status());
        Assert.False(t.Repo.RefExists("MERGE_HEAD"));
        Assert.Equal("my version\n", File.ReadAllText(Path.Combine(t.Path, "a.txt")));
    }

    [Fact]
    public void Get_latest_on_a_shared_branch_only_catches_up()
    {
        using var t = ClubProject();
        Actions(t).SwitchTo("staging");

        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "theirs.txt", "theirs\n");
        Assert.True(Actions(t).Fetch(out _));

        var result = Actions(t).GetLatest("staging");

        Assert.Equal(GetLatestOutcome.Updated, result.Outcome);
        Assert.True(File.Exists(Path.Combine(t.Path, "theirs.txt")));
    }

    [Fact]
    public void Get_latest_on_a_diverged_shared_branch_refuses_without_leaving_a_mess()
    {
        using var t = ClubProject();
        Actions(t).SwitchTo("staging");
        t.Commit("local-only.txt", "x\n", "local commit on staging");
        var before = t.Repo.HeadCommit();

        var colleague = Colleague(t, "staging");
        ColleagueCommits(t, colleague, "staging", "theirs.txt", "theirs\n");
        Assert.True(Actions(t).Fetch(out _));

        var result = Actions(t).GetLatest("staging");

        Assert.Equal(GetLatestOutcome.Failed, result.Outcome);
        Assert.Equal(before, t.Repo.HeadCommit());
        Assert.Empty(t.Repo.Status());
    }

    [Fact]
    public void Get_latest_with_nothing_on_github_says_so()
    {
        using var t = new TempRepo();
        t.Commit("a.txt", "one");
        var result = Actions(t).GetLatest("main");
        Assert.Equal(GetLatestOutcome.NothingToGet, result.Outcome);
    }

    [Fact]
    public void Get_latest_on_a_detached_head_fails_plainly()
    {
        using var t = ClubProject();
        t.Git("checkout", "--detach");
        var result = Actions(t).GetLatest("staging");
        Assert.Equal(GetLatestOutcome.Failed, result.Outcome);
    }
}
