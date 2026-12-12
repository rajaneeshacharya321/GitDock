using System.Text.Json;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoListTests
{
    [Fact]
    public void OrganizationNames_are_sorted_and_skip_broken_entries()
    {
        using var json = JsonDocument.Parse("""[{"login":"zeta"},{"id":1},5,{"login":"Alpha"}]""");

        Assert.Equal(new[] { "Alpha", "zeta" }, RepoList.OrganizationNames(json.RootElement.EnumerateArray()));
    }

    [Fact]
    public void Details_adds_the_day_of_the_last_push()
    {
        var repo = new MigrationRepo("app", true, false, false, 10, new DateTimeOffset(2026, 12, 12, 7, 0, 0, TimeSpan.Zero));

        Assert.Equal("private, 10 KB, updated 2026-12-12", RepoList.Details(repo));
        Assert.Equal("private, 10 KB", RepoList.Details(repo with { PushedAt = null }));
    }
}
