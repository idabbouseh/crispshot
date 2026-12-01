using System;
using System.Linq;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Annotations;

public class EffectsAndSerializerTests
{
    private static PixelBuffer Checker(int w, int h, int cell = 1)
    {
        var b = new PixelBuffer(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                b.SetPixel(x, y, ((x / cell + y / cell) & 1) == 0 ? 0xFFFFFFFFu : 0xFF000000u);
        return b;
    }

    [Fact]
    public void PixelateAveragesBlocksAndLeavesOutsideAlone()
    {
        var img = Checker(40, 40);
        var original = img.Clone();
        var patch = PixelEffects.Pixelate(img, new RectI(4, 4, 20, 10), 8)!;
        Assert.Equal(3, patch.Pixels.Width);  // 20 / 8 rounded up
        Assert.Equal(2, patch.Pixels.Height);
        Assert.Equal(new RectI(4, 4, 24, 16), patch.Target);
        Assert.Equal(new RectI(4, 4, 20, 10), patch.Area);
        Assert.False(patch.Smooth);
        // A full 8x8 block of a 1 px checker averages to mid grey (127.5 rounds to 128).
        uint grey = patch.Pixels.GetPixel(0, 0);
        Assert.InRange((int)(grey & 0xFF), 127, 128);
        Assert.Equal(0xFFu, grey >> 24);
        PixelEffects.Apply(img, patch);
        Assert.Equal(original.GetPixel(3, 3), img.GetPixel(3, 3));
        Assert.Equal(original.GetPixel(24, 4), img.GetPixel(24, 4));
        Assert.Equal(original.GetPixel(4, 14), img.GetPixel(4, 14));
        Assert.Equal(patch.Pixels.GetPixel(0, 0), img.GetPixel(4, 4));
        Assert.Equal(patch.Pixels.GetPixel(0, 0), img.GetPixel(11, 11));
        Assert.Equal(patch.Pixels.GetPixel(1, 0), img.GetPixel(12, 4));
        Assert.Equal(patch.Pixels.GetPixel(2, 1), img.GetPixel(23, 13));
        int changedOutside = 0;
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++)
                if (!new RectI(4, 4, 20, 10).Contains(x, y) && img.GetPixel(x, y) != original.GetPixel(x, y)) changedOutside++;
        Assert.Equal(0, changedOutside);
    }

    [Fact]
    public void PixelateOutsideImageIsNull()
    {
        Assert.Null(PixelEffects.Pixelate(Checker(10, 10), new RectI(20, 20, 5, 5), 4));
        var clipped = PixelEffects.Pixelate(Checker(10, 10), new RectI(-5, -5, 10, 10), 4)!;
        Assert.Equal(new RectI(0, 0, 5, 5), clipped.Area);
    }

