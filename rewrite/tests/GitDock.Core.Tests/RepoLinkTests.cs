using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class RepoLinkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-link-" + Guid.NewGuid().ToString("N"));
    private readonly GitRunner _git;

    public RepoLinkTests()
    {
        Directory.CreateDirectory(_root);
        var emptyConfig = Path.Combine(_root, "empty-gitconfig");
        File.WriteAllText(emptyConfig, string.Empty);
        _git = new GitRunner("git", new Dictionary<string, string>
        {
            ["GIT_CONFIG_GLOBAL"] = emptyConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        });
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string NewFolder(string name = "project") => Path.Combine(_root, name);

    private string Config(string folder, string key) => _git.Run(folder, "config", "--get", key).Output.Trim();

    /// <summary>A gh that does not know the repository (view fails) and creates it without complaint.</summary>
    private static FakeToolRunner GhWithoutRepo()
        => new(args => args[1] == "view" ? FakeToolRunner.Fail("Could not resolve to a Repository") : FakeToolRunner.Ok());

    [Theory]
    [InlineData("my-project", true)]
    [InlineData("owner/my.project_2", true)]
    [InlineData("  owner/name ", true)]
    [InlineData("", false)]
    [InlineData("a/b/c", false)]
    [InlineData("has space", false)]
    [InlineData("--source", false)] // refused: a leading dash could be read by gh as an option
    [InlineData("-x/app", false)]
    [InlineData("owner/", false)]
    public void IsValidRepoText_follows_the_PowerShell_rule(string text, bool valid)
        => Assert.Equal(valid, RepoLink.IsValidRepoText(text));

    [Fact]
    public void FullName_puts_the_login_in_front_of_a_bare_name()
    {
        Assert.Equal("me/app", RepoLink.FullName(" app ", "me"));
        Assert.Equal("team/app", RepoLink.FullName("team/app", "me"));
    }

    [Fact]
    public void A_wrong_repository_text_stops_before_anything_is_touched()
    {
        var gh = GhWithoutRepo();
        var folder = NewFolder();

        var result = new RepoLink(_git, gh).Ensure(folder, "not valid", "me", 42, isPrivate: true);

        Assert.False(result.Ok);
        Assert.Contains("Repository must look like", result.Message);
        Assert.False(Directory.Exists(folder));
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void A_wrong_login_stops_before_anything_is_touched()
    {
        var gh = GhWithoutRepo();

        var result = new RepoLink(_git, gh).Ensure(NewFolder(), "app", "-bad", 42, isPrivate: true);

        Assert.False(result.Ok);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void A_new_project_gets_git_a_private_repository_and_an_identity()
    {
        var gh = GhWithoutRepo();
        var folder = NewFolder();

        var result = new RepoLink(_git, gh).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok);
        Assert.Equal("me/app", result.Repo);
        Assert.Equal(RepoLinkKind.Created, result.Kind);
        Assert.Equal(new[] { "Creating repository me/app ..." }, result.Lines);
        Assert.Equal("main", new GitRepo(_git, folder).CurrentBranch());
        Assert.Equal("me", Config(folder, "user.name"));
        Assert.Equal("42+me@users.noreply.github.com", Config(folder, "user.email"));
        Assert.Equal(
            new[] { "repo", "create", "me/app", "--private", "--source", ".", "--remote", "origin" },
            gh.Calls[^1].Args);
        Assert.Equal(folder, gh.Calls[^1].Directory);
    }

    [Fact]
    public void Public_is_asked_for_only_when_chosen()
    {
        var gh = GhWithoutRepo();

        new RepoLink(_git, gh).Ensure(NewFolder(), "team/app", "me", 42, isPrivate: false);

        Assert.Contains("--public", gh.Calls[^1].Args);
        Assert.DoesNotContain("--private", gh.Calls[^1].Args);
        Assert.Equal("team/app", gh.Calls[^1].Args[2]);
    }

    [Fact]
    public void A_refused_creation_is_reported_with_the_reason()
    {
        var gh = new FakeToolRunner(args =>
            args[1] == "view" ? FakeToolRunner.Fail("not found") : FakeToolRunner.Fail("name already exists on this account"));

        var result = new RepoLink(_git, gh).Ensure(NewFolder(), "app", "me", 42, isPrivate: true);

        Assert.False(result.Ok);
        Assert.Contains("Create repository failed", result.Message);
        Assert.Contains("name already exists", result.Message);
    }

    [Fact]
    public void A_project_already_linked_keeps_its_own_repository_and_asks_GitHub_nothing()
    {
        var gh = GhWithoutRepo();
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        _git.Run(folder, "init");
        _git.Run(folder, "remote", "add", "origin", "https://github.com/other/thing.git");

        var result = new RepoLink(_git, gh).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok);
        Assert.Equal("other/thing", result.Repo);
        Assert.Equal(RepoLinkKind.AlreadyLinked, result.Kind);
        Assert.Contains("already linked to other/thing", result.Lines[0]);
        Assert.Empty(gh.Calls);
    }

    [Fact]
    public void The_same_repository_in_another_letter_case_is_not_a_different_one()
    {
        var gh = GhWithoutRepo();
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        _git.Run(folder, "init");
        _git.Run(folder, "remote", "add", "origin", "git@github.com:Me/App.git");

        var result = new RepoLink(_git, gh).Ensure(folder, "me/app", "me", 42, isPrivate: true);

        Assert.Equal("Me/App", result.Repo);
        Assert.Empty(result.Lines);
    }

    [Fact]
    public void An_identity_that_is_already_set_is_kept()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        _git.Run(folder, "init");
        _git.Run(folder, "config", "user.name", "Real Name");
        _git.Run(folder, "config", "user.email", "real@example.com");

        new RepoLink(_git, GhWithoutRepo()).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.Equal("Real Name", Config(folder, "user.name"));
        Assert.Equal("real@example.com", Config(folder, "user.email"));
    }

    [Fact]
    public void A_folder_that_already_has_git_is_not_started_again()
    {
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        _git.Run(folder, "init");
        _git.Run(folder, "symbolic-ref", "HEAD", "refs/heads/develop");

        new RepoLink(_git, GhWithoutRepo()).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.Equal("develop", new GitRepo(_git, folder).CurrentBranch());
    }

    [Fact]
    public void An_existing_repository_is_linked_and_the_new_history_is_lined_up_with_it()
    {
        using var remote = new TempRepo();
        remote.Commit("readme.txt", "from GitHub", "first");
        remote.ConnectOrigin("main");
        var folder = NewFolder();
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "mine.txt"), "local work");

        var gh = new FakeToolRunner(args => args.Contains("--json")
            ? FakeToolRunner.Ok("main\n")
            : FakeToolRunner.Ok());
        var result = new RepoLink(_git, gh, _ => remote.RemotePath).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(RepoLinkKind.LinkedExisting, result.Kind);
        Assert.Equal(
            new[] { "Repository me/app found - linking to it.", "Linked to the existing history on branch main." },
            result.Lines);
        var repo = new GitRepo(_git, folder);
        Assert.Equal("main", repo.CurrentBranch());
        Assert.Equal(remote.Repo.HeadCommit(), repo.HeadCommit());
        Assert.True(File.Exists(Path.Combine(folder, "mine.txt")));
        Assert.Contains(repo.Status(), s => s.Path == "mine.txt");
        Assert.DoesNotContain(gh.Calls, c => c.Args.Contains("create"));
    }

    [Fact]
    public void A_default_branch_other_than_main_is_followed()
    {
        using var remote = new TempRepo();
        remote.Git("checkout", "-b", "trunk");
        remote.Commit("readme.txt", "from GitHub", "first");
        remote.ConnectOrigin("trunk");
        var folder = NewFolder();

        var gh = new FakeToolRunner(args => args.Contains("--json")
            ? FakeToolRunner.Ok("trunk\n")
            : FakeToolRunner.Ok());
        var result = new RepoLink(_git, gh, _ => remote.RemotePath).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("trunk", new GitRepo(_git, folder).CurrentBranch());
        Assert.Contains("Linked to the existing history on branch trunk.", result.Lines);
    }

    [Fact]
    public void When_GitHub_cannot_be_reached_the_link_stays_and_the_history_is_left_alone()
    {
        var folder = NewFolder();
        var gh = new FakeToolRunner(args => args.Contains("--json")
            ? FakeToolRunner.Ok("main\n")
            : FakeToolRunner.Ok());
        var missing = Path.Combine(_root, "no-such-remote.git");

        var result = new RepoLink(_git, gh, _ => missing).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok);
        Assert.Equal(new[] { "Repository me/app found - linking to it." }, result.Lines);
        Assert.Equal(missing, new GitRepo(_git, folder).OriginUrl());
        Assert.False(new GitRepo(_git, folder).HasCommits());
    }

    [Fact]
    public void A_default_branch_name_that_could_act_as_an_option_is_ignored()
    {
        using var remote = new TempRepo();
        remote.Commit("readme.txt", "from GitHub", "first");
        remote.ConnectOrigin("main");
        var folder = NewFolder();

        var gh = new FakeToolRunner(args => args.Contains("--json")
            ? FakeToolRunner.Ok("--upload-pack=evil\n")
            : FakeToolRunner.Ok());
        var result = new RepoLink(_git, gh, _ => remote.RemotePath).Ensure(folder, "app", "me", 42, isPrivate: true);

        Assert.True(result.Ok);
        Assert.False(new GitRepo(_git, folder).HasCommits());
    }
}
