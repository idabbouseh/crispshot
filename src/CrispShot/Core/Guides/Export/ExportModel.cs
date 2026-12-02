using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrispShot.Core.Guides;

public enum ExportPageSize { A4, Letter }

public sealed class ExportOptions
{
    /// <summary>Page size for Word and RTF output (the app chooses from the user's region).</summary>
    public ExportPageSize PageSize { get; set; } = ExportPageSize.A4;
}

/// <summary>Writes a document to a stream. Exporters are pure and deterministic: the same guide
/// and images always give the same bytes.</summary>
public interface IGuideExporter
{
    /// <summary>File extension including the dot, for example ".docx".</summary>
    string Extension { get; }

    void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options);
}

/// <summary>A label and its value, for header lines and evidence fields.</summary>
public sealed class ExportField
{
    public ExportField(string label, string value)
    {
        Label = label;
        Value = value;
    }

    public string Label { get; }
    public string Value { get; }
}

/// <summary>One step or note, ready to write.</summary>
public sealed class ExportItem
{
    /// <summary>The step number; 0 for a note.</summary>
    public int Number { get; set; }
    public bool IsNote { get; set; }
    public string StepId { get; set; } = "";

    /// <summary>"1. " followed by the title runs (no prefix for a note).</summary>
    public IReadOnlyList<TextRun> Heading { get; set; } = Array.Empty<TextRun>();

    /// <summary>The heading without bold markers.</summary>
    public string PlainHeading { get; set; } = "";

    /// <summary>One entry per description line; empty lines are dropped.</summary>
    public IReadOnlyList<IReadOnlyList<TextRun>> Description { get; set; } = Array.Empty<IReadOnlyList<TextRun>>();

    public byte[]? Png { get; set; }
    public int PixelWidth { get; set; }
    public int PixelHeight { get; set; }
    public bool HasImage => Png != null && PixelWidth > 0 && PixelHeight > 0;

    /// <summary>Evidence fields (Test evidence mode only): expected, actual, status, comment.</summary>
    public IReadOnlyList<ExportField> Fields { get; set; } = Array.Empty<ExportField>();
}

/// <summary>The guide flattened into what every exporter writes, so all formats show the same
/// content in the same order.</summary>
public sealed class ExportDocument
{
    public string Title { get; set; } = "";
    public GuideMode Mode { get; set; }
    public IReadOnlyList<ExportField> Header { get; set; } = Array.Empty<ExportField>();

    /// <summary>Set in Test evidence mode.</summary>
    public EvidenceSummary? Summary { get; set; }

    public IReadOnlyList<ExportItem> Items { get; set; } = Array.Empty<ExportItem>();

    public const string UntitledGuide = "Untitled guide";

    public static ExportDocument Build(Guide guide, IStepImages images)
    {
        if (guide == null) throw new ArgumentNullException(nameof(guide));
        if (images == null) throw new ArgumentNullException(nameof(images));
        bool evidence = guide.Mode == GuideMode.TestEvidence;
        var header = new List<ExportField>();
        if (evidence)
        {
            AddIf(header, "Test case", guide.TestCase);
            AddIf(header, "Tester", guide.Tester);
            AddIf(header, "Environment", guide.Environment);
        }
        if (guide.Created != default) header.Add(new ExportField("Created", EvidenceSummary.FormatDate(guide.Created)));

        var items = new List<ExportItem>();
        int number = 0;
        foreach (var s in guide.Steps)
        {
            var item = new ExportItem { IsNote = s.IsNote, StepId = s.Id };
            string title = s.Title?.Trim() ?? "";
            var heading = new List<TextRun>();
            if (s.IsNote)
            {
                if (title.Length == 0) title = "Note";
            }
            else
            {
                number++;
                item.Number = number;
                if (title.Length == 0) title = "Step " + number.ToString(CultureInfo.InvariantCulture);
                heading.Add(new TextRun(number.ToString(CultureInfo.InvariantCulture) + ". ", false));
            }
            foreach (var r in StepText.Runs(title))
            {
                if (heading.Count > 0 && heading[heading.Count - 1].Bold == r.Bold)
                    heading[heading.Count - 1] = new TextRun(heading[heading.Count - 1].Text + r.Text, r.Bold);
                else heading.Add(r);
            }
            item.Heading = heading;
            var plain = new StringBuilder();
            foreach (var r in heading) plain.Append(r.Text);
            item.PlainHeading = plain.ToString();
            item.Description = Lines(s.Description);
            if (!s.IsNote)
            {
                var png = images.GetFlattenedPng(s.Id);
                if (png != null && PngInfo.TryGetSize(png, out int w, out int h))
                {
                    item.Png = png;
                    item.PixelWidth = w;
                    item.PixelHeight = h;
                }
                if (evidence)
                {
                    var fields = new List<ExportField>();
                    AddIf(fields, "Expected result", s.Expected);
                    AddIf(fields, "Actual result", s.Actual);
                    fields.Add(new ExportField("Status", EvidenceSummary.Label(s.Status)));
                    AddIf(fields, "Comment", s.Comment);
                    item.Fields = fields;
                }
            }
            items.Add(item);
        }
        return new ExportDocument
        {
            Title = string.IsNullOrWhiteSpace(guide.Title) ? UntitledGuide : guide.Title.Trim(),
            Mode = guide.Mode,
            Header = header,
            Summary = evidence ? EvidenceSummary.From(guide) : null,
            Items = items,
        };
    }

