using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrispShot.Core.Guides;

/// <summary>One self-contained HTML file: inline CSS, base64 images, prints one step per block.</summary>
public sealed class HtmlExporter : IGuideExporter
{
    public string Extension => ".html";

    public void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        var bytes = new UTF8Encoding(false).GetBytes(ToHtml(guide, flattened));
        output.Write(bytes, 0, bytes.Length);
    }

    public static string ToHtml(Guide guide, IStepImages flattened)
    {
        var doc = ExportDocument.Build(guide, flattened);
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
          .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<meta name=\"generator\" content=\"CrispShot\">\n")
          .Append("<title>").Append(Esc(doc.Title)).Append("</title>\n<style>\n").Append(Css).Append("</style>\n</head>\n<body>\n<main>\n")
          .Append("<header>\n<h1>").Append(Esc(doc.Title)).Append("</h1>\n<p class=\"mode\">").Append(Esc(ExportDocument.ModeLabel(doc.Mode))).Append("</p>\n");
        foreach (var f in doc.Header) Field(sb, f);
        sb.Append("</header>\n");
        if (doc.Summary != null)
        {
            sb.Append("<section class=\"summary\">\n<h2>Summary</h2>\n<p>").Append(Esc(doc.Summary.Headline)).Append("</p>\n")
              .Append("<table>\n<thead><tr><th>Step</th><th>Title</th><th>Status</th><th>Time</th></tr></thead>\n<tbody>\n");
            foreach (var r in doc.Summary.Rows)
            {
                sb.Append("<tr><td>").Append(r.Number.ToString(CultureInfo.InvariantCulture)).Append("</td><td>").Append(Esc(r.Title))
                  .Append("</td><td class=\"status-").Append(r.Status.ToString().ToLowerInvariant()).Append("\">").Append(Esc(r.StatusLabel))
                  .Append("</td><td>").Append(Esc(r.TimeLabel)).Append("</td></tr>\n");
            }
            sb.Append("</tbody>\n</table>\n</section>\n");
        }
        foreach (var item in doc.Items)
        {
            sb.Append("<section class=\"").Append(item.IsNote ? "note" : "step").Append("\">\n<h2>").Append(Runs(item.Heading)).Append("</h2>\n");
            if (item.HasImage)
            {
                sb.Append("<img src=\"data:image/png;base64,").Append(Convert.ToBase64String(item.Png!))
                  .Append("\" width=\"").Append(item.PixelWidth).Append("\" height=\"").Append(item.PixelHeight)
                  .Append("\" alt=\"").Append(Esc(item.PlainHeading)).Append("\">\n");
            }
            foreach (var line in item.Description) sb.Append("<p>").Append(Runs(line)).Append("</p>\n");
            foreach (var f in item.Fields) Field(sb, f);
            sb.Append("</section>\n");
        }
        sb.Append("</main>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static void Field(StringBuilder sb, ExportField f) =>
        sb.Append("<p class=\"field\"><strong>").Append(Esc(f.Label)).Append(":</strong> ").Append(Esc(f.Value).Replace("\n", "<br>")).Append("</p>\n");

    private static string Runs(IEnumerable<TextRun> runs)
    {
        var sb = new StringBuilder();
        foreach (var r in runs)
        {
            if (r.Bold) sb.Append("<strong>").Append(Esc(r.Text)).Append("</strong>");
            else sb.Append(Esc(r.Text));
        }
        return sb.ToString();
    }

    private static string Esc(string s) => OfficeXml.Escape(s).Replace("\r\n", "\n");

    private const string Css =
        "body{margin:0;background:#fff;color:#1b1b1b;font:15px/1.5 \"Segoe UI\",system-ui,sans-serif}\n" +
        "main{max-width:960px;margin:0 auto;padding:24px 16px}\n" +
        "h1{font-size:28px;margin:0 0 4px;color:#1f3864}\n" +
        "h2{font-size:19px;margin:0 0 8px;color:#1f3864}\n" +
        ".mode{color:#595959;margin:0 0 12px}\n" +
        ".field{margin:4px 0}\n" +
        "section{margin:28px 0;break-inside:avoid;page-break-inside:avoid}\n" +
        "section.note{border-left:4px solid #1f3864;padding-left:12px}\n" +
        "img{display:block;max-width:100%;height:auto;border:1px solid #bfbfbf;margin:8px 0}\n" +
        "table{border-collapse:collapse;width:100%}\n" +
        "th,td{border:1px solid #bfbfbf;padding:4px 8px;text-align:left;vertical-align:top}\n" +
        "th{background:#d9e2f3}\n" +
        ".status-pass{color:#1e7b45}.status-fail{color:#b42318}.status-blocked{color:#a15c00}\n" +
        "@media print{main{max-width:none;padding:0}section{margin:16px 0}img{max-height:80vh;width:auto}}\n";
}

/// <summary>Where <see cref="MarkdownExporter"/> writes its files. Paths use forward slashes.</summary>
public interface IExportFolder
{
    void WriteFile(string relativePath, byte[] content);
}

