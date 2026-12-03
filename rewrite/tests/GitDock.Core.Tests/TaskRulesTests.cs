using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class TaskRulesTests
{
    // ---- Slug ----

    [Theory]
    [InlineData("Fix login screen", "fix-login-screen")]
    [InlineData("  --Hello, World!!  ", "hello-world")]
    [InlineData("Café", "caf")]
    [InlineData("A  B   C", "a-b-c")]
    [InlineData("", "")]
    [InlineData("!!!", "")]
    public void Slug_makes_branch_safe_words(string typed, string expected)
        => Assert.Equal(expected, TaskRules.Slug(typed));

    [Fact]
    public void Slug_of_null_is_empty()
        => Assert.Equal("", TaskRules.Slug(null));

    [Fact]
    public void Slug_is_cut_at_40_characters()
        => Assert.Equal(new string('a', 40), TaskRules.Slug(new string('a', 60)));

    [Fact]
    public void Slug_does_not_end_with_a_dash_after_cutting()
        => Assert.Equal(new string('a', 39), TaskRules.Slug(new string('a', 39) + " bcd"));

    // ---- IsSharedBranch ----

    [Theory]
    [InlineData("main", "staging", true)]
    [InlineData("master", "staging", true)]
    [InlineData("staging", "main", true)]
    [InlineData("develop", "main", true)]
    [InlineData("Staging", "main", true)]
    [InlineData("release", "release", true)]
    [InlineData("task/fix-login", "staging", false)]
    [InlineData("", "staging", false)]
    public void IsSharedBranch_protects_shared_names_and_the_base(string branch, string baseBranch, bool expected)
        => Assert.Equal(expected, TaskRules.IsSharedBranch(branch, baseBranch));

    // ---- ChooseBase ----

    [Fact]
    public void ChooseBase_prefers_staging()
        => Assert.Equal("staging", TaskRules.ChooseBase(new[] { "main", "staging" }, "main", "main"));

    [Fact]
    public void ChooseBase_uses_remote_head_when_there_is_no_staging()
        => Assert.Equal("develop", TaskRules.ChooseBase(new[] { "main", "develop" }, "develop", null));

    [Fact]
    public void ChooseBase_then_looks_for_main_before_master()
    {
        Assert.Equal("main", TaskRules.ChooseBase(new[] { "master", "main" }, null, null));
        Assert.Equal("master", TaskRules.ChooseBase(new[] { "master" }, null, null));
    }

    [Fact]
    public void ChooseBase_then_uses_the_github_default_then_main()
    {
        Assert.Equal("trunk", TaskRules.ChooseBase(Array.Empty<string>(), null, "trunk"));
        Assert.Equal("main", TaskRules.ChooseBase(Array.Empty<string>(), null, null));
    }

    // ---- NewTaskBranch ----

    private static readonly DateTime Now = new(2026, 12, 2, 8, 30, 0);

    [Fact]
    public void NewTaskBranch_adds_the_task_prefix()
        => Assert.Equal("task/fix-login", TaskRules.NewTaskBranch("Fix login", _ => false, Now));

    [Fact]
    public void NewTaskBranch_counts_up_when_the_name_is_taken()
    {
        var taken = new HashSet<string> { "task/fix-login", "task/fix-login-2" };
        Assert.Equal("task/fix-login-3", TaskRules.NewTaskBranch("Fix login", taken.Contains, Now));
    }

    [Fact]
    public void NewTaskBranch_uses_the_time_when_nothing_usable_was_typed()
        => Assert.Equal("task/task-20261202-0830", TaskRules.NewTaskBranch("???", _ => false, Now));
}
