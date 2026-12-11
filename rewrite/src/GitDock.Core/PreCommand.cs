namespace GitDock.Core;

/// <summary>What the user's own command did. <paramref name="Lines"/> are the first lines it printed.</summary>
public sealed record PreCommandResult(bool Ok, string Message, IReadOnlyList<string> Lines);

/// <summary>Runs the command the user wants done inside the project before the commit (ps:1219-1227).</summary>
public sealed class PreCommand
{
    public const int MaxLines = 15;
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(10);

    private readonly IToolRunner _shell;

    /// <param name="shell">Runs the command interpreter: <see cref="CreateShell"/> for real, a fake in tests.</param>
    public PreCommand(IToolRunner shell) => _shell = shell;

    /// <summary>cmd.exe on Windows, sh elsewhere.</summary>
    public static IToolRunner CreateShell() => new GitRunner(OperatingSystem.IsWindows() ? "cmd.exe" : "sh");

    /// <summary>
    /// Runs <paramref name="command"/> with <paramref name="folder"/> as the working folder. An empty
    /// command is a success that did nothing. A command that fails or runs over 10 minutes is a failure.
    /// </summary>
    public PreCommandResult Run(string command, string folder)
    {
        if (string.IsNullOrWhiteSpace(command)) return new(true, string.Empty, []);
        if (!Directory.Exists(folder)) return new(false, "The project folder is not there: " + folder, []);

        // Windows reads the command from a script file, so quotes and percent signs behave as typed.
        string? script = null;
        IReadOnlyList<string> args;
        if (OperatingSystem.IsWindows())
        {
            script = Path.Combine(Path.GetTempPath(), "gitdock-pre-" + Guid.NewGuid().ToString("N") + ".cmd");
            File.WriteAllText(script, "@echo off\r\n" + command + "\r\n");
            args = ["/c", script];
        }
        else
        {
            args = ["-c", command];
        }

        try
        {
            var r = _shell.Run(folder, args, Limit);
            var lines = (r.Output + "\n" + r.Error)
                .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(MaxLines).ToList();
            return r.Succeeded
                ? new(true, "Your command finished.", lines)
                : new(false, "Your command failed: " + (r.TimedOut ? r.Error : lines.FirstOrDefault() ?? "exit code " + r.ExitCode), lines);
        }
        finally
        {
            if (script is not null) File.Delete(script);
        }
    }
}
