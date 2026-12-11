using System.Text;
using System.Text.RegularExpressions;

namespace GitDock.Core;

/// <summary>The build types of the Build card, in the PowerShell combo box order.</summary>
public enum BuildType { CommitOnly = 0, AndroidApk = 1, ExistingWorkflow = 2 }

/// <summary>What a new Android workflow is written from. Empty or invalid values fall back to the PowerShell defaults.</summary>
public sealed record AndroidWorkflowOptions(
    string? Java = null, string? Gradle = null, string? Task = null, string? Repo = null, bool Release = true);

/// <summary>Which workflow to build with. <see cref="Message"/> is a log line, or the reason when not Ok.</summary>
public sealed record WorkflowPlan(bool Ok, BuildType Type, string FileName, string? Message = null);

/// <summary>
/// The GitHub Actions workflow for a build (Ensure-Workflow ps:1251 and the choice around it ps:1476).
/// An existing workflow file is never touched.
/// </summary>
public static class AndroidWorkflow
{
    public const string DefaultFileName = "build.yml";

    /// <summary>
    /// Makes sure there is a workflow to run: keeps the named file, else writes the Android one (APK builds of
    /// Gradle projects), else switches to a workflow the project already has, else fails with the reason.
    /// </summary>
    public static WorkflowPlan Prepare(string directory, BuildType type, string? fileName, AndroidWorkflowOptions options)
    {
        var wf = string.IsNullOrWhiteSpace(fileName) ? DefaultFileName : fileName.Trim();
        if (type == BuildType.CommitOnly) return new(true, type, wf);

        if (wf.IndexOfAny(['/', '\\']) >= 0 || !IsYaml(wf))
            return new(false, type, wf, "The workflow file must be a plain file name ending in .yml or .yaml, like " + DefaultFileName + ".");

        var folder = Path.Combine(directory, ".github", "workflows");
        var path = Path.Combine(folder, wf);
        if (File.Exists(path)) return new(true, type, wf);

        if (type == BuildType.AndroidApk && IsGradleProject(directory))
        {
            var yaml = Yaml(options, File.Exists(Path.Combine(directory, "gradlew")));
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, yaml, new UTF8Encoding(false));
            return new(true, type, wf, $"Created the GitHub Actions workflow .github/workflows/{wf}.");
        }

        var others = Find(directory);
        if (others.Count > 0)
        {
            var pick = Best(others);
            return new(true, BuildType.ExistingWorkflow, pick,
                $"There is no {wf} in this project - using the workflow it already has: {pick}");
        }

        return new(false, type, wf, type == BuildType.AndroidApk
            ? "Build type is \"Android APK\" but this project has no settings.gradle, so it is not an Android project. "
              + "Pick \"Run an existing workflow\" (if the project has its own .github/workflows file) or \"Just commit & push\"."
            : $"There is no workflow file .github/workflows/{wf} in this project. Put your workflow file there, or pick another Build type.");
    }

    /// <summary>The names of the workflow files in the project, sorted.</summary>
    public static IReadOnlyList<string> Find(string directory)
    {
        var folder = Path.Combine(directory, ".github", "workflows");
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder).Select(Path.GetFileName).OfType<string>()
            .Where(IsYaml).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The first name that looks like a build or release workflow, else the first one.</summary>
    public static string Best(IReadOnlyList<string> names)
        => names.FirstOrDefault(n => Regex.IsMatch(n, "exe|release|build", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
           ?? names[0];

    /// <summary>The workflow text, with LF line ends.</summary>
    public static string Yaml(AndroidWorkflowOptions options, bool hasGradleWrapper)
    {
        var java = Valid(options.Java, @"^\d+\z", "17");
        var gradle = Valid(options.Gradle, @"^[\d.]+\z", "8.9");
        var task = Valid(options.Task, @"^[\w:.-]+\z", "assembleDebug");
        var artifact = Valid((options.Repo ?? "").Split('/')[^1], @"^[\w.-]+\z", "app") + "-apk";

        var gradleVersion = hasGradleWrapper ? "\n" : $"        with:\n          gradle-version: '{gradle}'\n\n";
        var build = hasGradleWrapper ? $"chmod +x gradlew && ./gradlew {task} --no-daemon" : $"gradle {task} --no-daemon";
        var release = options.Release
            ? "\n      - name: Publish APK to Releases\n"
              + "        env:\n"
              + "          GH_TOKEN: ${{ github.token }}\n"
              + "        run: |\n"
              + "          gh release create \"build-${{ github.run_number }}\" $(find . -path '*/build/outputs/apk/*' -name '*.apk') "
              + "--title \"Build ${{ github.run_number }}\" --notes \"APK built from commit ${{ github.sha }}\"\n"
            : "";

        return Template()
            .Replace("__JAVA__", java)
            .Replace("__GRADLE_VERSION__\n", gradleVersion)
            .Replace("__BUILD__", build)
            .Replace("__ARTIFACT__", artifact)
            .Replace("__RELEASE__", release);
    }

    private static string Template()
    {
        using var stream = typeof(AndroidWorkflow).Assembly.GetManifestResourceStream("android-build.yml")
            ?? throw new InvalidOperationException("The Android workflow template is missing from GitDock.Core.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        // A Windows checkout may turn the template into CRLF.
        return reader.ReadToEnd().Replace("\r\n", "\n").TrimEnd('\n');
    }

    private static bool IsGradleProject(string directory)
        => Directory.EnumerateFiles(directory).Any(f =>
            Path.GetFileName(f).StartsWith("settings.gradle", StringComparison.OrdinalIgnoreCase));

    private static bool IsYaml(string name)
        => name.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase);

    private static string Valid(string? value, string pattern, string fallback)
        => value is not null && Regex.IsMatch(value, pattern) ? value : fallback;
}
