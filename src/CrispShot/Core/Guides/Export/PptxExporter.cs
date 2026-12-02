using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrispShot.Core.Guides;

/// <summary>Writes a 16:9 PowerPoint package by hand (GUIDE-BUILDER section 5): a title slide,
/// summary slides in Test evidence mode, then one slide per step with its title, the picture
/// fitted in the remaining area and the description (and evidence fields) if any. PowerPoint
/// insists on a slide master, a layout and a theme, so the package carries one minimal blank set,
/// modelled on what python-pptx writes. All text is in plain text boxes, so no placeholders.</summary>
public sealed class PptxExporter : IGuideExporter
{
    public const long SlideWidth = 12192000;
    public const long SlideHeight = 6858000;
    private const long Margin = 457200;
    private const long Gap = 91440;
    private const long TitleTop = 274320;
    private const long TitleHeight = 822960;
    private const long LineHeight = 320040;
    private const long MaxBottomBox = 2011680;
    private const int SummaryRowsPerSlide = 12;

    private const string NsA = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsP = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string Namespaces = "xmlns:a=\"" + NsA + "\" xmlns:r=\"" + NsR + "\" xmlns:p=\"" + NsP + "\"";
    private const string Accent = "1F3864";

    public string Extension => ".pptx";

    public void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        var doc = ExportDocument.Build(guide, flattened);
        var slides = new List<Slide>();
        slides.Add(TitleSlide(doc));
        if (doc.Summary != null)
        {
            var rows = doc.Summary.Rows;
            int pages = Math.Max(1, (rows.Count + SummaryRowsPerSlide - 1) / SummaryRowsPerSlide);
            for (int p = 0; p < pages; p++) slides.Add(SummarySlide(doc.Summary, p, pages));
        }
        foreach (var item in doc.Items) slides.Add(StepSlide(item));

