using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using CrispShot.Core.Guides;
using Xunit;

namespace CrispShot.Tests.Guides;

public class ExportTests
{
    private static byte[] Run(IGuideExporter exporter, Guide g, IStepImages images, ExportPageSize size = ExportPageSize.A4)
    {
        using var ms = new MemoryStream();
        exporter.Export(g, images, ms, new ExportOptions { PageSize = size });
        return ms.ToArray();
    }

    private static Dictionary<string, byte[]> Unzip(byte[] zip)
    {
        var parts = new Dictionary<string, byte[]>();
        using var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        foreach (var e in z.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            parts[e.FullName] = ms.ToArray();
        }
        return parts;
    }

    private static XmlDocument Parse(byte[] xml)
    {
        var d = new XmlDocument();
        d.LoadXml(Encoding.UTF8.GetString(xml));
        return d;
    }

    /// <summary>Every XML part is well-formed, every part has a content type and every internal
    /// relationship target exists: the checks Office does before anything else.</summary>
    private static Dictionary<string, byte[]> AssertValidPackage(byte[] zip)
    {
        var parts = Unzip(zip);
        Assert.Equal("[Content_Types].xml", Unzip(zip).Keys.First());
        foreach (var p in parts.Where(p => p.Key.EndsWith(".xml") || p.Key.EndsWith(".rels"))) Parse(p.Value);
        var types = Parse(parts["[Content_Types].xml"]);
        var defaults = types.GetElementsByTagName("Default").Cast<XmlElement>().Select(e => e.GetAttribute("Extension")).ToList();
        var overrides = types.GetElementsByTagName("Override").Cast<XmlElement>().Select(e => e.GetAttribute("PartName").TrimStart('/')).ToList();
        foreach (var o in overrides) Assert.True(parts.ContainsKey(o), "override for missing part " + o);
        foreach (var name in parts.Keys.Where(n => n != "[Content_Types].xml"))
            Assert.True(overrides.Contains(name) || defaults.Contains(Path.GetExtension(name).TrimStart('.')), "no content type for " + name);
        foreach (var rels in parts.Where(p => p.Key.EndsWith(".rels")))
        {
            string dir = Path.GetDirectoryName(Path.GetDirectoryName(rels.Key)!)!.Replace('\\', '/');
            foreach (XmlElement r in Parse(rels.Value).GetElementsByTagName("Relationship"))
            {
                string target = r.GetAttribute("Target");
                var segments = new List<string>(dir.Length == 0 ? new string[0] : dir.Split('/'));
                foreach (var seg in target.Split('/'))
                {
                    if (seg == "..") segments.RemoveAt(segments.Count - 1);
                    else segments.Add(seg);
                }
                string resolved = string.Join("/", segments);
                Assert.True(parts.ContainsKey(resolved), rels.Key + " points to missing " + resolved);
            }
        }
        return parts;
    }

