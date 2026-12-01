using System;
using System.Diagnostics;
using System.IO;
using CrispShot.Core.Imaging;
using CrispShot.Platform;

namespace CrispShot.SelfTest.Foundation;

internal sealed class ClipboardSelfTest : ISelfTest
{
    public string Name => "Foundation.Clipboard";

    public void Run(SelfTestContext ctx)
    {
        var pattern = TestImages.Pattern(1920, 1080);
        var sw = Stopwatch.StartNew();
        ClipboardService.SetImage(pattern);
        long ms = sw.ElapsedMilliseconds;
        ctx.Note("SetImage for 1920x1080 took " + ms + " ms (target: under 100 ms on a typical laptop): " + ClipboardService.LastImageTiming + ".");
        // The parts on their own, sequentially, to see where the time goes.
        var part = Stopwatch.StartNew();
        Dib.Encode(pattern);
        long dibMs = part.ElapsedMilliseconds;
        part.Restart();
        ImageCodec.EncodePng(pattern);
        long pngMs = part.ElapsedMilliseconds;
        part.Restart();
        using (var old = ImageCodec.ToBitmap(pattern, System.Drawing.Imaging.PixelFormat.Format32bppRgb)) { }
        long gdiMs = part.ElapsedMilliseconds;
        ctx.Note($"Alone: DIB {dibMs} ms, PNG encode {pngMs} ms, GDI+ bitmap conversion (the previous path) {gdiMs} ms.");
        ClipboardService.SetImage(pattern);
        ctx.Note("Second SetImage (warm): " + ClipboardService.LastImageTiming + ".");
        ctx.Check(ms < 1000, "copying a 1080p image takes under a second even on a CI runner");

        var back = ClipboardService.GetImage();
        ctx.Require(back != null, "the clipboard returns an image");
        ctx.Check(ImageOps.ImagesEqual(pattern, back!), "clipboard image round-trips pixel-exact");

        var bitmapOnly = System.Windows.Forms.Clipboard.GetImage();
        ctx.Check(bitmapOnly != null && bitmapOnly.Width == 1920, "a plain bitmap is available for apps that ignore PNG");
        if (bitmapOnly != null)
        {
            using var copy = new System.Drawing.Bitmap(bitmapOnly);
            var fromBitmap = ImageCodec.FromBitmap(copy);
            ImageOps.MakeOpaque(fromBitmap);
            ctx.Check(ImageOps.ImagesEqual(pattern, fromBitmap), "the bitmap format holds the same pixels, the right way up");
            bitmapOnly.Dispose();
        }
        var dibStream = System.Windows.Forms.Clipboard.GetData(System.Windows.Forms.DataFormats.Dib) as MemoryStream;
        ctx.Check(dibStream != null && dibStream.Length == 40 + 1920 * 1080 * 4, "the DIB format is on the clipboard with the expected size");

        ClipboardService.SetText("CrispShot clipboard test \u00E9");
        ctx.Check(ClipboardService.GetText() == "CrispShot clipboard test \u00E9", "text round-trips");

        string file = Path.Combine(ctx.WorkDir, "drop.png");
        ImageCodec.SavePng(TestImages.Pattern(40, 30), file);
        ClipboardService.SetFiles(new[] { file });
        var files = ClipboardService.GetFiles();
        ctx.Check(files.Count == 1 && string.Equals(files[0], file, StringComparison.OrdinalIgnoreCase), "file drop round-trips");
        var fromFile = ClipboardService.GetImage();
        ctx.Check(fromFile != null && fromFile.Width == 40, "an image file on the clipboard is read as an image");
    }
}

internal static class TestImages
{
    /// <summary>Gradients plus a checker, so channel swaps, flips and offsets all show up.</summary>
    public static PixelBuffer Pattern(int width, int height)
    {
        var b = new PixelBuffer(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint r = (uint)(x * 255 / Math.Max(1, width - 1));
                uint g = (uint)(y * 255 / Math.Max(1, height - 1));
                uint bl = ((x / 8 + y / 8) & 1) == 0 ? 40u : 220u;
                b.SetPixel(x, y, 0xFF000000u | r << 16 | g << 8 | bl);
            }
        return b;
    }
}
