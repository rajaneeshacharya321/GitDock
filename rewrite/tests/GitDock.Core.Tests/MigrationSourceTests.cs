using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>MIG-01: the repositories of the account to copy from.</summary>
public class MigrationSourceTests
{
    private const string Pages = """
        [[
          {"name":"zeta","owner":{"login":"Alice"},"private":true,"fork":false,"archived":false,"size":2048,"pushed_at":"2026-01-02T03:04:05Z"},
          {"name":"forked","owner":{"login":"alice"},"private":false,"fork":true,"archived":false,"size":1}
        ],[
          {"name":"Beta","owner":{"login":"alice"},"private":false,"fork":false,"archived":true,"size":0,"pushed_at":null},
          {"name":"other","owner":{"login":"bob"},"private":false,"fork":false,"archived":false}
        ]]
        """;

    private static IReadOnlyList<MigrationRepo> Load(bool forks = true, bool archived = true)
        => MigrationSource.Select(GhClient.ParseList(Pages), "alice", forks, archived);

    [Fact]
    public void Keeps_only_repositories_the_account_owns_sorted_by_name()
        => Assert.Equal(new[] { "Beta", "forked", "zeta" }, Load().Select(r => r.Name));

    [Fact]
    public void Reads_the_fields_of_a_repository()
    {
        var zeta = Load().Single(r => r.Name == "zeta");

        Assert.True(zeta.IsPrivate);
        Assert.False(zeta.IsFork);
        Assert.Equal(2048, zeta.SizeKb);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), zeta.PushedAt);
        Assert.Null(Load().Single(r => r.Name == "Beta").PushedAt);
    }

    [Fact]
    public void Forks_and_archived_repositories_can_be_left_out()
    {
        Assert.Equal(new[] { "Beta", "zeta" }, Load(forks: false).Select(r => r.Name));
        Assert.Equal(new[] { "forked", "zeta" }, Load(archived: false).Select(r => r.Name));
    }

    [Fact]
    public void Describe_gives_one_plain_line()
    {
        Assert.Equal("private, 2 MB", MigrationSource.Describe(Load().Single(r => r.Name == "zeta")));
        Assert.Equal("public, fork, 1 KB", MigrationSource.Describe(Load().Single(r => r.Name == "forked")));
        Assert.Equal("public, archived, 0 KB", MigrationSource.Describe(Load().Single(r => r.Name == "Beta")));
        Assert.Equal("public, 1.5 MB", MigrationSource.Describe(new MigrationRepo("x", false, false, false, 1536, null)));
    }

    [Fact]
    public void GetToken_asks_for_the_named_account()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("test-token\n"));

        Assert.Equal("test-token", new GhClient(runner).GetToken("alice"));
        Assert.Equal(new[] { "auth", "token", "--hostname", "github.com", "--user", "alice" },
            Assert.Single(runner.Calls).Args);
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(0, "  \n")]
    public void GetToken_throws_when_there_is_no_sign_in(int exitCode, string output)
    {
        var runner = new FakeToolRunner(_ => new GitResult(exitCode, output, "no oauth token"));

        Assert.Throws<GitException>(() => new GhClient(runner).GetToken("alice"));
    }

    [Fact]
    public void GetToken_refuses_a_bad_name_without_running_anything()
    {
        var runner = new FakeToolRunner(_ => FakeToolRunner.Ok("test-token"));

        Assert.Throws<ArgumentException>(() => new GhClient(runner).GetToken("--help"));
        Assert.Empty(runner.Calls);
    }
}
