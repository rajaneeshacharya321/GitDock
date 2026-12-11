using GitDock.Core;
using SkiaSharp;
using Xunit;

namespace GitDock.Core.Tests;

public sealed class LogoIconsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gd-logo-" + Guid.NewGuid().ToString("N"));

    public LogoIconsTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string relative, string content)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Res(string relative) => Path.Combine(_root, "app", "src", "main", "res", relative.Replace('/', Path.DirectorySeparatorChar));

    private void MakeApp()
    {
        Put("app/build.gradle.kts", "plugins { id(\"com.android.application\") }");
        Put("app/src/main/AndroidManifest.xml", "<manifest/>");
    }

    private void OldIcon(string folder, string file) => Put("app/src/main/res/" + folder + "/" + file, "old");

    /// <summary>A solid red picture on disk.</summary>
    private string Logo(int width, int height, string name = "logo.png")
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_root, name);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private static SKBitmap Load(string path) => SKBitmap.Decode(File.ReadAllBytes(path));

    [Fact]
    public void Without_crop_the_whole_picture_fits_inside_the_square()
    {
        Assert.Equal((0, 12, 48, 24), LogoIcons.Fit(200, 100, 48, crop: false));
        Assert.Equal((12, 0, 24, 48), LogoIcons.Fit(100, 200, 48, crop: false));
    }

    [Fact]
    public void With_crop_the_square_is_filled_and_the_long_side_is_cut()
    {
        Assert.Equal((-24, 0, 96, 48), LogoIcons.Fit(200, 100, 48, crop: true));
        Assert.Equal((0, -24, 48, 96), LogoIcons.Fit(100, 200, 48, crop: true));
    }

    [Fact]
    public void A_square_picture_is_the_same_with_or_without_crop()
    {
        Assert.Equal(LogoIcons.Fit(512, 512, 96, crop: false), LogoIcons.Fit(512, 512, 96, crop: true));
    }

    [Fact]
    public void Render_gives_a_square_png_with_transparent_bars_when_not_cropped()
    {
        using var logo = LogoIcons.Read(Logo(200, 100), out _)!;

        using var icon = SKBitmap.Decode(LogoIcons.Render(logo, 48, crop: false));

        Assert.Equal((48, 48), (icon.Width, icon.Height));
        Assert.Equal(0, icon.GetPixel(24, 2).Alpha);   // bar above the picture
        Assert.Equal(255, icon.GetPixel(24, 24).Alpha); // the picture itself
        Assert.Equal(255, icon.GetPixel(24, 24).Red);
    }

    [Fact]
    public void Render_with_crop_fills_the_whole_square()
    {
        using var logo = LogoIcons.Read(Logo(200, 100), out _)!;

        using var icon = SKBitmap.Decode(LogoIcons.Render(logo, 48, crop: true));

        Assert.Equal(255, icon.GetPixel(1, 1).Alpha);
        Assert.Equal(255, icon.GetPixel(46, 46).Alpha);
    }

    [Fact]
    public void Apply_writes_both_icons_at_every_density_the_app_has()
    {
        MakeApp();
        OldIcon("mipmap-mdpi", "ic_launcher.png");
        OldIcon("mipmap-mdpi", "ic_launcher_round.png");
        OldIcon("mipmap-xxhdpi", "ic_launcher.png");

        var result = LogoIcons.Apply(_root, Logo(300, 300), crop: false);

        Assert.True(result.Ok);
        Assert.Equal("Logo applied to the app icon.", result.Message);
        Assert.Equal(3, result.Written);
        Assert.Null(result.Note);
        using (var small = Load(Res("mipmap-mdpi/ic_launcher_round.png"))) Assert.Equal(48, small.Width);
        using (var big = Load(Res("mipmap-xxhdpi/ic_launcher.png"))) Assert.Equal(144, big.Width);
        Assert.False(File.Exists(Res("mipmap-xxhdpi/ic_launcher_round.png"))); // had none, gets none
    }

    [Fact]
    public void Apply_does_not_create_density_folders_the_app_lacks()
    {
        MakeApp();
        OldIcon("mipmap-hdpi", "ic_launcher.png");

        LogoIcons.Apply(_root, Logo(64, 64), crop: false);

        Assert.False(Directory.Exists(Res("mipmap-mdpi")));
        Assert.True(File.Exists(Res("mipmap-hdpi/ic_launcher.png")));
    }

    [Fact]
    public void An_old_webp_icon_is_replaced_by_a_png()
    {
        MakeApp();
        OldIcon("mipmap-xhdpi", "ic_launcher.webp");

        var result = LogoIcons.Apply(_root, Logo(64, 64), crop: false);

        Assert.Equal(1, result.Written);
        Assert.False(File.Exists(Res("mipmap-xhdpi/ic_launcher.webp")));
        using var icon = Load(Res("mipmap-xhdpi/ic_launcher.png"));
        Assert.Equal(96, icon.Width);
    }

    [Fact]
    public void An_app_without_icons_gets_one_xxxhdpi_launcher_icon()
    {
        MakeApp();

        var result = LogoIcons.Apply(_root, Logo(64, 64), crop: false);

        Assert.True(result.Ok);
        Assert.Equal(1, result.Written);
        using var icon = Load(Res("mipmap-xxxhdpi/ic_launcher.png"));
        Assert.Equal((192, 192), (icon.Width, icon.Height));
    }

    [Fact]
    public void An_adaptive_icon_is_reported_as_a_note()
    {
        MakeApp();
        OldIcon("mipmap-mdpi", "ic_launcher.png");
        Put("app/src/main/res/mipmap-anydpi-v26/ic_launcher.xml", "<adaptive-icon/>");

        var result = LogoIcons.Apply(_root, Logo(64, 64), crop: false);

        Assert.True(result.Ok);
        Assert.Contains("adaptive icon", result.Note);
    }

    [Fact]
    public void A_file_that_is_not_a_picture_changes_nothing()
    {
        MakeApp();
        OldIcon("mipmap-mdpi", "ic_launcher.webp");
        var bad = Put("notes.png", "this is not an image");

        var result = LogoIcons.Apply(_root, bad, crop: false);

        Assert.False(result.Ok);
        Assert.Contains("Can't read that image", result.Message);
        Assert.Equal("old", File.ReadAllText(Res("mipmap-mdpi/ic_launcher.webp")));
        Assert.False(File.Exists(Res("mipmap-mdpi/ic_launcher.png")));
    }

    [Fact]
    public void A_missing_logo_file_is_reported()
    {
        MakeApp();

        var result = LogoIcons.Apply(_root, Path.Combine(_root, "nope.png"), crop: false);

        Assert.False(result.Ok);
        Assert.Contains("was not found", result.Message);
    }

    [Fact]
    public void An_empty_logo_path_does_nothing()
    {
        MakeApp();

        var result = LogoIcons.Apply(_root, "  ", crop: false);

        Assert.False(result.Ok);
        Assert.Equal("No logo given.", result.Message);
    }

    [Fact]
    public void A_project_without_an_android_app_is_skipped()
    {
        var result = LogoIcons.Apply(_root, Logo(64, 64), crop: false);

        Assert.False(result.Ok);
        Assert.Contains("No Android app module found", result.Message);
    }
}
