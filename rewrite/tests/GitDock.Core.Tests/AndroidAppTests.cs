using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class AndroidAppTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gd-android-" + Guid.NewGuid().ToString("N"));

    public AndroidAppTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string relative, string content)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string MakeApp(string module = "app", string manifest = "<manifest><application android:label=\"@string/app_name\"/></manifest>")
    {
        Put(module + "/build.gradle.kts", "plugins { id(\"com.android.application\") }");
        Put(module + "/src/main/AndroidManifest.xml", manifest);
        return Path.Combine(_root, module, "src", "main");
    }

    [Fact]
    public void Finds_the_module_that_applies_the_application_plugin()
    {
        Put("lib/build.gradle.kts", "plugins { id(\"com.android.library\") }");
        Put("lib/src/main/AndroidManifest.xml", "<manifest/>");
        var main = MakeApp("app");

        Assert.Equal(main, AndroidApp.FindMain(_root));
    }

    [Fact]
    public void The_version_catalog_form_of_the_plugin_counts_too()
    {
        Put("app/build.gradle.kts", "plugins { alias(libs.plugins.android.application) }");
        Put("app/src/main/AndroidManifest.xml", "<manifest/>");

        Assert.NotNull(AndroidApp.FindMain(_root));
    }

    [Fact]
    public void Build_output_and_projects_without_an_app_are_ignored()
    {
        MakeApp("build/generated");
        Put("lib/build.gradle", "apply plugin: 'com.android.library'");
        Put("lib/src/main/AndroidManifest.xml", "<manifest/>");

        Assert.Null(AndroidApp.FindMain(_root));
    }

    [Fact]
    public void An_existing_name_is_replaced()
    {
        var main = MakeApp();
        var strings = Put("app/src/main/res/values/strings.xml",
            "<resources>\n    <string name=\"app_name\">Old</string>\n    <string name=\"hi\">Hi</string>\n</resources>\n");

        var r = AndroidApp.SetName(_root, "My App");

        Assert.True(r.Done);
        Assert.Null(r.Note);
        var text = File.ReadAllText(strings);
        Assert.Contains("<string name=\"app_name\">My App</string>", text);
        Assert.DoesNotContain("Old", text);
        Assert.Contains("name=\"hi\"", text);
    }

    [Fact]
    public void A_missing_entry_is_added_before_the_closing_tag()
    {
        MakeApp();
        var strings = Put("app/src/main/res/values/strings.xml", "<resources>\n</resources>\n");

        AndroidApp.SetName(_root, "Notes");

        Assert.Equal("<resources>\n    <string name=\"app_name\">Notes</string>\n</resources>\n", File.ReadAllText(strings));
    }

    [Fact]
    public void A_missing_file_is_created()
    {
        MakeApp();

        AndroidApp.SetName(_root, "Notes");

        var created = Path.Combine(_root, "app", "src", "main", "res", "values", "strings.xml");
        Assert.Contains("<string name=\"app_name\">Notes</string>", File.ReadAllText(created));
    }

    [Fact]
    public void Special_characters_are_escaped_and_dollar_signs_stay()
    {
        MakeApp();
        var strings = Put("app/src/main/res/values/strings.xml", "<resources><string name=\"app_name\">Old</string></resources>");

        AndroidApp.SetName(_root, "Tom's \"A&B\" <$1>");

        Assert.Contains("Tom\\'s \\\"A&amp;B\\\" &lt;$1&gt;", File.ReadAllText(strings));
    }

    [Fact]
    public void A_manifest_without_the_label_reference_gets_a_note()
    {
        MakeApp(manifest: "<manifest><application android:label=\"Fixed\"/></manifest>");

        var r = AndroidApp.SetName(_root, "Notes");

        Assert.True(r.Done);
        Assert.Contains("@string/app_name", r.Note);
    }

    [Fact]
    public void Without_an_android_app_or_a_name_nothing_changes()
    {
        Assert.False(AndroidApp.SetName(_root, "Notes").Done);
        MakeApp();
        Assert.False(AndroidApp.SetName(_root, "  ").Done);
    }
}
