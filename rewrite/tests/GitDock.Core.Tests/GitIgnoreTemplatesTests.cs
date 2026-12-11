using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class GitIgnoreTemplatesTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "gd-ignore-" + Guid.NewGuid().ToString("N"));

    public GitIgnoreTemplatesTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { /* temp folder, best effort */ }
    }

    private void Touch(string name) => File.WriteAllText(Path.Combine(dir, name), "x");

    [Fact]
    public void Empty_folder_is_general()
        => Assert.Equal(ProjectKind.General, GitIgnoreTemplates.Detect(dir));

    [Theory]
    [InlineData("settings.gradle")]
    [InlineData("settings.gradle.kts")]
    public void Gradle_settings_means_Android(string file)
    {
        Touch(file);
        Assert.Equal(ProjectKind.Android, GitIgnoreTemplates.Detect(dir));
    }

    [Fact]
    public void Package_json_means_Node()
    {
        Touch("package.json");
        Assert.Equal(ProjectKind.Node, GitIgnoreTemplates.Detect(dir));
    }

    [Theory]
    [InlineData("CMakeLists.txt")]
    [InlineData("Makefile")]
    [InlineData("main.cpp")]
    [InlineData("util.H")]
    public void C_and_C_plus_plus_markers(string file)
    {
        Touch(file);
        Assert.Equal(ProjectKind.Cpp, GitIgnoreTemplates.Detect(dir));
    }

    [Theory]
    [InlineData("requirements.txt")]
    [InlineData("app.py")]
    public void Python_markers(string file)
    {
        Touch(file);
        Assert.Equal(ProjectKind.Python, GitIgnoreTemplates.Detect(dir));
    }

    [Fact]
    public void Order_is_Android_then_Node_then_Cpp_then_Python()
    {
        Touch("app.py");
        Assert.Equal(ProjectKind.Python, GitIgnoreTemplates.Detect(dir));
        Touch("main.c");
        Assert.Equal(ProjectKind.Cpp, GitIgnoreTemplates.Detect(dir));
        Touch("package.json");
        Assert.Equal(ProjectKind.Node, GitIgnoreTemplates.Detect(dir));
        Touch("settings.gradle");
        Assert.Equal(ProjectKind.Android, GitIgnoreTemplates.Detect(dir));
    }

    [Fact]
    public void Source_files_in_subfolders_do_not_count()
    {
        Directory.CreateDirectory(Path.Combine(dir, "src"));
        File.WriteAllText(Path.Combine(dir, "src", "main.cpp"), "x");
        Assert.Equal(ProjectKind.General, GitIgnoreTemplates.Detect(dir));
    }

    [Theory]
    [InlineData(ProjectKind.General)]
    [InlineData(ProjectKind.Android)]
    [InlineData(ProjectKind.Node)]
    [InlineData(ProjectKind.Cpp)]
    [InlineData(ProjectKind.Python)]
    public void Every_kind_starts_with_the_common_lines_and_ends_with_one_newline(ProjectKind kind)
    {
        var text = GitIgnoreTemplates.Content(kind);
        Assert.StartsWith(".DS_Store\nThumbs.db\ndesktop.ini\n*.log\n.env\n", text);
        Assert.EndsWith("\n", text);
        Assert.False(text.EndsWith("\n\n"));
        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public void Kinds_add_their_own_lines()
    {
        Assert.Contains("*.apk", GitIgnoreTemplates.Lines(ProjectKind.Android));
        Assert.Contains("node_modules/", GitIgnoreTemplates.Lines(ProjectKind.Node));
        Assert.Contains("*.exe", GitIgnoreTemplates.Lines(ProjectKind.Cpp));
        Assert.Contains("__pycache__/", GitIgnoreTemplates.Lines(ProjectKind.Python));
        Assert.Equal(5, GitIgnoreTemplates.Lines(ProjectKind.General).Count);
    }

    [Fact]
    public void EnsureExists_writes_the_detected_kind_without_a_BOM()
    {
        Touch("package.json");
        Assert.Equal(ProjectKind.Node, GitIgnoreTemplates.EnsureExists(dir));
        var bytes = File.ReadAllBytes(Path.Combine(dir, ".gitignore"));
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Contains("node_modules/", System.Text.Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void EnsureExists_never_touches_an_existing_file()
    {
        var path = Path.Combine(dir, ".gitignore");
        File.WriteAllText(path, "mine\n");
        Assert.Null(GitIgnoreTemplates.EnsureExists(dir));
        Assert.Equal("mine\n", File.ReadAllText(path));
    }

    [Fact]
    public void Message_names_the_kind()
        => Assert.Equal("No .gitignore found - created a C / C++ one.",
            GitIgnoreTemplates.CreatedMessage(ProjectKind.Cpp));
}