    public static string ModeLabel(GuideMode mode) => mode == GuideMode.TestEvidence ? "Test evidence" : "How-to guide";

    private static IReadOnlyList<IReadOnlyList<TextRun>> Lines(string? text)
    {
        var result = new List<IReadOnlyList<TextRun>>();
        if (string.IsNullOrEmpty(text)) return result;
        foreach (var line in text!.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (line.Trim().Length == 0) continue;
            result.Add(StepText.Runs(line.TrimEnd()));
        }
        return result;
    }

    private static void AddIf(List<ExportField> list, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) list.Add(new ExportField(label, value!.Trim()));
    }
}

/// <summary>Reads the pixel size from a PNG header.</summary>
public static class PngInfo
{
    private static readonly byte[] Signature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    public static bool TryGetSize(byte[]? png, out int width, out int height)
    {
        width = height = 0;
        if (png == null || png.Length < 24) return false;
        for (int i = 0; i < Signature.Length; i++) if (png[i] != Signature[i]) return false;
        if (png[12] != 'I' || png[13] != 'H' || png[14] != 'D' || png[15] != 'R') return false;
        long w = ((long)png[16] << 24) | ((long)png[17] << 16) | ((long)png[18] << 8) | png[19];
        long h = ((long)png[20] << 24) | ((long)png[21] << 16) | ((long)png[22] << 8) | png[23];
        if (w <= 0 || h <= 0 || w > int.MaxValue || h > int.MaxValue) return false;
        width = (int)w;
        height = (int)h;
        return true;
    }
}

/// <summary>Image sizing with exact integer arithmetic. Pixels are taken at 96 DPI, so one
/// pixel is 9525 EMU or 15 twips.</summary>
public static class ImageFit
{
    public const long EmuPerPixel = 9525;
    public const long EmuPerTwip = 635;
    public const long EmuPerInch = 914400;

    /// <summary>The largest size that fits in the box with the image's aspect ratio, never
    /// larger than the image's own size at 96 DPI. Rounded to the nearest unit.</summary>
    public static (long Width, long Height) Fit(int pixelWidth, int pixelHeight, long maxWidth, long maxHeight, long unitsPerPixel = EmuPerPixel)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0) throw new ArgumentOutOfRangeException(nameof(pixelWidth));
        long w = pixelWidth * unitsPerPixel, h = pixelHeight * unitsPerPixel;
        if (w > maxWidth)
        {
            h = RoundDiv(maxWidth * pixelHeight, pixelWidth);
            w = maxWidth;
        }
        if (h > maxHeight)
        {
            w = RoundDiv(maxHeight * pixelWidth, pixelHeight);
            h = maxHeight;
        }
        return (Math.Max(1, w), Math.Max(1, h));
    }

    private static long RoundDiv(long a, long b) => (a + b / 2) / b;
}

/// <summary>Page geometry for Word and RTF, in twips (1/1440 inch), with one-inch margins.</summary>
public readonly struct PageGeometry
{
    public const int Margin = 1440;

    private PageGeometry(int width, int height)
    {
        Width = width;
        Height = height;
    }

    public int Width { get; }
    public int Height { get; }
    public int TextWidth => Width - 2 * Margin;
    public int TextHeight => Height - 2 * Margin;

    public static PageGeometry For(ExportPageSize size) =>
        size == ExportPageSize.Letter ? new PageGeometry(12240, 15840) : new PageGeometry(11906, 16838);
}

/// <summary>Escaping for the XML parts of Office packages and for HTML.</summary>
internal static class OfficeXml
{
    /// <summary>Escapes markup characters and drops characters XML 1.0 does not allow (control
    /// characters and unpaired surrogates), which Word and PowerPoint would reject.</summary>
    public static string Escape(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s!.Length + 16);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '&': sb.Append("&amp;"); continue;
                case '<': sb.Append("&lt;"); continue;
                case '>': sb.Append("&gt;"); continue;
                case '"': sb.Append("&quot;"); continue;
                case '\'': sb.Append("&#39;"); continue;
            }
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                {
                    sb.Append(c).Append(s[i + 1]);
                    i++;
                }
                continue;
            }
            if (char.IsLowSurrogate(c)) continue;
            if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') continue;
            if (c == '\uFFFE' || c == '\uFFFF') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    public const string Declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n";
}