/// <summary>Collects files in memory (for tests and previews).</summary>
public sealed class MemoryExportFolder : IExportFolder
{
    public SortedDictionary<string, byte[]> Files { get; } = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);

    public void WriteFile(string relativePath, byte[] content) => Files[relativePath] = content;
}

/// <summary>Writes into a folder on disk, creating sub-folders as needed.</summary>
public sealed class DirectoryExportFolder : IExportFolder
{
    private readonly string _root;

    public DirectoryExportFolder(string root) => _root = root ?? throw new ArgumentNullException(nameof(root));

    public void WriteFile(string relativePath, byte[] content)
    {
        if (relativePath.IndexOf("..", StringComparison.Ordinal) >= 0 || Path.IsPathRooted(relativePath))
            throw new ArgumentException("The path must stay inside the export folder.", nameof(relativePath));
        string path = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, content);
    }
}

/// <summary><c>guide.md</c> plus <c>images/step-NN.png</c>.</summary>
public sealed class MarkdownExporter
{
    public const string DocumentName = "guide.md";

    public static string ImagePath(int stepNumber) => "images/step-" + stepNumber.ToString("00", CultureInfo.InvariantCulture) + ".png";

    public void Export(Guide guide, IStepImages flattened, IExportFolder folder, ExportOptions options)
    {
        if (folder == null) throw new ArgumentNullException(nameof(folder));
        var doc = ExportDocument.Build(guide, flattened);
        var sb = new StringBuilder();
        sb.Append("# ").Append(Plain(doc.Title)).Append("\n\n*").Append(ExportDocument.ModeLabel(doc.Mode)).Append("*\n\n");
        foreach (var f in doc.Header) Field(sb, f);
        if (doc.Header.Count > 0) sb.Append('\n');
        if (doc.Summary != null)
        {
            sb.Append("## Summary\n\n").Append(Plain(doc.Summary.Headline)).Append("\n\n| Step | Title | Status | Time |\n|---:|---|---|---|\n");
            foreach (var r in doc.Summary.Rows)
            {
                sb.Append("| ").Append(r.Number.ToString(CultureInfo.InvariantCulture)).Append(" | ").Append(Cell(r.Title))
                  .Append(" | ").Append(r.StatusLabel).Append(" | ").Append(r.TimeLabel).Append(" |\n");
            }
            sb.Append('\n');
        }
        foreach (var item in doc.Items)
        {
            sb.Append("## ").Append(Runs(item.Heading)).Append("\n\n");
            if (item.HasImage)
            {
                string path = ImagePath(item.Number);
                folder.WriteFile(path, item.Png!);
                sb.Append("![").Append(Plain(item.PlainHeading)).Append("](").Append(path).Append(")\n\n");
            }
            foreach (var line in item.Description) sb.Append(Runs(line)).Append("\n\n");
            foreach (var f in item.Fields) Field(sb, f);
            if (item.Fields.Count > 0) sb.Append('\n');
        }
        folder.WriteFile(DocumentName, new UTF8Encoding(false).GetBytes(sb.ToString().TrimEnd('\n') + "\n"));
    }

    private static void Field(StringBuilder sb, ExportField f) =>
        sb.Append("**").Append(Plain(f.Label)).Append(":** ").Append(Plain(f.Value).Replace("\n", "  \n")).Append("  \n");

    private static string Runs(IEnumerable<TextRun> runs)
    {
        var sb = new StringBuilder();
        foreach (var r in runs)
        {
            string t = Plain(r.Text);
            if (!r.Bold || t.Trim().Length == 0)
            {
                sb.Append(t);
                continue;
            }
            // Markdown bold cannot start or end with a space, so keep spaces outside the markers.
            string lead = t.Substring(0, t.Length - t.TrimStart().Length), trail = t.Substring(t.TrimEnd().Length);
            sb.Append(lead).Append("**").Append(t.Trim()).Append("**").Append(trail);
        }
        return sb.ToString();
    }

    /// <summary>Escapes characters Markdown would treat as formatting.</summary>
    private static string Plain(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if ("\\`*_{}[]<>#|".IndexOf(c) >= 0) sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Cell(string s) => Plain(s).Replace("\n", " ");
}

/// <summary>Rich text for the clipboard ("Copy for Word or Outlook"), pictures as <c>\pngblip</c>.
/// Text outside ASCII is written as <c>\u</c> escapes, so the output is plain ASCII.</summary>
public sealed class RtfExporter : IGuideExporter
{
    public string Extension => ".rtf";

    public void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        var bytes = Encoding.ASCII.GetBytes(ToRtf(guide, flattened, options));
        output.Write(bytes, 0, bytes.Length);
    }

