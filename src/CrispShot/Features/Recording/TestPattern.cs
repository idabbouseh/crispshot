using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;

namespace CrispShot.Features.Recording;

/// <summary>
/// The recording self-tests' test card. Its layout proves orientation and channel order at a
/// glance (and by <see cref="Check"/>): a white marker with a black "TL" in the top-left corner
/// and nothing in the other corners; red, green and blue swatches labelled R, G, B from left to
/// right; a dark bar sliding along a track below them, so frames differ. Every position is a
/// fraction of the size, so a scaled frame still checks out.
/// </summary>
internal static class TestPattern
{
    public const uint BackgroundColor = 0xFF303030;
    public const uint MarkerColor = 0xFFFFFFFF;
    public const uint RedColor = 0xFFFF0000;
    public const uint GreenColor = 0xFF00FF00;
    public const uint BlueColor = 0xFF0000FF;
    public const uint TrackColor = 0xFFC0C0C0;
    public const uint BarColor = 0xFF101010;

    private static readonly Dictionary<char, string[]> Font = new Dictionary<char, string[]>
    {
        ['R'] = new[] { "1110", "1001", "1001", "1110", "1010", "1001", "1001" },
        ['G'] = new[] { "0110", "1001", "1000", "1011", "1001", "1001", "0111" },
        ['B'] = new[] { "1110", "1001", "1001", "1110", "1001", "1001", "1110" },
        ['T'] = new[] { "1111", "0110", "0110", "0110", "0110", "0110", "0110" },
        ['L'] = new[] { "1000", "1000", "1000", "1000", "1000", "1000", "1111" },
    };

    public static RectI Marker(int w, int h) => Frac(w, h, 0.03, 0.04, 0.17, 0.22);
    public static RectI Red(int w, int h) => Frac(w, h, 0.22, 0.30, 0.40, 0.58);
    public static RectI Green(int w, int h) => Frac(w, h, 0.45, 0.30, 0.63, 0.58);
    public static RectI Blue(int w, int h) => Frac(w, h, 0.68, 0.30, 0.86, 0.58);
    public static RectI Track(int w, int h) => Frac(w, h, 0.03, 0.64, 0.97, 0.72);

    /// <summary>Frame <paramref name="frame"/> of the animation (the bar moves 1/40 per frame).</summary>
    public static PixelBuffer Render(int width, int height, int frame)
    {
        var image = new PixelBuffer(width, height);
        image.Fill(BackgroundColor);
        var marker = Marker(width, height);
        image.Fill(marker, MarkerColor);
        Text(image, "TL", new RectI(marker.X, marker.Y + marker.Height / 2, marker.Width, marker.Height / 2), 0xFF000000);
        Swatch(image, Red(width, height), RedColor, 'R');
        Swatch(image, Green(width, height), GreenColor, 'G');
        Swatch(image, Blue(width, height), BlueColor, 'B');
        var track = Track(width, height);
        image.Fill(track, TrackColor);
        int barWidth = Math.Max(2, track.Width / 8);
        int travel = track.Width - barWidth;
        int step = frame % 80;
        int pos = (step < 40 ? step : 80 - step) * travel / 40;
        image.Fill(new RectI(track.X + pos, track.Y, barWidth, track.Height), BarColor);
        return image;
    }

    private static void Swatch(PixelBuffer image, RectI rect, uint color, char label)
    {
        image.Fill(rect, color);
        // The label sits in the bottom third, so the swatch centre stays a clean sample.
        var labelBox = new RectI(rect.X, rect.Y + rect.Height * 2 / 3, rect.Width, rect.Height / 3);
        Text(image, label.ToString(), labelBox, 0xFFFFFFFF);
    }

    private static void Text(PixelBuffer image, string text, RectI box, uint color)
    {
        int cell = Math.Max(1, Math.Min(box.Height * 2 / 3 / 7, box.Width * 2 / 3 / (5 * text.Length)));
        int textWidth = (text.Length * 5 - 1) * cell;
        int x0 = box.X + (box.Width - textWidth) / 2;
        int y0 = box.Y + (box.Height - 7 * cell) / 2;
        for (int i = 0; i < text.Length; i++)
        {
            var rows = Font[text[i]];
            for (int r = 0; r < 7; r++)
                for (int c = 0; c < 4; c++)
                    if (rows[r][c] == '1') image.Fill(new RectI(x0 + (i * 5 + c) * cell, y0 + r * cell, cell, cell), color);
        }
    }

