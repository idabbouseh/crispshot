using System.IO;
using System.Windows.Media.Imaging;
using CrispShot.Core.Imaging;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

internal sealed class CodecSelfTest : ISelfTest
{
    public string Name => "Foundation.ImageCodec";

    public void Run(SelfTestContext ctx)
    {
        var image = TestImages.Pattern(97, 61);

        string png = Path.Combine(ctx.WorkDir, "a.png");
        ImageCodec.SavePng(image, png);
        ctx.Check(ImageOps.ImagesEqual(image, ImageCodec.Load(png)), "PNG round-trips pixel-exact");

        string jpg = Path.Combine(ctx.WorkDir, "a.jpg");
        ImageCodec.SaveJpeg(image, jpg, 95);
        var fromJpg = ImageCodec.Load(jpg);
        ctx.Check(fromJpg.Size == image.Size && ImageOps.CountDifferentPixels(image, fromJpg, 40) < image.Width * image.Height / 20,
            "JPEG round-trips with small error");

        string bmp = Path.Combine(ctx.WorkDir, "a.bmp");
        Encode(new BmpBitmapEncoder(), image, bmp);
        ctx.Check(ImageOps.ImagesEqual(image, ImageCodec.Load(bmp)), "BMP loads pixel-exact");

        string gif = Path.Combine(ctx.WorkDir, "a.gif");
        var encoder = new GifBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(ImageCodec.ToBitmapSource(image)));
        encoder.Frames.Add(BitmapFrame.Create(ImageCodec.ToBitmapSource(TestImages.Pattern(97, 61))));
        using (var fs = File.Create(gif)) encoder.Save(fs);
        ctx.Check(ImageCodec.Load(gif).Size == image.Size, "GIF loads its first frame");

        using var bitmap = ImageCodec.ToBitmap(image);
        ctx.Check(ImageOps.ImagesEqual(image, ImageCodec.FromBitmap(bitmap)), "System.Drawing conversion round-trips");
        ctx.Check(ImageOps.ImagesEqual(image, ImageCodec.FromBitmapSource(ImageCodec.ToBitmapSource(image))), "WPF conversion round-trips");
    }

    private static void Encode(BitmapEncoder encoder, PixelBuffer image, string path)
    {
        encoder.Frames.Add(BitmapFrame.Create(ImageCodec.ToBitmapSource(image)));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