        var media = new List<byte[]>();
        var zip = new ZipWriter();
        zip.Add("[Content_Types].xml", ContentTypes(slides.Count, slides.Exists(s => s.Images.Count > 0)));
        zip.Add("_rels/.rels", OfficeParts.PackageRels("ppt/presentation.xml"));
        zip.Add("docProps/core.xml", OfficeParts.CoreProperties(doc.Title, guide.Created));
        zip.Add("ppt/presentation.xml", Presentation(slides.Count));
        zip.Add("ppt/_rels/presentation.xml.rels", PresentationRels(slides.Count));
        zip.Add("ppt/presProps.xml", OfficeXml.Declaration + "<p:presentationPr " + Namespaces + "/>");
        zip.Add("ppt/viewProps.xml", OfficeXml.Declaration + "<p:viewPr " + Namespaces + "/>");
        zip.Add("ppt/tableStyles.xml", OfficeXml.Declaration + "<a:tblStyleLst xmlns:a=\"" + NsA + "\" def=\"" + TableStyleId + "\"/>");
        zip.Add("ppt/theme/theme1.xml", Theme);
        zip.Add("ppt/slideMasters/slideMaster1.xml", Master);
        zip.Add("ppt/slideMasters/_rels/slideMaster1.xml.rels", Rels(("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml"), ("rId2", "theme", "../theme/theme1.xml")));
        zip.Add("ppt/slideLayouts/slideLayout1.xml", Layout);
        zip.Add("ppt/slideLayouts/_rels/slideLayout1.xml.rels", Rels(("rId1", "slideMaster", "../slideMasters/slideMaster1.xml")));
        for (int i = 0; i < slides.Count; i++)
        {
            var s = slides[i];
            var rels = new List<(string, string, string)> { ("rId1", "slideLayout", "../slideLayouts/slideLayout1.xml") };
            for (int k = 0; k < s.Images.Count; k++)
            {
                media.Add(s.Images[k]);
                rels.Add(("rId" + (k + 2).ToString(CultureInfo.InvariantCulture), "image", "../media/image" + media.Count.ToString(CultureInfo.InvariantCulture) + ".png"));
            }
            string n = (i + 1).ToString(CultureInfo.InvariantCulture);
            zip.Add("ppt/slides/slide" + n + ".xml", s.Xml);
            zip.Add("ppt/slides/_rels/slide" + n + ".xml.rels", Rels(rels.ToArray()));
        }
        for (int i = 0; i < media.Count; i++)
            zip.Add("ppt/media/image" + (i + 1).ToString(CultureInfo.InvariantCulture) + ".png", media[i], compress: false);
        zip.WriteTo(output);
    }

    /// <summary>Where a step picture goes on its slide, in EMU: fitted in the area below the
    /// title and above the text box (if any), aspect kept, centred, never enlarged past 96 DPI.</summary>
    public static (long X, long Y, long Width, long Height) PicturePlacement(int pixelWidth, int pixelHeight, int textLines)
    {
        long top = TitleTop + TitleHeight + Gap;
        long bottom = textLines > 0 ? BottomBoxTop(textLines) - Gap : SlideHeight - Margin / 2;
        long areaW = SlideWidth - 2 * Margin, areaH = bottom - top;
        var (w, h) = ImageFit.Fit(pixelWidth, pixelHeight, areaW, areaH);
        return ((SlideWidth - w) / 2, top + (areaH - h) / 2, w, h);
    }

    private static long BottomBoxHeight(int lines) => Math.Min(MaxBottomBox, lines * LineHeight + 2 * Gap);

    private static long BottomBoxTop(int lines) => SlideHeight - Margin / 2 - BottomBoxHeight(lines);

    private sealed class Slide
    {
        public string Xml = "";
        public readonly List<byte[]> Images = new List<byte[]>();
    }

    private sealed class SlideBuilder
    {
        private readonly StringBuilder _sb = new StringBuilder();
        private int _nextId = 2;

        public void TextBox(long x, long y, long w, long h, IEnumerable<Para> paragraphs, bool centred = false)
        {
            int id = _nextId++;
            _sb.Append("<p:sp><p:nvSpPr><p:cNvPr id=\"").Append(id).Append("\" name=\"TextBox ").Append(id).Append("\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr>");
            _sb.Append("<p:spPr>").Append(Xfrm(x, y, w, h)).Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:noFill/></p:spPr>");
            _sb.Append("<p:txBody><a:bodyPr wrap=\"square\" rtlCol=\"0\" anchor=\"t\"/><a:lstStyle/>");
            foreach (var p in paragraphs) p.Write(_sb, centred);
            _sb.Append("</p:txBody></p:sp>");
        }

        public void Picture(long x, long y, long w, long h, string relId, string description)
        {
            int id = _nextId++;
            _sb.Append("<p:pic><p:nvPicPr><p:cNvPr id=\"").Append(id).Append("\" name=\"Picture ").Append(id).Append("\" descr=\"").Append(OfficeXml.Escape(description)).Append("\"/>")
               .Append("<p:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></p:cNvPicPr><p:nvPr/></p:nvPicPr>")
               .Append("<p:blipFill><a:blip r:embed=\"").Append(relId).Append("\"/><a:stretch><a:fillRect/></a:stretch></p:blipFill>")
               .Append("<p:spPr>").Append(Xfrm(x, y, w, h)).Append("<a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom><a:ln w=\"9525\"><a:solidFill><a:srgbClr val=\"BFBFBF\"/></a:solidFill></a:ln></p:spPr></p:pic>");
        }

        public void Table(long x, long y, long[] widths, long rowHeight, List<string[]> rows)
        {
            int id = _nextId++;
            long total = 0;
            foreach (long w in widths) total += w;
            _sb.Append("<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"").Append(id).Append("\" name=\"Table ").Append(id).Append("\"/>")
               .Append("<p:cNvGraphicFramePr><a:graphicFrameLocks noGrp=\"1\"/></p:cNvGraphicFramePr><p:nvPr/></p:nvGraphicFramePr>")
               .Append("<p:xfrm><a:off x=\"").Append(x).Append("\" y=\"").Append(y).Append("\"/><a:ext cx=\"").Append(total).Append("\" cy=\"").Append(rowHeight * rows.Count).Append("\"/></p:xfrm>")
               .Append("<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/table\"><a:tbl>")
               .Append("<a:tblPr firstRow=\"1\" bandRow=\"1\"><a:tableStyleId>").Append(TableStyleId).Append("</a:tableStyleId></a:tblPr><a:tblGrid>");
            foreach (long w in widths) _sb.Append("<a:gridCol w=\"").Append(w).Append("\"/>");
            _sb.Append("</a:tblGrid>");
            foreach (var row in rows)
            {
                _sb.Append("<a:tr h=\"").Append(rowHeight).Append("\">");
                foreach (var cell in row)
                {
                    _sb.Append("<a:tc><a:txBody><a:bodyPr/><a:lstStyle/>");
                    new Para(new[] { new TextRun(cell, false) }, 1200).Write(_sb, false);
                    _sb.Append("</a:txBody><a:tcPr/></a:tc>");
                }
                _sb.Append("</a:tr>");
            }
            _sb.Append("</a:tbl></a:graphicData></a:graphic></p:graphicFrame>");
        }

        public string Build() =>
            OfficeXml.Declaration + "<p:sld " + Namespaces + "><p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
            "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>" +
            _sb + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>";

        private static string Xfrm(long x, long y, long w, long h) =>
            "<a:xfrm><a:off x=\"" + x.ToString(CultureInfo.InvariantCulture) + "\" y=\"" + y.ToString(CultureInfo.InvariantCulture) +
            "\"/><a:ext cx=\"" + w.ToString(CultureInfo.InvariantCulture) + "\" cy=\"" + h.ToString(CultureInfo.InvariantCulture) + "\"/></a:xfrm>";
    }

    private sealed class Para
    {
        private readonly IReadOnlyList<TextRun> _runs;
        private readonly int _size;
        private readonly string? _color;

        public Para(IReadOnlyList<TextRun> runs, int size, string? color = null)
        {
            _runs = runs;
            _size = size;
            _color = color;
        }

        public void Write(StringBuilder sb, bool centred)
        {
            sb.Append("<a:p>");
            if (centred) sb.Append("<a:pPr algn=\"ctr\"/>");
            foreach (var r in _runs)
            {
                if (r.Text.Length == 0) continue;
                sb.Append("<a:r><a:rPr lang=\"en-US\" sz=\"").Append(_size).Append('"');
                if (r.Bold) sb.Append(" b=\"1\"");
                sb.Append(" dirty=\"0\"");
                if (_color != null) sb.Append("><a:solidFill><a:srgbClr val=\"").Append(_color).Append("\"/></a:solidFill></a:rPr>");
                else sb.Append("/>");
                sb.Append("<a:t>").Append(OfficeXml.Escape(r.Text.Replace("\r", " ").Replace("\n", " "))).Append("</a:t></a:r>");
            }
            sb.Append("<a:endParaRPr lang=\"en-US\" sz=\"").Append(_size).Append("\" dirty=\"0\"/></a:p>");
        }
    }

    private static Slide TitleSlide(ExportDocument doc)
    {
        var b = new SlideBuilder();
        b.TextBox(Margin, 2011680, SlideWidth - 2 * Margin, 1371600, new[] { new Para(new[] { new TextRun(doc.Title, true) }, 4000, Accent) }, centred: true);
        var lines = new List<Para> { new Para(new[] { new TextRun(ExportDocument.ModeLabel(doc.Mode), false) }, 2000) };
        foreach (var f in doc.Header) lines.Add(FieldPara(f, 1600));
        b.TextBox(Margin, 3474720, SlideWidth - 2 * Margin, 2286000, lines, centred: true);
        return new Slide { Xml = b.Build() };
    }

    private static Slide SummarySlide(EvidenceSummary summary, int page, int pages)
    {
        var b = new SlideBuilder();
        string title = pages > 1
            ? "Summary (" + (page + 1).ToString(CultureInfo.InvariantCulture) + " of " + pages.ToString(CultureInfo.InvariantCulture) + ")"
            : "Summary";
        b.TextBox(Margin, TitleTop, SlideWidth - 2 * Margin, TitleHeight, new[]
        {
            new Para(new[] { new TextRun(title, true) }, 2800, Accent),
            new Para(new[] { new TextRun(summary.Headline, false) }, 1400),
        });
        long total = SlideWidth - 2 * Margin;
        long c0 = total / 10, c2 = total * 3 / 20, c3 = total * 3 / 20;
        var widths = new[] { c0, total - c0 - c2 - c3, c2, c3 };
        var rows = new List<string[]> { new[] { "Step", "Title", "Status", "Time" } };
        for (int i = page * SummaryRowsPerSlide; i < Math.Min(summary.Rows.Count, (page + 1) * SummaryRowsPerSlide); i++)
        {
            var r = summary.Rows[i];
            rows.Add(new[] { r.Number.ToString(CultureInfo.InvariantCulture), r.Title, r.StatusLabel, r.TimeLabel });
        }
        b.Table(Margin, TitleTop + TitleHeight + Gap * 2, widths, 370840, rows);
        return new Slide { Xml = b.Build() };
    }

    private static Slide StepSlide(ExportItem item)
    {
        var slide = new Slide();
        var b = new SlideBuilder();
        b.TextBox(Margin, TitleTop, SlideWidth - 2 * Margin, TitleHeight, new[] { new Para(item.Heading, 2400, Accent) });
        var text = new List<Para>();
        foreach (var line in item.Description) text.Add(new Para(line, 1400));
        foreach (var f in item.Fields) text.Add(FieldPara(f, 1400));
        if (item.HasImage)
        {
            var (x, y, w, h) = PicturePlacement(item.PixelWidth, item.PixelHeight, text.Count);
            slide.Images.Add(item.Png!);
            b.Picture(x, y, w, h, "rId2", item.PlainHeading);
            if (text.Count > 0) b.TextBox(Margin, BottomBoxTop(text.Count), SlideWidth - 2 * Margin, BottomBoxHeight(text.Count), text);
        }
        else if (text.Count > 0)
        {
            long top = TitleTop + TitleHeight + Gap;
            b.TextBox(Margin, top, SlideWidth - 2 * Margin, SlideHeight - Margin - top, text);
        }
        slide.Xml = b.Build();
        return slide;
    }

    private static Para FieldPara(ExportField f, int size) =>
        new Para(new[] { new TextRun(f.Label + ": ", true), new TextRun(f.Value, false) }, size);

    private static string Presentation(int slides)
    {
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<p:presentation ").Append(Namespaces).Append(" saveSubsetFonts=\"1\">")
          .Append("<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst><p:sldIdLst>");
        for (int i = 0; i < slides; i++)
            sb.Append("<p:sldId id=\"").Append(256 + i).Append("\" r:id=\"rId").Append(i + 6).Append("\"/>");
        sb.Append("</p:sldIdLst><p:sldSz cx=\"").Append(SlideWidth).Append("\" cy=\"").Append(SlideHeight).Append("\"/>")
          .Append("<p:notesSz cx=\"6858000\" cy=\"9144000\"/>")
          .Append("<p:defaultTextStyle><a:defPPr><a:defRPr lang=\"en-US\"/></a:defPPr></p:defaultTextStyle></p:presentation>");
        return sb.ToString();
    }

    private static string PresentationRels(int slides)
    {
        var rels = new List<(string, string, string)>
        {
            ("rId1", "slideMaster", "slideMasters/slideMaster1.xml"),
            ("rId2", "theme", "theme/theme1.xml"),
            ("rId3", "presProps", "presProps.xml"),
            ("rId4", "viewProps", "viewProps.xml"),
            ("rId5", "tableStyles", "tableStyles.xml"),
        };
        for (int i = 0; i < slides; i++)
            rels.Add(("rId" + (i + 6).ToString(CultureInfo.InvariantCulture), "slide", "slides/slide" + (i + 1).ToString(CultureInfo.InvariantCulture) + ".xml"));
        return Rels(rels.ToArray());
    }

    private static string Rels(params (string Id, string Type, string Target)[] rels)
    {
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<Relationships xmlns=\"").Append(OfficeParts.RelsNs).Append("\">");
        foreach (var r in rels)
            sb.Append("<Relationship Id=\"").Append(r.Id).Append("\" Type=\"").Append(OfficeParts.RelType).Append(r.Type).Append("\" Target=\"").Append(r.Target).Append("\"/>");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string ContentTypes(int slides, bool hasPng)
    {
        const string Pml = "application/vnd.openxmlformats-officedocument.presentationml.";
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
        if (hasPng) sb.Append("<Default Extension=\"png\" ContentType=\"image/png\"/>");
        sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>")
          .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>")
          .Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>")
          .Append("<Override PartName=\"/ppt/presentation.xml\" ContentType=\"").Append(Pml).Append("presentation.main+xml\"/>")
          .Append("<Override PartName=\"/ppt/presProps.xml\" ContentType=\"").Append(Pml).Append("presProps+xml\"/>")
          .Append("<Override PartName=\"/ppt/viewProps.xml\" ContentType=\"").Append(Pml).Append("viewProps+xml\"/>")
          .Append("<Override PartName=\"/ppt/tableStyles.xml\" ContentType=\"").Append(Pml).Append("tableStyles+xml\"/>")
          .Append("<Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>")
          .Append("<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"").Append(Pml).Append("slideMaster+xml\"/>")
          .Append("<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"").Append(Pml).Append("slideLayout+xml\"/>");
        for (int i = 1; i <= slides; i++)
            sb.Append("<Override PartName=\"/ppt/slides/slide").Append(i).Append(".xml\" ContentType=\"").Append(Pml).Append("slide+xml\"/>");
        sb.Append("</Types>");
        return sb.ToString();
    }

    // Built-in "Medium Style 2 - Accent 1"; PowerPoint knows it by id, so no definition is needed.
    private const string TableStyleId = "{5C22544A-7EE6-4342-B048-85BDC9FD1C3A}";

    private const string EmptyGroup =
        "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
        "<p:grpSpPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/><a:chOff x=\"0\" y=\"0\"/><a:chExt cx=\"0\" cy=\"0\"/></a:xfrm></p:grpSpPr>";

    private const string Fonts = "<a:latin typeface=\"+mn-lt\"/><a:ea typeface=\"+mn-ea\"/><a:cs typeface=\"+mn-cs\"/>";

    private const string Master = OfficeXml.Declaration +
        "<p:sldMaster " + Namespaces + "><p:cSld><p:bg><p:bgRef idx=\"1001\"><a:schemeClr val=\"bg1\"/></p:bgRef></p:bg><p:spTree>" + EmptyGroup + "</p:spTree></p:cSld>" +
        "<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/>" +
        "<p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst>" +
        "<p:txStyles>" +
        "<p:titleStyle><a:lvl1pPr algn=\"l\"><a:defRPr sz=\"4400\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill><a:latin typeface=\"+mj-lt\"/><a:ea typeface=\"+mj-ea\"/><a:cs typeface=\"+mj-cs\"/></a:defRPr></a:lvl1pPr></p:titleStyle>" +
        "<p:bodyStyle><a:lvl1pPr marL=\"0\" algn=\"l\"><a:defRPr sz=\"2800\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill>" + Fonts + "</a:defRPr></a:lvl1pPr></p:bodyStyle>" +
        "<p:otherStyle><a:defPPr><a:defRPr lang=\"en-US\"/></a:defPPr><a:lvl1pPr marL=\"0\" algn=\"l\"><a:defRPr sz=\"1800\" kern=\"1200\"><a:solidFill><a:schemeClr val=\"tx1\"/></a:solidFill>" + Fonts + "</a:defRPr></a:lvl1pPr></p:otherStyle>" +
        "</p:txStyles></p:sldMaster>";

    private const string Layout = OfficeXml.Declaration +
        "<p:sldLayout " + Namespaces + " type=\"blank\" preserve=\"1\"><p:cSld name=\"Blank\"><p:spTree>" + EmptyGroup + "</p:spTree></p:cSld>" +
        "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>";

    private const string SolidPh = "<a:solidFill><a:schemeClr val=\"phClr\"/></a:solidFill>";

    private const string Theme = OfficeXml.Declaration +
        "<a:theme xmlns:a=\"" + NsA + "\" name=\"Office Theme\"><a:themeElements>" +
        "<a:clrScheme name=\"Office\">" +
        "<a:dk1><a:sysClr val=\"windowText\" lastClr=\"000000\"/></a:dk1><a:lt1><a:sysClr val=\"window\" lastClr=\"FFFFFF\"/></a:lt1>" +
        "<a:dk2><a:srgbClr val=\"44546A\"/></a:dk2><a:lt2><a:srgbClr val=\"E7E6E6\"/></a:lt2>" +
        "<a:accent1><a:srgbClr val=\"4472C4\"/></a:accent1><a:accent2><a:srgbClr val=\"ED7D31\"/></a:accent2>" +
        "<a:accent3><a:srgbClr val=\"A5A5A5\"/></a:accent3><a:accent4><a:srgbClr val=\"FFC000\"/></a:accent4>" +
        "<a:accent5><a:srgbClr val=\"5B9BD5\"/></a:accent5><a:accent6><a:srgbClr val=\"70AD47\"/></a:accent6>" +
        "<a:hlink><a:srgbClr val=\"0563C1\"/></a:hlink><a:folHlink><a:srgbClr val=\"954F72\"/></a:folHlink></a:clrScheme>" +
        "<a:fontScheme name=\"Office\">" +
        "<a:majorFont><a:latin typeface=\"Calibri Light\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont>" +
        "<a:minorFont><a:latin typeface=\"Calibri\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme>" +
        "<a:fmtScheme name=\"Office\">" +
        "<a:fillStyleLst>" + SolidPh + SolidPh + SolidPh + "</a:fillStyleLst>" +
        "<a:lnStyleLst><a:ln w=\"6350\">" + SolidPh + "</a:ln><a:ln w=\"12700\">" + SolidPh + "</a:ln><a:ln w=\"19050\">" + SolidPh + "</a:ln></a:lnStyleLst>" +
        "<a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst>" +
        "<a:bgFillStyleLst>" + SolidPh + SolidPh + SolidPh + "</a:bgFillStyleLst>" +
        "</a:fmtScheme></a:themeElements><a:objectDefaults/><a:extraClrSchemeLst/></a:theme>";
}
