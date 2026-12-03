using GitDock.Core;

namespace GitDock.Core.Tests;

/// <summary>
/// A throwaway git repository in the temp folder for tests (the C# version of the helper idea behind
/// lantest-onwork.ps1). It ignores the user's own git settings, so results do not depend on the PC,
/// and a bare repository next to it stands in for GitHub. Everything is deleted on Dispose.
/// </summary>
public sealed class TempRepo : IDisposable
{
    private readonly string _root;

    public string Path { get; }
    public string RemotePath { get; }
    public GitRunner Runner { get; }
    public GitRepo Repo { get; }

    public TempRepo()
    {
        _root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gitdock-test-" + Guid.NewGuid().ToString("N"));
        Path = System.IO.Path.Combine(_root, "work");
        RemotePath = System.IO.Path.Combine(_root, "origin.git");
        Directory.CreateDirectory(Path);
        Directory.CreateDirectory(RemotePath);

        var emptyConfig = System.IO.Path.Combine(_root, "empty-gitconfig");
        File.WriteAllText(emptyConfig, string.Empty);

        Runner = new GitRunner("git", new Dictionary<string, string>
        {
            ["GIT_CONFIG_GLOBAL"] = emptyConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1",
        });
        Repo = new GitRepo(Runner, Path);

        GitIn(RemotePath, "init", "--bare");
        Git("init");
        Git("symbolic-ref", "HEAD", "refs/heads/main");
        Git("config", "user.name", "Test");
        Git("config", "user.email", "test@example.com");
        Git("config", "commit.gpgsign", "false");
        Git("config", "core.autocrlf", "false");
    }

    /// <summary>Runs git in the given folder and fails the test with git's message when it does not work.</summary>
    public string GitIn(string directory, params string[] args)
    {
        var r = Runner.Run(directory, args);
        if (!r.Succeeded) throw new InvalidOperationException("git " + string.Join(' ', args) + " failed: " + r.Text);
        return r.Output;
    }

    /// <summary>Runs git in the work folder.</summary>
    public string Git(params string[] args) => GitIn(Path, args);

    public void Write(string relativePath, string content)
    {
        var full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    /// <summary>Writes a file and commits it.</summary>
    public void Commit(string relativePath, string content, string message = "change")
    {
        Write(relativePath, content);
        Git("add", "--", relativePath);
        Git("commit", "-m", message);
    }

    /// <summary>Connects the bare repository as origin and pushes the given branches to it.</summary>
    public void ConnectOrigin(params string[] branches)
    {
        Git("remote", "add", "origin", RemotePath);
        foreach (var b in branches) Git("push", "origin", b);
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal); // git leaves read-only object files
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