    public static string ToRtf(Guide guide, IStepImages flattened, ExportOptions? options)
    {
        var doc = ExportDocument.Build(guide, flattened);
        var page = PageGeometry.For((options ?? new ExportOptions()).PageSize);
        var sb = new StringBuilder();
        sb.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl{\f0\fswiss\fcharset0 Calibri;}}")
          .Append(@"{\colortbl;\red31\green56\blue100;\red89\green89\blue89;}")
          .Append(@"\paperw").Append(page.Width).Append(@"\paperh").Append(page.Height)
          .Append(@"\margl1440\margr1440\margt1440\margb1440\f0\fs22").Append("\r\n");
        Para(sb, @"\sb0\sa120\fs52\cf1", new[] { new TextRun(doc.Title, false) });
        Para(sb, @"\sa240\fs28\cf2", new[] { new TextRun(ExportDocument.ModeLabel(doc.Mode), false) });
        foreach (var f in doc.Header) Field(sb, f);
        if (doc.Summary != null)
        {
            Para(sb, @"\sb360\sa120\fs32\b\cf1\keepn", new[] { new TextRun("Summary", false) });
            Para(sb, "", new[] { new TextRun(doc.Summary.Headline, false) });
            int total = page.TextWidth, c0 = total / 10, c2 = total * 3 / 20, c3 = total * 3 / 20;
            var edges = new[] { c0, total - c2 - c3, total - c3, total };
            Row(sb, edges, new[] { "Step", "Title", "Status", "Time" }, true);
            foreach (var r in doc.Summary.Rows)
                Row(sb, edges, new[] { r.Number.ToString(CultureInfo.InvariantCulture), r.Title, r.StatusLabel, r.TimeLabel }, false);
            sb.Append(@"\pard\par").Append("\r\n");
        }
        foreach (var item in doc.Items)
        {
            Para(sb, @"\sb240\sa80\fs26\cf1\keepn", item.Heading);
            if (item.HasImage)
            {
                var (w, h) = ImageFit.Fit(item.PixelWidth, item.PixelHeight, page.TextWidth, page.TextHeight * 7 / 10, 15);
                sb.Append(@"{\pard\sa120{\pict\pngblip\picw").Append(item.PixelWidth).Append(@"\pich").Append(item.PixelHeight)
                  .Append(@"\picwgoal").Append(w).Append(@"\pichgoal").Append(h).Append("\r\n");
                Hex(sb, item.Png!);
                sb.Append(@"}\par}").Append("\r\n");
            }
            foreach (var line in item.Description) Para(sb, "", line);
            foreach (var f in item.Fields) Field(sb, f);
        }
        sb.Append('}');
        return sb.ToString();
    }

    private static void Para(StringBuilder sb, string format, IEnumerable<TextRun> runs)
    {
        sb.Append(@"{\pard").Append(format).Append(' ');
        foreach (var r in runs)
        {
            if (r.Bold) sb.Append(@"{\b ").Append(Esc(r.Text)).Append('}');
            else sb.Append(Esc(r.Text));
        }
        sb.Append(@"\par}").Append("\r\n");
    }

    private static void Field(StringBuilder sb, ExportField f) =>
        Para(sb, "", new[] { new TextRun(f.Label + ": ", true), new TextRun(f.Value, false) });

    private static void Row(StringBuilder sb, int[] edges, string[] cells, bool header)
    {
        sb.Append(@"\trowd\trgaph108");
        if (header) sb.Append(@"\trhdr");
        foreach (int e in edges)
        {
            sb.Append(@"\clbrdrt\brdrs\brdrw10\clbrdrl\brdrs\brdrw10\clbrdrb\brdrs\brdrw10\clbrdrr\brdrs\brdrw10");
            sb.Append(@"\cellx").Append(e);
        }
        sb.Append("\r\n");
        foreach (var c in cells)
        {
            sb.Append(@"\pard\intbl ");
            sb.Append(header ? @"{\b " + Esc(c) + "}" : Esc(c));
            sb.Append(@"\cell ");
        }
        sb.Append(@"\row").Append("\r\n");
    }

    private static void Hex(StringBuilder sb, byte[] data)
    {
        const string Digits = "0123456789abcdef";
        for (int i = 0; i < data.Length; i++)
        {
            sb.Append(Digits[data[i] >> 4]).Append(Digits[data[i] & 15]);
            if (i % 64 == 63) sb.Append("\r\n");
        }
    }

    /// <summary>Escapes RTF control characters; everything outside ASCII becomes <c>\uN?</c>
    /// (N is the signed 16-bit code unit, as RTF requires).</summary>
    internal static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s.Replace("\r\n", "\n"))
        {
            switch (c)
            {
                case '\\': sb.Append(@"\\"); continue;
                case '{': sb.Append(@"\{"); continue;
                case '}': sb.Append(@"\}"); continue;
                case '\n': case '\r': sb.Append(@"\line "); continue;
                case '\t': sb.Append(@"\tab "); continue;
            }
            if (c < 0x20) continue;
            if (c < 0x80) sb.Append(c);
            else sb.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
        }
        return sb.ToString();
    }
}
