namespace GitDock.Core;

/// <summary>The kinds of project GitDock can write a starter .gitignore for.</summary>
public enum ProjectKind
{
    General,
    Android,
    Node,
    Cpp,
    Python,
}

/// <summary>
/// Starter .gitignore by project kind (Ensure-GitIgnore in the PowerShell app, ps:1228).
/// Detection looks only at the top folder and follows the same order: Android, Node, C/C++, Python.
/// </summary>
public static class GitIgnoreTemplates
{
    private static readonly string[] Common = [".DS_Store", "Thumbs.db", "desktop.ini", "*.log", ".env"];

    private static readonly string[] CppExtensions = [".c", ".cpp", ".cc", ".h", ".hpp"];

    /// <summary>The words shown to the user for a kind ("Android / Gradle", "Node", ...).</summary>
    public static string Label(ProjectKind kind) => kind switch
    {
        ProjectKind.Android => "Android / Gradle",
        ProjectKind.Node => "Node",
        ProjectKind.Cpp => "C / C++",
        ProjectKind.Python => "Python",
        _ => "general",
    };

    /// <summary>What kind of project the top folder looks like.</summary>
    public static ProjectKind Detect(string directory)
    {
        if (Directory.EnumerateFiles(directory, "settings.gradle*").Any()) return ProjectKind.Android;
        if (File.Exists(Path.Combine(directory, "package.json"))) return ProjectKind.Node;
        if (File.Exists(Path.Combine(directory, "CMakeLists.txt"))
            || File.Exists(Path.Combine(directory, "Makefile"))
            || Directory.EnumerateFiles(directory).Any(f => CppExtensions.Contains(
                Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)))
            return ProjectKind.Cpp;
        if (File.Exists(Path.Combine(directory, "requirements.txt"))
            || Directory.EnumerateFiles(directory, "*.py").Any())
            return ProjectKind.Python;
        return ProjectKind.General;
    }

    /// <summary>The lines of the file for a kind: the common ones first, then the kind's own.</summary>
    public static IReadOnlyList<string> Lines(ProjectKind kind)
    {
        string[] own = kind switch
        {
            ProjectKind.Android =>
                [".gradle/", "build/", "local.properties", ".idea/", "*.iml", "captures/",
                 ".externalNativeBuild/", ".cxx/", "*.apk", "*.aab"],
            ProjectKind.Node => ["node_modules/", "dist/", ".next/", "coverage/", "npm-debug.log*"],
            ProjectKind.Cpp =>
                ["build/", "out/", "cmake-build-*/", "*.o", "*.obj", "*.a", "*.lib", "*.so", "*.dll",
                 "*.exe", "*.pdb", "*.ilk", "*.out", ".vs/", ".vscode/"],
            ProjectKind.Python => ["__pycache__/", "*.pyc", ".venv/", "venv/", "*.egg-info/", "dist/"],
            _ => [],
        };
        return [.. Common, .. own];
    }

    /// <summary>The file text: LF line ends, one trailing newline.</summary>
    public static string Content(ProjectKind kind) => string.Join("\n", Lines(kind)) + "\n";

    /// <summary>
    /// Writes a .gitignore in <paramref name="directory"/> unless one is already there (never touches an existing
    /// file). Returns the kind it wrote, or null when the folder already had one.
    /// </summary>
    public static ProjectKind? EnsureExists(string directory)
    {
        var path = Path.Combine(directory, ".gitignore");
        if (File.Exists(path)) return null;
        var kind = Detect(directory);
        File.WriteAllText(path, Content(kind), new System.Text.UTF8Encoding(false));
        return kind;
    }

    /// <summary>The log line for a created file.</summary>
    public static string CreatedMessage(ProjectKind kind) =>
        $"No .gitignore found - created a {Label(kind)} one.";
}
