using System;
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
        // WPF's JPEG encoder always subsamples chroma (4:2:0), so the pattern's sharp blue-only edges
        // blur over two pixels by design. Judge brightness per pixel and colour on average instead:
        // that still catches swapped channels, a colour shift or a corrupted image.
        ctx.Require(fromJpg.Size == image.Size, "JPEG keeps the image size");
        JpegError(image, fromJpg, out int lumaOff, out double worstChannelBias);
        ctx.Note($"JPEG: {lumaOff} of {image.Width * image.Height} pixels differ in brightness by more than 12; worst mean channel shift {worstChannelBias:0.00}.");
        ctx.Check(lumaOff < image.Width * image.Height / 100 && worstChannelBias < 4, "JPEG round-trips with small error");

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

    private static void JpegError(PixelBuffer expected, PixelBuffer actual, out int lumaOff, out double worstChannelBias)
    {
        lumaOff = 0;
        var bias = new double[3];
        for (int y = 0; y < expected.Height; y++)
            for (int x = 0; x < expected.Width; x++)
            {
                uint e = expected.GetPixel(x, y), a = actual.GetPixel(x, y);
                if (Math.Abs(Luma(e) - Luma(a)) > 12) lumaOff++;
                for (int c = 0; c < 3; c++)
                    bias[c] += (int)((a >> (8 * c)) & 0xFF) - (int)((e >> (8 * c)) & 0xFF);
            }
        int n = expected.Width * expected.Height;
        worstChannelBias = Math.Max(Math.Abs(bias[0]), Math.Max(Math.Abs(bias[1]), Math.Abs(bias[2]))) / n;
    }

    private static double Luma(uint argb)
        => 0.299 * ((argb >> 16) & 0xFF) + 0.587 * ((argb >> 8) & 0xFF) + 0.114 * (argb & 0xFF);

    private static void Encode(BitmapEncoder encoder, PixelBuffer image, string path)
    {
        encoder.Frames.Add(BitmapFrame.Create(ImageCodec.ToBitmapSource(image)));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
