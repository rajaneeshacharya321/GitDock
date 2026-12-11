using SkiaSharp;

namespace GitDock.Core;

/// <summary>What applying a logo did. <paramref name="Written"/> counts the PNG files written.</summary>
public sealed record IconResult(bool Ok, string Message, int Written = 0, string? Note = null);

/// <summary>
/// Turns one logo image into the launcher icons of an Android app (ps:912-940, 1199-1217): ic_launcher and
/// ic_launcher_round at every density the app already has, as PNG. Without crop the whole logo fits inside
/// the square (transparent edges); with crop the square is filled and the long side is cut.
/// </summary>
public static class LogoIcons
{
    /// <summary>Density folder and icon size in pixels, smallest first.</summary>
    public static readonly IReadOnlyList<(string Folder, int Px)> Densities =
    [
        ("mipmap-mdpi", 48), ("mipmap-hdpi", 72), ("mipmap-xhdpi", 96), ("mipmap-xxhdpi", 144), ("mipmap-xxxhdpi", 192),
    ];

    private static readonly string[] IconNames = ["ic_launcher", "ic_launcher_round"];

    public const string UnreadableHint = "Use PNG, JPG, BMP, GIF, WebP or ICO; convert SVG or TIFF first.";

    /// <summary>Reads an image file. Returns null (and a message) when it is missing or not a picture Skia can decode.</summary>
    public static SKBitmap? Read(string path, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            error = "The logo file was not found: " + path;
            return null;
        }
        try
        {
            var bitmap = SKBitmap.Decode(File.ReadAllBytes(path));
            if (bitmap is not null && bitmap.Width > 0 && bitmap.Height > 0) return bitmap;
            bitmap?.Dispose();
            error = "Can't read that image. " + UnreadableHint;
        }
        catch (ArgumentNullException)
        {
            // SkiaSharp 3 throws (parameter 'codec') instead of returning null when the bytes are not a picture.
            error = "Can't read that image. " + UnreadableHint;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = "Can't read that image (" + e.Message + "). " + UnreadableHint;
        }
        return null;
    }

    /// <summary>Where the picture goes in a square of <paramref name="px"/>: size and offset, centred, rounded like the old app.</summary>
    public static (int Left, int Top, int Width, int Height) Fit(int imageWidth, int imageHeight, int px, bool crop)
    {
        double sx = px / (double)imageWidth, sy = px / (double)imageHeight;
        var k = crop ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var w = (int)Math.Round(imageWidth * k);
        var h = (int)Math.Round(imageHeight * k);
        return ((int)Math.Round((px - w) / 2.0), (int)Math.Round((px - h) / 2.0), w, h);
    }

    /// <summary>The logo as a square PNG of <paramref name="px"/> pixels on a transparent background.</summary>
    public static byte[] Render(SKBitmap logo, int px, bool crop)
    {
        var (left, top, w, h) = Fit(logo.Width, logo.Height, px, crop);
        using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        using var source = SKImage.FromBitmap(logo);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(source, new SKRect(left, top, left + w, top + h),
            new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Replaces the launcher icons of the Android app in <paramref name="project"/> with <paramref name="logoPath"/>.
    /// An empty path does nothing. The picture is read first, so a bad file changes nothing.
    /// </summary>
    public static IconResult Apply(string project, string logoPath, bool crop)
    {
        if (string.IsNullOrWhiteSpace(logoPath)) return new(false, "No logo given.");
        var main = AndroidApp.FindMain(project);
        if (main is null) return new(false, "No Android app module found - app name / logo skipped.");

        using var logo = Read(logoPath, out var error);
        if (logo is null) return new(false, error);

        var res = Path.Combine(main, "res");
        var written = 0;
        foreach (var (folder, px) in Densities)
        {
            var dir = Path.Combine(res, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var name in IconNames)
            {
                var png = Path.Combine(dir, name + ".png");
                var webp = Path.Combine(dir, name + ".webp");
                if (!File.Exists(png) && !File.Exists(webp)) continue;
                File.Delete(webp); // an old .webp would clash with the new .png (same resource name)
                File.WriteAllBytes(png, Render(logo, px, crop));
                written++;
            }
        }
        if (written == 0)
        {
            var dir = Path.Combine(res, "mipmap-xxxhdpi");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "ic_launcher.png"), Render(logo, 192, crop));
            written = 1;
        }

        var adaptive = File.Exists(Path.Combine(res, "mipmap-anydpi-v26", "ic_launcher.xml"));
        return new(true, "Logo applied to the app icon.", written,
            adaptive ? "This app also has an adaptive icon (mipmap-anydpi-v26) which Android prefers over the PNG icon." : null);
    }
}
