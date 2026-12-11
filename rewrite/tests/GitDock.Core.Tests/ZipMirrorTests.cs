using System.IO.Compression;
using GitDock.Core;
using Xunit;

namespace GitDock.Core.Tests;

public class ZipMirrorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gitdock-mirror-" + Guid.NewGuid().ToString("N"));

    public ZipMirrorTests() => Directory.CreateDirectory(_root);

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

    /// <summary>A ZIP with the given entries ("path" -> text). Paths use "/".</summary>
    private string Zip(params (string Path, string Text)[] entries)
    {
        var zip = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        foreach (var (path, text) in entries)
        {
            using var w = new StreamWriter(archive.CreateEntry(path).Open());
            w.Write(text);
        }
        return zip;
    }

    private string Dest() => Path.Combine(_root, "work");

    private static string Read(string folder, string rel) => File.ReadAllText(Path.Combine(folder, rel));

    private static void Put(string folder, string rel, string text)
    {
        var f = Path.Combine(folder, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, text);
    }

    [Fact]
    public void A_wrapping_folder_is_unwrapped()
    {
        var dest = Dest();
        var result = ZipMirror.Apply(Zip(("MyApp-main/build.gradle", "g"), ("MyApp-main/app/x.txt", "x")), dest);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("g", Read(dest, "build.gradle"));
        Assert.Equal("x", Read(dest, Path.Combine("app", "x.txt")));
        Assert.False(Directory.Exists(Path.Combine(dest, "MyApp-main")));
        Assert.Equal(new[] { "Extracting ZIP...", "Copying project into the working folder..." }, result.Lines);
    }

    [Fact]
    public void Several_wrapping_folders_are_unwrapped_and_MACOSX_does_not_count()
    {
        var dest = Dest();
        var result = ZipMirror.Apply(Zip(("outer/inner/readme.txt", "r"), ("__MACOSX/outer/._readme.txt", "junk")), dest);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("r", Read(dest, "readme.txt"));
    }

    [Theory]
    [InlineData("app")]
    [InlineData("src")]
    [InlineData("lib")]
    [InlineData("Docs")]
    public void A_single_project_folder_is_not_unwrapped(string name)
    {
        var dest = Dest();
        ZipMirror.Apply(Zip(($"{name}/a.txt", "a")), dest);

        Assert.Equal("a", Read(dest, Path.Combine(name, "a.txt")));
    }

    [Fact]
    public void A_single_file_is_not_unwrapped()
    {
        var dest = Dest();
        ZipMirror.Apply(Zip(("only/one.txt", "1")), dest);

        Assert.Equal("1", Read(dest, "one.txt"));
    }

    [Fact]
    public void Files_the_ZIP_no_longer_has_are_removed_and_changed_ones_replaced()
    {
        var dest = Dest();
        Put(dest, "old.txt", "old");
        Put(dest, Path.Combine("gone", "deep.txt"), "deep");
        Put(dest, "keep.txt", "before");
        File.SetAttributes(Path.Combine(dest, "old.txt"), FileAttributes.ReadOnly);

        var result = ZipMirror.Apply(Zip(("keep.txt", "after"), ("new/n.txt", "n")), dest);

        Assert.True(result.Ok, result.Message);
        Assert.False(File.Exists(Path.Combine(dest, "old.txt")));
        Assert.False(Directory.Exists(Path.Combine(dest, "gone")));
        Assert.Equal("after", Read(dest, "keep.txt"));
        Assert.Equal("n", Read(dest, Path.Combine("new", "n.txt")));
    }

    [Fact]
    public void The_git_folder_is_left_alone_on_both_sides()
    {
        var dest = Dest();
        Put(dest, Path.Combine(".git", "HEAD"), "ref: refs/heads/main");

        ZipMirror.Apply(Zip(("a.txt", "a"), (".git/HEAD", "from zip")), dest);

        Assert.Equal("ref: refs/heads/main", Read(dest, Path.Combine(".git", "HEAD")));
    }

    [Fact]
    public void A_file_and_a_folder_of_the_same_name_swap_places()
    {
        var dest = Dest();
        Put(dest, "thing", "was a file");
        Put(dest, Path.Combine("other", "x.txt"), "was a folder");

        var result = ZipMirror.Apply(Zip(("thing/in.txt", "i"), ("other", "now a file")), dest);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("i", Read(dest, Path.Combine("thing", "in.txt")));
        Assert.Equal("now a file", Read(dest, "other"));
    }

    [Fact]
    public void An_existing_signing_key_is_kept_and_a_different_one_in_the_ZIP_is_reported()
    {
        var dest = Dest();
        Put(dest, Path.Combine("app", "debug.keystore"), "my key");
        Put(dest, "debug.keystore", "top key");

        var result = ZipMirror.Apply(Zip(("app/debug.keystore", "zip key"), ("app/a.txt", "a"), ("debug.keystore", "top key")), dest);

        Assert.True(result.Ok, result.Message);
        Assert.Equal("my key", Read(dest, Path.Combine("app", "debug.keystore")));
        Assert.Equal("top key", Read(dest, "debug.keystore"));
        Assert.Contains("Keeping your existing signing key (app/debug.keystore) so updates keep installing over the old app.", result.Lines);
        Assert.DoesNotContain(result.Lines, l => l.Contains("(debug.keystore)"));
    }

    [Fact]
    public void A_signing_key_missing_from_the_ZIP_is_put_back_quietly()
    {
        var dest = Dest();
        Put(dest, Path.Combine("app", "debug.keystore"), "my key");

        var result = ZipMirror.Apply(Zip(("readme.txt", "r"), ("src/x.txt", "x")), dest);

        Assert.Equal("my key", Read(dest, Path.Combine("app", "debug.keystore")));
        Assert.Equal(2, result.Lines.Count);
    }

    [Fact]
    public void A_file_that_is_not_a_ZIP_is_reported()
    {
        var bad = Path.Combine(_root, "bad.zip");
        File.WriteAllText(bad, "not a zip");

        var result = ZipMirror.Apply(bad, Dest());

        Assert.False(result.Ok);
        Assert.StartsWith("Could not read the ZIP", result.Message);
    }

    [Fact]
    public void An_entry_that_climbs_out_of_the_folder_is_refused()
    {
        var dest = Dest();
        var result = ZipMirror.Apply(Zip(("../escape.txt", "bad")), dest);

        Assert.False(result.Ok);
        Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), "escape.txt")));
    }
}
