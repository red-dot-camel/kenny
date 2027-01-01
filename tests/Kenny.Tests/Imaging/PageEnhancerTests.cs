using ImageMagick;
using ImageMagick.Drawing;
using Kenny.Core.Configuration;
using Kenny.Core.Imaging;
using Kenny.FakeScanner;
using Microsoft.Extensions.Options;

namespace Kenny.Tests.Imaging;

[Extended("ImageMagick deskew and blank detection on large synthetic pages; the Essential pipeline test exercises the enhancer once")]
public sealed class PageEnhancerTests : IDisposable
{
    readonly TempFolder _temp = new();
    readonly PageEnhancer _enhancer = new(Options.Create(new KennyOptions()));

    string Write(string name, Action<MagickImage>? change = null, byte[]? data = null)
    {
        var path = Path.Combine(_temp.Path, name);
        using var image = new MagickImage(data ?? FakePages.Jpeg(1, 300, "RGB24"));
        change?.Invoke(image);
        image.Write(path, MagickFormat.Jpeg);
        return path;
    }

    EnhancedPage Enhance(string source) => _enhancer.Enhance(source, Path.Combine(_temp.Path, "out-" + Path.GetFileName(source)), 1);

    [Fact]
    public void Straight_text_page_is_neither_deskewed_nor_blank()
    {
        var page = Enhance(Write("straight.jpg"));

        Assert.False(page.Deskewed);
        Assert.False(page.Blank);
        Assert.True(page.DarkShare > 0.005, $"dark share {page.DarkShare}");
    }

    [Fact]
    public void Skewed_page_is_straightened()
    {
        var source = Write("skewed.jpg", image =>
        {
            var (w, h) = (image.Width, image.Height);
            image.BackgroundColor = MagickColors.White;
            image.Rotate(3);
            image.Crop(new MagickGeometry(w, h), Gravity.Center);
            image.ResetPage();
        });

        var page = Enhance(source);

        Assert.True(page.Deskewed);
        Assert.InRange(Math.Abs(page.SkewAngle), 2, 4);
        using var output = new MagickImage(Path.Combine(_temp.Path, "out-skewed.jpg"));
        Assert.Equal(2480u, output.Width);
        Assert.Equal(300, output.Density.X);
    }

    [Fact]
    public void Empty_page_with_scanner_noise_is_blank()
    {
        var source = Write("blank.jpg", image =>
        {
            image.Draw(new Drawables().FillColor(MagickColors.White).Rectangle(0, 0, image.Width, image.Height));
            image.AddNoise(NoiseType.Gaussian, 0.3);
        });

        Assert.True(Enhance(source).Blank);
    }

    [Fact]
    public void Page_keeps_its_scanned_size()
    {
        Enhance(Write("letter.jpg"));

        using var output = new MagickImage(Path.Combine(_temp.Path, "out-letter.jpg"));
        Assert.Equal((2480u, 3508u), (output.Width, output.Height));
    }

    [Fact]
    public void Page_with_jpeg_dnl_height_is_decoded_and_enhanced()
    {
        var jpeg = FakePages.Jpeg(1, 300, "RGB24");
        var frame = FindMarker(jpeg, 0xc0);
        var height = frame + 5;
        jpeg[height] = 0;
        jpeg[height + 1] = 0;
        var dnl = (byte[])[0xff, 0xdc, 0x00, 0x04, 0x0d, 0xb4];
        var hpJpeg = jpeg[..^2].Concat(dnl).Concat(jpeg[^2..]).ToArray();
        var source = Path.Combine(_temp.Path, "hp.jpg");
        File.WriteAllBytes(source, hpJpeg);

        Enhance(source);

        using var output = new MagickImage(Path.Combine(_temp.Path, "out-hp.jpg"));
        Assert.Equal((2480u, 3508u), (output.Width, output.Height));
    }

    static int FindMarker(byte[] data, byte marker)
    {
        for (var i = 2; i < data.Length - 1; i++)
        {
            if (data[i] == 0xff && data[i + 1] == marker)
                return i;
        }
        throw new InvalidOperationException("JPEG marker not found.");
    }

    public void Dispose() => _temp.Dispose();
}
