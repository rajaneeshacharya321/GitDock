using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace GitDock.Core;

/// <summary>What a finished command printed and how it ended.</summary>
/// <param name="ExitCode">The exit code; -1 when the program could not be started or was stopped.</param>
/// <param name="Output">Standard output, unchanged (callers trim what they need).</param>
/// <param name="Error">Standard error; when the program could not be started, a plain sentence saying so.</param>
/// <param name="TimedOut">True when the command ran longer than allowed and was stopped.</param>
public sealed record GitResult(int ExitCode, string Output, string Error, bool TimedOut = false)
{
    public bool Succeeded => ExitCode == 0 && !TimedOut;

    /// <summary>Error and output joined, for messages ("what went wrong").</summary>
    public string Text => (Error + " " + Output).Trim();
}

/// <summary>A git command that had to work did not. The message is meant for the log.</summary>
public sealed class GitException : Exception
{
    public GitResult Result { get; }

    public GitException(string what, GitResult result)
        : base(what + " failed: " + result.Text)
    {
        Result = result;
    }
}

/// <summary>
/// Anything that can run a command-line tool and report what happened. <see cref="GitRunner"/> is the
/// real one (it works for any program, not only git: GitHub CLI is run through it too); tests use a
/// fake with canned answers, so code that talks to <c>gh</c> can be tested without signing in.
/// </summary>
public interface IToolRunner
{
    GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null);
}

/// <summary>
/// Runs the git program (the same job as Run-Cmd in the PowerShell app): no console window, no
/// questions asked on the keyboard, output captured as UTF-8, an optional time limit. It never
/// throws for a failing command: look at <see cref="GitResult.Succeeded"/>.
/// </summary>
public sealed class GitRunner : IToolRunner
{
    /// <summary>Time allowed per command unless the caller says otherwise.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    private readonly IReadOnlyDictionary<string, string> _environment;

    /// <param name="gitExe">The program to start: "git" (found through PATH) or a full path.</param>
    /// <param name="environment">Extra environment variables for every command (for example to
    /// ignore the user's own git settings in tests).</param>
    public GitRunner(string gitExe = "git", IReadOnlyDictionary<string, string>? environment = null)
    {
        GitExe = gitExe;
        _environment = environment ?? new Dictionary<string, string>();
    }

    public string GitExe { get; }

    /// <summary>
    /// Runs <c>git &lt;arguments&gt;</c> in <paramref name="workingDirectory"/>. Arguments are passed one
    /// by one, so spaces and quotes inside them need no escaping.
    /// </summary>
    /// <param name="timeout">Null = <see cref="DefaultTimeout"/>; use
    /// <see cref="Timeout.InfiniteTimeSpan"/> for no limit.</param>
    public GitResult Run(string workingDirectory, IEnumerable<string> arguments, TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo(GitExe)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in arguments) psi.ArgumentList.Add(a);

        // Never wait for a password or a question on a console nobody can see.
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var kv in _environment) psi.Environment[kv.Key] = kv.Value;

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or DirectoryNotFoundException)
        {
            return new GitResult(-1, string.Empty, $"Could not start git ({GitExe}): {ex.Message}");
        }
        if (process is null)
            return new GitResult(-1, string.Empty, $"Could not start git ({GitExe}).");

        using (process)
        {
            try { process.StandardInput.Close(); } catch (IOException) { }

            var outTask = process.StandardOutput.ReadToEndAsync();
            var errTask = process.StandardError.ReadToEndAsync();

            var limit = timeout ?? DefaultTimeout;
            var milliseconds = limit == Timeout.InfiniteTimeSpan ? -1 : (int)Math.Min(limit.TotalMilliseconds, int.MaxValue);

            var timedOut = false;
            if (!process.WaitForExit(milliseconds))
            {
                timedOut = true;
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                process.WaitForExit();
            }

            Task.WaitAll(outTask, errTask);
            var error = errTask.Result;
            if (timedOut)
                error = $"Timed out after {(int)limit.TotalSeconds} seconds (stopped). {error}".Trim();

            return new GitResult(timedOut ? -1 : process.ExitCode, outTask.Result, error, timedOut);
        }
    }

    /// <summary>Convenience overload: <c>runner.Run(dir, "status", "--short")</c>.</summary>
    public GitResult Run(string workingDirectory, params string[] arguments)
        => Run(workingDirectory, (IEnumerable<string>)arguments);
}