    [Fact]
    public void ImageFitUsesExactEmuAndKeepsTheAspect()
    {
        // 1600 x 400 px on A4: text width 9026 twips = 5,731,510 EMU; height follows exactly.
        Assert.Equal((5731510L, 1432878L), DocxExporter.PictureSize(1600, 400, ExportPageSize.A4));
        Assert.Equal(1432878L, (5731510L * 400 + 800) / 1600);
        // Letter: 9360 twips = 5,943,600 EMU.
        Assert.Equal((5943600L, 1485900L), DocxExporter.PictureSize(1600, 400, ExportPageSize.Letter));
        // Small images keep their 96 DPI size.
        Assert.Equal((64L * 9525, 48L * 9525), DocxExporter.PictureSize(64, 48, ExportPageSize.A4));
        // Tall images are limited by 70% of the text height (13958 twips) instead.
        var (w, h) = DocxExporter.PictureSize(300, 9000, ExportPageSize.A4);
        Assert.Equal(13958L * 635 * 70 / 100, h);
        Assert.Equal((h * 300 + 4500) / 9000, w);
        Assert.Equal((10L, 1L), ImageFit.Fit(1000, 1, 10, 100, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageFit.Fit(0, 5, 10, 10));
    }

    [Fact]
    public void PptxPicturesFitTheAreaAndStayCentred()
    {
        var (x, y, w, h) = PptxExporter.PicturePlacement(1600, 400, 0);
        Assert.Equal(PptxExporter.SlideWidth - 2 * 457200, w);
        Assert.Equal((w * 400 + 800) / 1600, h);
        Assert.Equal((PptxExporter.SlideWidth - w) / 2, x);
        var tall = PptxExporter.PicturePlacement(300, 900, 3);
        Assert.Equal((tall.Height * 300 + 450) / 900, tall.Width);
        Assert.True(tall.Y + tall.Height < PptxExporter.SlideHeight);
        Assert.Equal((PptxExporter.SlideWidth - tall.Width) / 2, tall.X);
    }

    [Fact]
    public void PngInfoReadsTheHeader()
    {
        Assert.True(PngInfo.TryGetSize(GuideFixtures.Png(37, 11), out int w, out int h));
        Assert.Equal((37, 11), (w, h));
        Assert.False(PngInfo.TryGetSize(new byte[30], out _, out _));
        Assert.False(PngInfo.TryGetSize(null, out _, out _));
    }

    [Theory]
    [InlineData(GuideMode.HowTo)]
    [InlineData(GuideMode.TestEvidence)]
    public void DocxIsAValidMinimalPackage(GuideMode mode)
    {
        var (g, _, images) = GuideFixtures.Sample(mode);
        var bytes = Run(new DocxExporter(), g, images);
        Assert.Equal(bytes, Run(new DocxExporter(), g, images));
        var parts = AssertValidPackage(bytes);
        Assert.Equal(new[]
        {
            "[Content_Types].xml", "_rels/.rels", "docProps/core.xml", "word/document.xml", "word/_rels/document.xml.rels",
            "word/styles.xml", "word/media/image1.png", "word/media/image2.png", "word/media/image3.png",
        }, parts.Keys);
        string doc = Encoding.UTF8.GetString(parts["word/document.xml"]);
        Assert.Equal(3, Count(doc, "<w:drawing>"));
        Assert.Contains("<w:t xml:space=\"preserve\">Create an invoice &amp; send it &lt;fast&gt;</w:t>", doc);
        Assert.Contains("<w:rPr><w:b/><w:bCs/></w:rPr><w:t xml:space=\"preserve\">New invoice</w:t>", doc);
        Assert.Contains("<w:pgSz w:w=\"11906\" w:h=\"16838\"/>", doc);
        Assert.Contains("cx=\"5731510\" cy=\"1432878\"", doc);
        Assert.Contains("Check the ", doc);
        Assert.DoesNotContain("**", doc);
        Assert.Equal(mode == GuideMode.TestEvidence ? 1 : 0, Count(doc, "<w:tbl>"));
        Assert.Equal(mode == GuideMode.TestEvidence, doc.Contains("Expected result: "));
        Assert.Equal(mode == GuideMode.TestEvidence, doc.Contains("TC-42"));
        Assert.Contains("\U0001F600", doc);
        Assert.Equal(images.Png["s1"], parts["word/media/image1.png"]);
    }

    [Fact]
    public void DocxDropsCharactersXmlCannotHold()
    {
        var g = new Guide { Title = "Bad\u0001chars\uD800 here" };
        var parts = AssertValidPackage(Run(new DocxExporter(), g, new GuideFixtures.Images(), ExportPageSize.Letter));
        string doc = Encoding.UTF8.GetString(parts["word/document.xml"]);
        Assert.Contains("Badchars here", doc);
        Assert.Contains("<w:pgSz w:w=\"12240\" w:h=\"15840\"/>", doc);
        Assert.False(parts.ContainsKey("word/media/image1.png"));
        Assert.DoesNotContain("png", Encoding.UTF8.GetString(parts["[Content_Types].xml"]));
    }

    [Theory]
    [InlineData(GuideMode.HowTo, 5)]
    [InlineData(GuideMode.TestEvidence, 6)]
    public void PptxIsAValidMinimalPackage(GuideMode mode, int slides)
    {
        var (g, _, images) = GuideFixtures.Sample(mode);
        var bytes = Run(new PptxExporter(), g, images);
        Assert.Equal(bytes, Run(new PptxExporter(), g, images));
        var parts = AssertValidPackage(bytes);
        Assert.Equal(slides, parts.Keys.Count(k => k.StartsWith("ppt/slides/slide")));
        Assert.Equal(3, parts.Keys.Count(k => k.StartsWith("ppt/media/")));
        Assert.Contains("ppt/slideMasters/slideMaster1.xml", parts.Keys);
        Assert.Contains("ppt/slideLayouts/slideLayout1.xml", parts.Keys);
        Assert.Contains("ppt/theme/theme1.xml", parts.Keys);
        string pres = Encoding.UTF8.GetString(parts["ppt/presentation.xml"]);
        Assert.Contains("<p:sldSz cx=\"12192000\" cy=\"6858000\"/>", pres);
        string all = string.Concat(parts.Where(p => p.Key.StartsWith("ppt/slides/slide")).Select(p => Encoding.UTF8.GetString(p.Value)));
        Assert.Contains("b=\"1\" dirty=\"0\"><a:solidFill><a:srgbClr val=\"1F3864\"/></a:solidFill></a:rPr><a:t>New invoice</a:t>", all);
        Assert.Equal(mode == GuideMode.TestEvidence, all.Contains("<a:tbl>"));
        Assert.DoesNotContain("**", all);
    }

    [Fact]
    public void PptxSplitsLongSummariesOverSlides()
    {
        var g = new Guide { Mode = GuideMode.TestEvidence };
        for (int i = 0; i < 25; i++) g.Steps.Add(new GuideStep { Title = "S" + i });
        var parts = AssertValidPackage(Run(new PptxExporter(), g, new GuideFixtures.Images()));
        // Title, three summary slides (12 + 12 + 1 rows), 25 steps.
        Assert.Equal(1 + 3 + 25, parts.Keys.Count(k => k.StartsWith("ppt/slides/slide")));
        Assert.Contains("Summary (3 of 3)", Encoding.UTF8.GetString(parts["ppt/slides/slide4.xml"]));
    }

    [Theory]
    [InlineData(GuideMode.HowTo)]
    [InlineData(GuideMode.TestEvidence)]
    public void HtmlIsSelfContained(GuideMode mode)
    {
        var (g, _, images) = GuideFixtures.Sample(mode);
        string html = Encoding.UTF8.GetString(Run(new HtmlExporter(), g, images));
        Assert.Equal(html, HtmlExporter.ToHtml(g, images));
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Equal(3, Count(html, "src=\"data:image/png;base64,"));
        Assert.Contains("<h2>1. Click <strong>New invoice</strong>.</h2>", html);
        Assert.Contains("<h2>Before you continue</h2>", html);
        Assert.Contains("<p>Check the <strong>customer</strong> number.</p>", html);
        Assert.Contains("<title>Create an invoice &amp; send it &lt;fast&gt;</title>", html);
        Assert.Contains("@media print", html);
        Assert.DoesNotContain("http", html.Replace("http-equiv", ""));
        Assert.Equal(mode == GuideMode.TestEvidence, html.Contains("<table>"));
        Assert.Contains("<h2>3. Step 3</h2>", html);
    }

    [Fact]
    public void MarkdownWritesTheDocumentAndImages()
    {
        var (g, _, images) = GuideFixtures.Sample(GuideMode.TestEvidence);
        var folder = new MemoryExportFolder();
        new MarkdownExporter().Export(g, images, folder, new ExportOptions());
        Assert.Equal(new[] { "guide.md", "images/step-01.png", "images/step-02.png", "images/step-03.png" }, folder.Files.Keys);
        Assert.Equal(images.Png["s2"], folder.Files["images/step-02.png"]);
        string md = Encoding.UTF8.GetString(folder.Files["guide.md"]);
        Assert.StartsWith("# Create an invoice & send it \\<fast\\>\n", md);
        Assert.Contains("## 1. Click **New invoice**.\n\n![1. Click New invoice.](images/step-01.png)\n", md);
        Assert.Contains("## Before you continue\n\nCheck the **customer** number.\n\nIt is on the order.\n", md);
        Assert.Contains("| 2 | Select the Express check box. | Fail | 09:33:00 |", md);
        Assert.Contains("**Status:** Blocked  \n", md);
        Assert.EndsWith("\n", md);
        Assert.False(md.EndsWith("\n\n"));
    }

    [Fact]
    public void DirectoryFolderStaysInside()
    {
        var f = new DirectoryExportFolder(Path.GetTempPath());
        Assert.Throws<ArgumentException>(() => f.WriteFile("../escape.txt", new byte[1]));
    }

    [Theory]
    [InlineData(GuideMode.HowTo)]
    [InlineData(GuideMode.TestEvidence)]
    public void RtfEmbedsPngPictures(GuideMode mode)
    {
        var (g, _, images) = GuideFixtures.Sample(mode);
        var bytes = Run(new RtfExporter(), g, images);
        Assert.All(bytes, b => Assert.True(b < 128));
        string rtf = Encoding.ASCII.GetString(bytes);
        Assert.StartsWith(@"{\rtf1\ansi", rtf);
        Assert.EndsWith("}", rtf);
        Assert.Equal(3, Count(rtf, @"{\pict\pngblip"));
        Assert.Contains(@"\picw1600\pich400\picwgoal9026\pichgoal2257", rtf);
        Assert.Contains(@"{\b New invoice}", rtf);
        Assert.Contains(@"\u-10179?\u-8704?", rtf); // the emoji as a surrogate pair
        Assert.Contains("\\u20013?", rtf); // a CJK character
        Assert.Equal(mode == GuideMode.TestEvidence, rtf.Contains(@"\trowd"));
        int depth = 0;
        for (int i = 0; i < rtf.Length; i++)
        {
            if (rtf[i] == '\\') { i++; continue; }
            if (rtf[i] == '{') depth++;
            if (rtf[i] == '}') depth--;
            Assert.True(depth >= 0);
        }
        Assert.Equal(0, depth);
    }

    [Fact]
    public void EvidenceSummaryCountsAndRows()
    {
        var (g, _, _) = GuideFixtures.Sample(GuideMode.TestEvidence);
        var s = EvidenceSummary.From(g);
        Assert.Equal(3, s.Total);
        Assert.Equal((1, 1, 1, 0), (s.Passed, s.Failed, s.Blocked, s.NotRun));
        Assert.Equal(1, s.Count(StepStatus.Pass));
        Assert.Equal("3 steps: 1 passed, 1 failed, 1 blocked, 0 not run", s.Headline);
        Assert.Equal(new[] { 1, 2, 3 }, s.Rows.Select(r => r.Number));
        Assert.Equal("Click New invoice.", s.Rows[0].Title);
        Assert.Equal("Fail", s.Rows[1].StatusLabel);
        Assert.Equal("09:34:00", s.Rows[2].TimeLabel);
        Assert.Equal("Not run", EvidenceSummary.Label(StepStatus.NotRun));
    }

    /// <summary>Writes the samples that tools/validate-office-exports.py checks with python-docx
    /// and python-pptx, when CRISPSHOT_EXPORT_SAMPLES names a folder.</summary>
    [Fact]
    public void WritesSamplesForTheOfficeValidator()
    {
        string? folder = Environment.GetEnvironmentVariable("CRISPSHOT_EXPORT_SAMPLES");
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        var expected = new StringBuilder("{\n");
        void Write(string name, IGuideExporter exporter, Guide g, IStepImages images, string expect)
        {
            File.WriteAllBytes(Path.Combine(folder, name), Run(exporter, g, images));
            expected.Append("  \"").Append(name).Append("\": ").Append(expect).Append(",\n");
        }
        foreach (var mode in new[] { GuideMode.HowTo, GuideMode.TestEvidence })
        {
            var (g, _, images) = GuideFixtures.Sample(mode);
            string stem = mode == GuideMode.HowTo ? "howto" : "evidence";
            int tables = mode == GuideMode.TestEvidence ? 1 : 0;
            Write(stem + ".docx", new DocxExporter(), g, images, "{\"images\": 3, \"tables\": " + tables + "}");
            Write(stem + ".pptx", new PptxExporter(), g, images, "{\"slides\": " + (5 + tables) + ", \"images\": 3, \"tables\": " + tables + "}");
            File.WriteAllText(Path.Combine(folder, stem + ".html"), HtmlExporter.ToHtml(g, images));
            File.WriteAllText(Path.Combine(folder, stem + ".rtf"), RtfExporter.ToRtf(g, images, null));
            new MarkdownExporter().Export(g, images, new DirectoryExportFolder(Path.Combine(folder, stem + "-md")), new ExportOptions());
        }
        Write("empty.docx", new DocxExporter(), new Guide(), new GuideFixtures.Images(), "{\"images\": 0}");
        Write("empty.pptx", new PptxExporter(), new Guide(), new GuideFixtures.Images(), "{\"slides\": 1, \"images\": 0}");
        File.WriteAllText(Path.Combine(folder, "expected.json"), expected.ToString().TrimEnd(',', '\n') + "\n}\n");
    }

    private static int Count(string s, string what)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(what, i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += what.Length;
        }
        return n;
    }
}