    private static RectI Frac(int w, int h, double l, double t, double r, double b) =>
        RectI.FromLTRB((int)(w * l), (int)(h * t), (int)(w * r), (int)(h * b));

    /// <summary>
    /// Checks a decoded frame: the marker must be in the top-left (not mirrored or flipped) and
    /// each swatch must have its channel dominant. Tolerant of compression and scaling. Returns
    /// null when the frame is right, else what is wrong.
    /// </summary>
    public static string? Check(PixelBuffer frame)
    {
        int w = frame.Width, h = frame.Height;
        var problems = new List<string>();
        // Sample the clean upper part of the marker (the "TL" label fills its lower half). The
        // probes for a flipped or mirrored frame mirror that same sample area, not the marker:
        // mirroring the marker and sampling its upper part would land on the label instead.
        var sample = Inner(Marker(w, h));
        var bottomLeft = Mirror(sample, w, h, flipX: false, flipY: true);
        var topRight = Mirror(sample, w, h, flipX: true, flipY: false);
        var (mr, mg, mb) = Average(frame, sample);
        bool topLeft = mr > 200 && mg > 200 && mb > 200;
        if (!topLeft)
        {
            string where = IsWhite(frame, bottomLeft) ? " (found bottom-left: rows are upside down)"
                : IsWhite(frame, topRight) ? " (found top-right: mirrored)"
                : "";
            problems.Add("top-left marker is not white, average RGB " + mr + "," + mg + "," + mb + where);
        }
        if (IsWhite(frame, bottomLeft)) problems.Add("bottom-left corner is white");
        if (IsWhite(frame, topRight)) problems.Add("top-right corner is white");
        CheckSwatch(frame, Red(w, h), 0, "red", problems);
        CheckSwatch(frame, Green(w, h), 1, "green", problems);
        CheckSwatch(frame, Blue(w, h), 2, "blue", problems);
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    private static void CheckSwatch(PixelBuffer frame, RectI rect, int channel, string name, List<string> problems)
    {
        var (r, g, b) = Average(frame, Inner(rect));
        int[] v = { r, g, b };
        int other = Math.Max(v[(channel + 1) % 3], v[(channel + 2) % 3]);
        if (v[channel] < 150 || other > 100)
            problems.Add(name + " swatch reads as RGB " + r + "," + g + "," + b);
    }

    private static bool IsWhite(PixelBuffer frame, RectI sample)
    {
        var (r, g, b) = Average(frame, sample);
        return r > 200 && g > 200 && b > 200;
    }

    // The upper middle of a box, away from edges (chroma bleed) and from the label.
    private static RectI Inner(RectI r)
    {
        int dx = r.Width / 4, dy = r.Height / 8;
        return new RectI(r.X + dx, r.Y + dy, Math.Max(1, r.Width - 2 * dx), Math.Max(1, r.Height / 2 - 2 * dy));
    }

    private static RectI Mirror(RectI r, int w, int h, bool flipX, bool flipY) =>
        new RectI(flipX ? w - r.Right : r.X, flipY ? h - r.Bottom : r.Y, r.Width, r.Height);

    private static (int R, int G, int B) Average(PixelBuffer frame, RectI rect)
    {
        rect = rect.Intersect(frame.Bounds);
        if (rect.IsEmpty) return (0, 0, 0);
        long r = 0, g = 0, b = 0;
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            for (int x = rect.X; x < rect.Right; x++)
            {
                uint p = frame.GetPixel(x, y);
                r += p >> 16 & 0xFF;
                g += p >> 8 & 0xFF;
                b += p & 0xFF;
            }
        }
        long n = rect.Area;
        return ((int)(r / n), (int)(g / n), (int)(b / n));
    }
}
