using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class StarterFilesTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "gd-starter-" + Guid.NewGuid().ToString("N"));

    public StarterFilesTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { /* temp folder, best effort */ }
    }

    [Fact]
    public void Empty_folder_gets_README_then_LICENSE()
    {
        var made = StarterFiles.Ensure(dir, "my-app", "alexis", 2026);
        Assert.Equal(new[] { "README.md", "LICENSE" }, made);
        Assert.Equal("# my-app\n\nA short description of what this project does.\n\n## License\n\nMIT (c) 2026 alexis\n",
            File.ReadAllText(Path.Combine(dir, "README.md")));
        var lic = File.ReadAllText(Path.Combine(dir, "LICENSE"));
        Assert.StartsWith("MIT License\n\nCopyright (c) 2026 alexis\n\nPermission is hereby granted", lic);
        Assert.Contains("THE SOFTWARE IS PROVIDED \"AS IS\"", lic);
        Assert.EndsWith("THE USE OR OTHER DEALINGS IN THE SOFTWARE.\n", lic);
    }

    [Fact]
    public void Files_are_LF_without_BOM()
    {
        StarterFiles.Ensure(dir, "x", "y", 2026);
        foreach (var f in new[] { "README.md", "LICENSE" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(dir, f));
            Assert.NotEqual(0xEF, bytes[0]);
            Assert.DoesNotContain((byte)'\r', bytes);
        }
    }

    [Theory]
    [InlineData("README")]
    [InlineData("README.md")]
    [InlineData("README.txt")]
    [InlineData("readme.md")]
    [InlineData("Readme.TXT")]
    public void Any_spelling_of_a_README_counts(string existing)
    {
        File.WriteAllText(Path.Combine(dir, existing), "mine");
        var made = StarterFiles.Ensure(dir, "x", "y", 2026);
        Assert.Equal(new[] { "LICENSE" }, made);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, existing)));
    }

    [Theory]
    [InlineData("LICENSE")]
    [InlineData("LICENSE.md")]
    [InlineData("license.txt")]
    [InlineData("LICENSE-MIT")]
    public void Any_file_starting_with_LICENSE_counts(string existing)
    {
        File.WriteAllText(Path.Combine(dir, existing), "mine");
        var made = StarterFiles.Ensure(dir, "x", "y", 2026);
        Assert.Equal(new[] { "README.md" }, made);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(dir, existing)));
    }

    [Fact]
    public void Names_that_only_look_similar_do_not_count()
    {
        File.WriteAllText(Path.Combine(dir, "README.rst"), "x");
        File.WriteAllText(Path.Combine(dir, "NOTICE"), "x");
        Assert.Equal(new[] { "README.md", "LICENSE" }, StarterFiles.Ensure(dir, "x", "y", 2026));
    }

    [Fact]
    public void A_README_in_a_subfolder_does_not_count()
    {
        Directory.CreateDirectory(Path.Combine(dir, "docs"));
        File.WriteAllText(Path.Combine(dir, "docs", "README.md"), "x");
        Assert.Contains("README.md", StarterFiles.Ensure(dir, "x", "y", 2026));
    }

    [Fact]
    public void Nothing_to_do_when_both_exist()
    {
        File.WriteAllText(Path.Combine(dir, "README.md"), "a");
        File.WriteAllText(Path.Combine(dir, "LICENSE"), "b");
        var made = StarterFiles.Ensure(dir, "x", "y", 2026);
        Assert.Empty(made);
        Assert.Null(StarterFiles.AddedMessage(made));
    }

    [Fact]
    public void Year_defaults_to_this_year()
    {
        StarterFiles.Ensure(dir, "x", "y");
        Assert.Contains($"MIT (c) {DateTime.Now.Year} y", File.ReadAllText(Path.Combine(dir, "README.md")));
    }

    [Theory]
    [InlineData("alexis/my-app", "ignored", "my-app")]
    [InlineData("my-app", "ignored", "my-app")]
    [InlineData("", "Fallback", "Fallback")]
    [InlineData(null, "Fallback", "Fallback")]
    [InlineData("owner/", "Fallback", "Fallback")]
    public void ProjectName_takes_the_repo_part_else_the_fallback(string? repo, string fallback, string expected)
        => Assert.Equal(expected, StarterFiles.ProjectName(repo, fallback));

    [Fact]
    public void Message_lists_what_was_added()
        => Assert.Equal("Starter files added: README.md, LICENSE",
            StarterFiles.AddedMessage(new[] { "README.md", "LICENSE" }));
}
