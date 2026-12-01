using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace CrispShot.Core.Ocr;

/// <summary>One recognised word and its box in image pixels.</summary>
public sealed class OcrWordBox
{
    public OcrWordBox(string text, double x, double y, double width, double height)
    {
        Text = text ?? "";
        X = x;
        Y = y;
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
    }

    public string Text { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public double Right => X + Width;
    public double Bottom => Y + Height;
}

/// <summary>One recognised line: its words in reading order (and the engine's line text, used
/// when it reports no words).</summary>
public sealed class OcrLineBox
{
    public OcrLineBox(IEnumerable<OcrWordBox> words, string text = "")
    {
        Words = (words ?? Enumerable.Empty<OcrWordBox>()).Where(w => w.Text.Length > 0).ToList();
        Text = text ?? "";
    }

    public IReadOnlyList<OcrWordBox> Words { get; }
    public string Text { get; }
}

/// <summary>Turns recognised lines into plain text with sensible line breaks (PLAN 5.8).</summary>
public static class OcrTextAssembler
{
    private sealed class Line
    {
        public Line(string text, double left, double top, double right, double bottom, int order)
        {
            Text = text;
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
            Order = order;
        }

        public string Text { get; }
        public double Left { get; }
        public double Top { get; }
        public double Right { get; }
        public double Bottom { get; }
        public int Order { get; }
        public double Height => Bottom - Top;
        public double Centre => (Top + Bottom) / 2;
    }

    /// <summary>
    /// Lines on the same visual row (a table, a label and its value) are joined left to right,
    /// with a tab across a wide gap and a space otherwise. Rows are separated by a line break, and
    /// by an empty line where the vertical gap shows a new paragraph. Words are joined with spaces,
    /// except between Chinese or Japanese characters.
    /// </summary>
    public static string Assemble(IEnumerable<OcrLineBox> lines)
    {
        if (lines == null) throw new ArgumentNullException(nameof(lines));
        var items = new List<Line>();
        int order = 0;
        foreach (var l in lines)
        {
            string text = JoinWords(l.Words.Select(w => w.Text), l.Text);
            if (text.Length == 0) continue;
            if (l.Words.Count == 0)
            {
                // No geometry: keep the engine's order below everything placed so far.
                double y = items.Count == 0 ? 0 : items.Max(i => i.Bottom) + 1;
                items.Add(new Line(text, 0, y, 0, y + 1, order++));
                continue;
            }
            items.Add(new Line(text, l.Words.Min(w => w.X), l.Words.Min(w => w.Y), l.Words.Max(w => w.Right), l.Words.Max(w => w.Bottom), order++));
        }
        if (items.Count == 0) return "";

        var rows = new List<List<Line>>();
        foreach (var line in items.OrderBy(i => i.Centre).ThenBy(i => i.Order))
        {
            var row = rows.Count > 0 ? rows[rows.Count - 1] : null;
            if (row != null && SameRow(row, line)) row.Add(line);
            else rows.Add(new List<Line> { line });
        }

        double typical = Median(items.Select(i => i.Height).Where(h => h > 0)) ?? 1;
        var sb = new StringBuilder();
        double previousBottom = double.NaN;
        foreach (var row in rows)
        {
            double top = row.Min(l => l.Top);
            if (!double.IsNaN(previousBottom))
            {
                sb.Append('\n');
                if (top - previousBottom > typical * 0.9) sb.Append('\n');
            }
            var ordered = row.OrderBy(l => l.Left).ThenBy(l => l.Order).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (i > 0)
                {
                    double gap = ordered[i].Left - ordered[i - 1].Right;
                    sb.Append(gap > typical * 2 ? '\t' : ' ');
                }
                sb.Append(ordered[i].Text);
            }
            previousBottom = row.Max(l => l.Bottom);
        }
        return sb.ToString();
    }

    /// <summary>Joins words with spaces, leaving the space out between two CJK characters.</summary>
    public static string JoinWords(IEnumerable<string> words, string fallback = "")
    {
        var sb = new StringBuilder();
        foreach (var raw in words)
        {
            string w = raw?.Trim() ?? "";
            if (w.Length == 0) continue;
            if (sb.Length > 0 && !(IsCjk(sb[sb.Length - 1]) && IsCjk(w[0]))) sb.Append(' ');
            sb.Append(w);
        }
        return sb.Length > 0 ? sb.ToString() : (fallback ?? "").Trim();
    }

    public static bool IsCjk(char c) =>
        (c >= '　' && c <= 'ヿ') ||   // CJK punctuation, Hiragana, Katakana
        (c >= '㐀' && c <= '䶿') ||   // CJK extension A
        (c >= '一' && c <= '鿿') ||   // CJK unified ideographs
        (c >= '豈' && c <= '﫿') ||   // CJK compatibility ideographs
        (c >= '＀' && c <= '￯');     // Full-width forms

    private static bool SameRow(List<Line> row, Line line)
    {
        double top = row.Min(l => l.Top), bottom = row.Max(l => l.Bottom);
        double overlap = Math.Min(bottom, line.Bottom) - Math.Max(top, line.Top);
        double smaller = Math.Min(bottom - top, line.Height);
        // Also the line must not overlap a line already in the row horizontally (that would be a
        // second line of the same column, set tightly).
        bool sideBySide = row.All(l => line.Left >= l.Right || line.Right <= l.Left);
        return smaller > 0 && overlap >= smaller * 0.5 && sideBySide;
    }

    private static double? Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        if (sorted.Count == 0) return null;
        return sorted[sorted.Count / 2];
    }
}

/// <summary>Helpers for comparing recognised text with what was expected (self-tests).</summary>
public static class OcrTextComparison
{
    /// <summary>Lower case, letters and digits only.</summary>
    public static string Normalize(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text ?? "")
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>1 minus the edit distance over the longer length of the normalised texts.</summary>
    public static double Similarity(string a, string b)
    {
        string x = Normalize(a), y = Normalize(b);
        if (x.Length == 0 && y.Length == 0) return 1;
        var prev = new int[y.Length + 1];
        var cur = new int[y.Length + 1];
        for (int j = 0; j <= y.Length; j++) prev[j] = j;
        for (int i = 1; i <= x.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= y.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (x[i - 1] == y[j - 1] ? 0 : 1));
            var t = prev;
            prev = cur;
            cur = t;
        }
        return 1 - prev[y.Length] / (double)Math.Max(x.Length, y.Length);
    }
}

/// <summary>Image size decisions before recognition.</summary>
public static class OcrScaling
{
    /// <summary>
    /// The factor to scale a <paramref name="width"/> × <paramref name="height"/> image by: 2 to
    /// enlarge small text when <paramref name="upscale"/> is on and the result still fits within
    /// <paramref name="maxDimension"/> (the engine's limit, 0 = unknown); below 1 when the image is
    /// larger than the limit; otherwise 1.
    /// </summary>
    public static double ChooseScale(int width, int height, bool upscale, int maxDimension)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        int largest = Math.Max(width, height);
        if (maxDimension > 0 && largest > maxDimension) return maxDimension / (double)largest;
        if (upscale && (maxDimension <= 0 || largest * 2 <= maxDimension)) return 2;
        return 1;
    }
}
