using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoManageTests
{
    private sealed class Fake(GitResult? answer = null) : IToolRunner
    {
        public List<string> Calls { get; } = [];

        public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
        {
            Calls.Add(string.Join(' ', arguments));
            return answer ?? new GitResult(0, "", "");
        }
    }

    [Theory]
    [InlineData("me/app", true)]
    [InlineData("me", false)]
    [InlineData("me/app/x", false)]
    [InlineData("-me/app", false)]
    [InlineData("me/a b", false)]
    [InlineData("", false)]
    public void IsValidFullName_needs_owner_and_name(string full, bool ok)
        => Assert.Equal(ok, RepoManage.IsValidFullName(full));

    [Fact]
    public void SetVisibility_passes_the_choice_and_accepts_the_consequences()
    {
        var gh = new Fake();

        Assert.True(new RepoManage(gh).SetVisibility("me/app", true).Ok);
        Assert.True(new RepoManage(gh).SetVisibility("me/app", false).Ok);

        Assert.Equal(new[]
        {
            "repo edit me/app --visibility public --accept-visibility-change-consequences",
            "repo edit me/app --visibility private --accept-visibility-change-consequences",
        }, gh.Calls);
    }

    [Fact]
    public void Delete_needs_the_full_name_typed_and_never_calls_gh_otherwise()
    {
        var gh = new Fake();
        var manage = new RepoManage(gh);

        Assert.False(manage.Delete("me/app", "app").Ok);
        Assert.False(manage.Delete("me/app", null).Ok);
        Assert.Empty(gh.Calls);

        var ok = manage.Delete("me/app", " ME/App ");
        Assert.True(ok.Ok);
        Assert.Equal(new[] { "repo delete me/app --yes" }, gh.Calls);
    }

    [Fact]
    public void Delete_reports_a_missing_permission_so_the_page_can_ask_for_it()
    {
        var gh = new Fake(new GitResult(1, "", "HTTP 403: Must have admin rights. Needs the delete_repo scope"));

        var result = new RepoManage(gh).Delete("me/app", "me/app");

        Assert.False(result.Ok);
        Assert.True(result.NeedsDeleteScope);
    }

    [Fact]
    public void Delete_shows_other_errors_as_they_are()
    {
        var gh = new Fake(new GitResult(1, "", "not found\n"));

        var result = new RepoManage(gh).Delete("me/app", "me/app");

        Assert.False(result.NeedsDeleteScope);
        Assert.Equal("Could not delete it: not found", result.Message);
    }

    [Fact]
    public void Rename_checks_the_new_name_and_keeps_the_owner()
    {
        var gh = new Fake();
        var manage = new RepoManage(gh);

        Assert.False(manage.Rename("me/app", "bad name").Ok);
        Assert.False(manage.Rename("me/app", "app").Ok);
        Assert.Empty(gh.Calls);

        var result = manage.Rename("me/app", "tool");
        Assert.True(result.Ok);
        Assert.Contains("me/tool", result.Message);
        Assert.Equal(new[] { "repo rename tool -R me/app --yes" }, gh.Calls);
    }

    [Fact]
    public void SetArchived_chooses_archive_or_unarchive()
    {
        var gh = new Fake();

        Assert.True(new RepoManage(gh).SetArchived("me/app", true).Ok);
        Assert.True(new RepoManage(gh).SetArchived("me/app", false).Ok);

        Assert.Equal(new[]
        {
            "api --method PATCH repos/me/app -F archived=true",
            "api --method PATCH repos/me/app -F archived=false",
        }, gh.Calls);
    }

    [Fact]
    public void A_failure_message_says_what_gh_said()
    {
        var gh = new Fake(new GitResult(1, "", "boom"));

        Assert.Equal("Could not archive it: boom", new RepoManage(gh).SetArchived("me/app", true).Message);
        Assert.False(new RepoManage(gh).SetVisibility("nope", true).Ok);
    }
}