    [Fact]
    public void BlurDestroysDetailAndKeepsAverage()
    {
        var img = Checker(60, 60);
        var patch = PixelEffects.Blur(img, new RectI(10, 10, 40, 40), 4)!;
        Assert.Equal(new RectI(10, 10, 40, 40), patch.Area);
        Assert.Equal(patch.Area, patch.Target);
        Assert.Equal(40, patch.Pixels.Width);
        Assert.False(patch.Smooth);
        int min = 255, max = 0;
        for (int y = 0; y < 40; y++)
            for (int x = 0; x < 40; x++)
            {
                int v = (int)(patch.Pixels.GetPixel(x, y) & 0xFF);
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        Assert.True(max - min <= 12, "checker detail survived the blur: " + min + ".." + max);
        Assert.InRange(min, 115, 140);
    }

    [Fact]
    public void BlurOfUniformImageIsUnchanged()
    {
        var img = new PixelBuffer(30, 30);
        img.Fill(0xFF336699);
        var patch = PixelEffects.Blur(img, new RectI(0, 0, 30, 30), 5)!;
        Assert.All(Enumerable.Range(0, 30 * 30), i => Assert.Equal(0xFF336699u, patch.Pixels.GetPixel(i % 30, i / 30)));
    }

    [Fact]
    public void LargeAreasAreComputedAtReducedResolution()
    {
        var img = new PixelBuffer(2000, 3000);
        img.Fill(0xFF808080);
        var area = new RectI(0, 0, 2000, 3000);
        Assert.Equal(2, PixelEffects.ScaleFor(area.Area));
        var blur = PixelEffects.Blur(img, area, 8)!;
        Assert.True(blur.Smooth);
        Assert.True((long)blur.Pixels.Width * blur.Pixels.Height <= PixelEffects.MaxPatchPixels);
        Assert.True(blur.Target.Width >= 2000 && blur.Target.Height >= 3000);
        var hl = PixelEffects.Multiply(img, area, AnnotationMetrics.Yellow)!;
        Assert.True((long)hl.Pixels.Width * hl.Pixels.Height <= PixelEffects.MaxPatchPixels);
        var px = PixelEffects.Pixelate(img, area, 2)!;
        Assert.True((long)px.Pixels.Width * px.Pixels.Height <= PixelEffects.MaxPatchPixels);
        Assert.True(px.Target.Width >= 2000);
    }

    [Fact]
    public void MultiplyKeepsBlackAndTintsWhite()
    {
        var img = new PixelBuffer(4, 1);
        img.SetPixel(0, 0, 0xFFFFFFFF);
        img.SetPixel(1, 0, 0xFF000000);
        img.SetPixel(2, 0, 0xFF808080);
        img.SetPixel(3, 0, 0xFFFFFFFF);
        var patch = PixelEffects.Multiply(img, new RectI(0, 0, 3, 1), 0xFFFFC53D)!;
        Assert.Equal(0xFFFFC53Du, patch.Pixels.GetPixel(0, 0));
        Assert.Equal(0xFF000000u, patch.Pixels.GetPixel(1, 0));
        Assert.Equal(0xFF80631Fu, patch.Pixels.GetPixel(2, 0));
        PixelEffects.Apply(img, patch);
        Assert.Equal(0xFFFFFFFFu, img.GetPixel(3, 0));
        Assert.Equal(0xFFFFC53Du, img.GetPixel(0, 0));
    }

    [Fact]
    public void SolidFillCoversExactlyTheArea()
    {
        var img = Checker(10, 10);
        var patch = PixelEffects.SolidFill(img.Size, new RectI(2, 3, 4, 5), 0xFF1B1B1B)!;
        PixelEffects.Apply(img, patch);
        Assert.Equal(0xFF1B1B1Bu, img.GetPixel(2, 3));
        Assert.Equal(0xFF1B1B1Bu, img.GetPixel(5, 7));
        Assert.NotEqual(0xFF1B1B1Bu, img.GetPixel(6, 7));
        Assert.NotEqual(0xFF1B1B1Bu, img.GetPixel(2, 8));
    }

    [Fact]
    public void SerializerRoundTripsEveryKind()
    {
        var doc = new AnnotationDocument(new SizeI(800, 600));
        var stack = new CommandStack(doc);
        var pen = new PenAnnotation { Color = AnnotationMetrics.Green, Size = 2 };
        pen.AddPoint(new PointD(1.5, 2.5));
        pen.AddPoint(new PointD(30, 40));
        var items = new Annotation[]
        {
            new ArrowAnnotation { Start = new PointD(10, 20), End = new PointD(300.25, 200), Shadow = true },
            new LineAnnotation { Start = new PointD(1, 2), End = new PointD(3, 4), Color = AnnotationMetrics.Blue },
            new RectangleAnnotation { Rect = new RectD(5, 6, 70, 80), Filled = true, Size = 3 },
            new EllipseAnnotation { Rect = new RectD(15, 16, 70, 80) },
            new TextAnnotation { Position = new PointD(40, 50), Text = "Click \"Save\"\nthen wait", FontSize = 32, Filled = true },
            new StepAnnotation { Center = new PointD(60, 60), Size = 0 },
            new HighlightAnnotation { Rect = new RectD(100, 100, 200, 20) },
            pen,
            new RedactAnnotation { Rect = new RectD(400, 300, 100, 50), Mode = RedactMode.Blur },
            new StepAnnotation { Center = new PointD(90, 60) },
        };
        foreach (var a in items) stack.Execute(new AddCommand(a));
        stack.Execute(new CropCommand(new RectI(0, 0, 500, 400)));

        var copy = AnnotationSerializer.FromJson(AnnotationSerializer.ToJson(doc));
        Assert.Equal(doc.ImageSize, copy.ImageSize);
        Assert.Equal(doc.Crop, copy.Crop);
        Assert.Equal(doc.Items.Select(i => i.Kind), copy.Items.Select(i => i.Kind));
        Assert.Equal(AnnotationSerializer.ToJson(doc), AnnotationSerializer.ToJson(copy));
        var text = copy.Items.OfType<TextAnnotation>().Single();
        Assert.Equal("Click \"Save\"\nthen wait", text.Text);
        Assert.Equal(32, text.FontSize);
        Assert.True(text.Filled);
        Assert.Equal(RedactMode.Blur, copy.Items.OfType<RedactAnnotation>().Single().Mode);
        Assert.Equal(new[] { 1, 2 }, copy.Items.OfType<StepAnnotation>().Select(s => s.Number));
        Assert.Equal(AnnotationMetrics.Green, copy.Items.OfType<PenAnnotation>().Single().Color);
        Assert.Equal(new PointD(1.5, 2.5), copy.Items.OfType<PenAnnotation>().Single().Points[0]);
    }

    [Fact]
    public void SerializerSkipsUnknownKindsAndRejectsGarbage()
    {
        var doc = AnnotationSerializer.FromJson("{\"width\":10,\"height\":10,\"annotations\":[{\"kind\":\"Sparkles\"},{\"kind\":\"Step\",\"center\":[1,2]}]}");
        Assert.Single(doc.Items);
        Assert.Throws<FormatException>(() => AnnotationSerializer.FromJson("[1,2]"));
        Assert.Throws<FormatException>(() => AnnotationSerializer.FromJson("{\"width\":0,\"height\":10}"));
    }
}
