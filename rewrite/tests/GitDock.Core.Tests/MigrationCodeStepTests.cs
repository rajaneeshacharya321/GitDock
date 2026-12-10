using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

/// <summary>Real git with local folders standing in for the two accounts; gh is a fake.</summary>
public sealed class MigrationCodeStepTests : IDisposable
{
    private readonly TempRepo _temp = new();
    private readonly string _destination;
    private readonly string _work;
    private bool _exists;

    public MigrationCodeStepTests()
    {
        var root = Path.GetDirectoryName(_temp.Path)!;
        _destination = Path.Combine(root, "new.git");
        _work = Path.Combine(root, "tmp");
        Directory.CreateDirectory(_destination);
        Directory.CreateDirectory(_work);
        _temp.GitIn(_destination, "init", "--bare");

        _temp.Commit("a.txt", "one");
        _temp.Git("branch", "dev");
        _temp.Git("tag", "-a", "v1", "-m", "v1");
        _temp.ConnectOrigin("main", "dev", "v1");
    }

    public void Dispose() => _temp.Dispose();

    private static MigrationRepo Repo(string name = "app")
        => new(name, false, false, false, 1, null) { DefaultBranch = "main", Topics = new[] { "club" } };

    private FakeToolRunner Gh() => new(args =>
    {
        var verb = args[2];
        if (verb == "GET")
            return _exists ? FakeToolRunner.Ok("{\"full_name\":\"bob/app\"}") : FakeToolRunner.Fail("HTTP 404");
        if (verb == "POST") _exists = true;
        return FakeToolRunner.Ok("{}");
    });

    private MigrationCodeStep Step(FakeToolRunner gh)
        => new(_temp.Runner, _temp.Runner, new GhClient(gh),
            (owner, _) => owner == "alice" ? _temp.RemotePath : _destination);

    [Fact]
    public void Copy_creates_uploads_and_verifies()
    {
        var gh = Gh();

        var result = Step(gh).Copy(Repo(), "alice", "bob", _work, overwrite: false, makePrivate: false);

        Assert.False(result.Skipped);
        Assert.False(result.AlreadyExisted);
        Assert.Equal("code: 2 branch(es), 1 tag(s), full history - verified identical", Assert.Single(result.Notes));
        Assert.Equal(_temp.Git("rev-parse", "main"), _temp.GitIn(_destination, "rev-parse", "main"));
        Assert.Equal(new[] { "GET", "POST", "GET", "PATCH", "PUT" }, gh.Calls.Select(c => c.Args[2]));
    }

    [Fact]
    public void Copy_skips_an_existing_repository_and_changes_nothing()
    {
        _exists = true;
        var gh = Gh();

        var result = Step(gh).Copy(Repo(), "alice", "bob", _work, overwrite: false, makePrivate: false);

        Assert.True(result.Skipped);
        Assert.Single(gh.Calls);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_work));
    }

    [Fact]
    public void Copy_does_not_create_anything_when_the_download_fails()
    {
        var gh = Gh();
        var step = new MigrationCodeStep(_temp.Runner, _temp.Runner, new GhClient(gh),
            (_, _) => Path.Combine(_work, "missing"));

        Assert.Throws<GitException>(() => step.Copy(Repo(), "alice", "bob", _work, false, false));
        Assert.DoesNotContain(gh.Calls, c => c.Args[2] == "POST");
    }

    [Theory]
    [InlineData("alice", "alice", "app")]
    [InlineData("alice", "bob", "..")]
    [InlineData("alice", "bob", "a/b")]
    public void Copy_refuses_bad_input(string from, string to, string name)
    {
        var gh = Gh();

        Assert.Throws<ArgumentException>(() => Step(gh).Copy(Repo(name), from, to, _work, true, false));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void Git_runner_for_an_account_has_the_header_and_no_credential_helper()
    {
        var git = MigrationCodeStep.CreateGitRunnerAs("secret");

        var header = git.Run(_temp.Path, "config", "--get", "http.https://github.com/.extraHeader");
        var helper = git.Run(_temp.Path, "config", "--get-all", "credential.helper");

        Assert.StartsWith("Authorization: Basic ", header.Output);
        Assert.True(helper.Succeeded, helper.Text);
        Assert.EndsWith("\n", helper.Output);
        Assert.Equal(string.Empty, helper.Output.Split('\n')[^2].Trim());
    }
}
