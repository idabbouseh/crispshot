using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrispShot.Core.Guides;

/// <summary>Writes a minimal WordprocessingML package by hand (GUIDE-BUILDER section 5): content
/// types, package relationships, the document with its relationships, styles, media and core
/// properties. Modelled on what python-docx writes. Step numbers are plain text (no numbering
/// part). Element order inside every property block follows the schema, which Word enforces.</summary>
public sealed class DocxExporter : IGuideExporter
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string WP = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";

    /// <summary>Pictures are capped at this share of the text height so a step's heading and
    /// picture fit on one page.</summary>
    private const int MaxImageHeightPercent = 70;

    public string Extension => ".docx";

    public void Export(Guide guide, IStepImages flattened, Stream output, ExportOptions options)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        var doc = ExportDocument.Build(guide, flattened);
        var media = new List<byte[]>();
        string body = Body(doc, (options ?? new ExportOptions()).PageSize, media);

        var zip = new ZipWriter();
        zip.Add("[Content_Types].xml", ContentTypes(media.Count > 0));
        zip.Add("_rels/.rels", OfficeParts.PackageRels("word/document.xml"));
        zip.Add("docProps/core.xml", OfficeParts.CoreProperties(doc.Title, guide.Created));
        zip.Add("word/document.xml", body);
        zip.Add("word/_rels/document.xml.rels", DocumentRels(media.Count));
        zip.Add("word/styles.xml", Styles);
        for (int i = 0; i < media.Count; i++) zip.Add(MediaName(i), media[i], compress: false);
        zip.WriteTo(output);
    }

    /// <summary>The picture size in EMU for an image on this page: the text width at most, the
    /// aspect ratio kept, never enlarged past 96 DPI.</summary>
    public static (long Width, long Height) PictureSize(int pixelWidth, int pixelHeight, ExportPageSize pageSize)
    {
        var page = PageGeometry.For(pageSize);
        long maxW = page.TextWidth * ImageFit.EmuPerTwip;
        long maxH = page.TextHeight * ImageFit.EmuPerTwip * MaxImageHeightPercent / 100;
        return ImageFit.Fit(pixelWidth, pixelHeight, maxW, maxH);
    }

    private static string MediaName(int index) => "word/media/image" + (index + 1).ToString(CultureInfo.InvariantCulture) + ".png";

    private static string ImageRelId(int index) => "rId" + (index + 2).ToString(CultureInfo.InvariantCulture);

    private static string Body(ExportDocument doc, ExportPageSize pageSize, List<byte[]> media)
    {
        var page = PageGeometry.For(pageSize);
        var sb = new StringBuilder();
        sb.Append(OfficeXml.Declaration);
        sb.Append("<w:document xmlns:w=\"").Append(W).Append("\" xmlns:r=\"").Append(R)
          .Append("\" xmlns:wp=\"").Append(WP).Append("\" xmlns:a=\"").Append(A).Append("\" xmlns:pic=\"").Append(Pic).Append("\"><w:body>");
        Paragraph(sb, "Title", new[] { new TextRun(doc.Title, false) });
        Paragraph(sb, "Subtitle", new[] { new TextRun(ExportDocument.ModeLabel(doc.Mode), false) });
        foreach (var f in doc.Header) Field(sb, f);

        if (doc.Summary != null)
        {
            Paragraph(sb, "Heading1", new[] { new TextRun("Summary", false) });
            Paragraph(sb, null, new[] { new TextRun(doc.Summary.Headline, false) });
            SummaryTable(sb, doc.Summary, page);
        }

        Paragraph(sb, "Heading1", new[] { new TextRun("Steps", false) });
        foreach (var item in doc.Items)
        {
            Paragraph(sb, "Heading2", item.Heading);
            if (item.HasImage)
            {
                var (cx, cy) = PictureSize(item.PixelWidth, item.PixelHeight, pageSize);
                media.Add(item.Png!);
                Picture(sb, media.Count, cx, cy, item.PlainHeading);
            }
            foreach (var line in item.Description) Paragraph(sb, null, line);
            foreach (var f in item.Fields) Field(sb, f);
        }

        sb.Append("<w:sectPr><w:pgSz w:w=\"").Append(page.Width).Append("\" w:h=\"").Append(page.Height)
          .Append("\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/>")
          .Append("<w:cols w:space=\"720\"/><w:docGrid w:linePitch=\"360\"/></w:sectPr></w:body></w:document>");
        return sb.ToString();
    }

    private static void Paragraph(StringBuilder sb, string? style, IEnumerable<TextRun> runs)
    {
        sb.Append("<w:p>");
        if (style != null) sb.Append("<w:pPr><w:pStyle w:val=\"").Append(style).Append("\"/></w:pPr>");
        foreach (var r in runs) Run(sb, r.Text, r.Bold);
        sb.Append("</w:p>");
    }

    private static void Field(StringBuilder sb, ExportField f)
    {
        sb.Append("<w:p>");
        Run(sb, f.Label + ": ", true);
        Run(sb, f.Value, false);
        sb.Append("</w:p>");
    }

    private static void Run(StringBuilder sb, string text, bool bold)
    {
        // Line breaks inside one field become w:br, since w:t cannot hold them.
        var parts = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        sb.Append("<w:r>");
        if (bold) sb.Append("<w:rPr><w:b/><w:bCs/></w:rPr>");
        for (int i = 0; i < parts.Length; i++)
        {
            if (i > 0) sb.Append("<w:br/>");
            sb.Append("<w:t xml:space=\"preserve\">").Append(OfficeXml.Escape(parts[i])).Append("</w:t>");
        }
        sb.Append("</w:r>");
    }

    private static void Picture(StringBuilder sb, int id, long cx, long cy, string description)
    {
        string ids = id.ToString(CultureInfo.InvariantCulture);
        string ext = "cx=\"" + cx.ToString(CultureInfo.InvariantCulture) + "\" cy=\"" + cy.ToString(CultureInfo.InvariantCulture) + "\"";
        string name = "Picture " + ids;
        sb.Append("<w:p><w:pPr><w:keepLines/></w:pPr><w:r><w:drawing><wp:inline distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\">")
          .Append("<wp:extent ").Append(ext).Append("/>")
          .Append("<wp:docPr id=\"").Append(ids).Append("\" name=\"").Append(name).Append("\" descr=\"").Append(OfficeXml.Escape(description)).Append("\"/>")
          .Append("<wp:cNvGraphicFramePr><a:graphicFrameLocks noChangeAspect=\"1\"/></wp:cNvGraphicFramePr>")
          .Append("<a:graphic><a:graphicData uri=\"").Append(Pic).Append("\"><pic:pic>")
          .Append("<pic:nvPicPr><pic:cNvPr id=\"").Append(ids).Append("\" name=\"image").Append(ids).Append(".png\"/><pic:cNvPicPr/></pic:nvPicPr>")
          .Append("<pic:blipFill><a:blip r:embed=\"").Append(ImageRelId(id - 1)).Append("\"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill>")
          .Append("<pic:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext ").Append(ext).Append("/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></pic:spPr>")
          .Append("</pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>");
    }

    private static void SummaryTable(StringBuilder sb, EvidenceSummary summary, PageGeometry page)
    {
        int total = page.TextWidth;
        int c0 = total * 10 / 100, c2 = total * 15 / 100, c3 = total * 15 / 100;
        int c1 = total - c0 - c2 - c3;
        var widths = new[] { c0, c1, c2, c3 };
        sb.Append("<w:tbl><w:tblPr><w:tblStyle w:val=\"TableGrid\"/><w:tblW w:w=\"").Append(total)
          .Append("\" w:type=\"dxa\"/><w:tblLook w:val=\"04A0\" w:firstRow=\"1\" w:lastRow=\"0\" w:firstColumn=\"1\" w:lastColumn=\"0\" w:noHBand=\"0\" w:noVBand=\"1\"/></w:tblPr><w:tblGrid>");
        foreach (int w in widths) sb.Append("<w:gridCol w:w=\"").Append(w).Append("\"/>");
        sb.Append("</w:tblGrid>");
        Row(sb, widths, new[] { "Step", "Title", "Status", "Time" }, header: true);
        foreach (var r in summary.Rows)
            Row(sb, widths, new[] { r.Number.ToString(CultureInfo.InvariantCulture), r.Title, r.StatusLabel, r.TimeLabel }, header: false);
        sb.Append("</w:tbl>");
        // Word needs a paragraph between a table and whatever follows.
        sb.Append("<w:p/>");
    }

    private static void Row(StringBuilder sb, int[] widths, string[] cells, bool header)
    {
        sb.Append("<w:tr>");
        if (header) sb.Append("<w:trPr><w:tblHeader/></w:trPr>");
        for (int i = 0; i < cells.Length; i++)
        {
            sb.Append("<w:tc><w:tcPr><w:tcW w:w=\"").Append(widths[i]).Append("\" w:type=\"dxa\"/>");
            if (header) sb.Append("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\"D9E2F3\"/>");
            sb.Append("</w:tcPr><w:p><w:pPr><w:spacing w:after=\"0\"/></w:pPr>");
            Run(sb, cells[i], header);
            sb.Append("</w:p></w:tc>");
        }
        sb.Append("</w:tr>");
    }

    private static string ContentTypes(bool hasPng)
    {
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
        if (hasPng) sb.Append("<Default Extension=\"png\" ContentType=\"image/png\"/>");
        sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>")
          .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>")
          .Append("<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>")
          .Append("<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>")
          .Append("<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/>")
          .Append("</Types>");
        return sb.ToString();
    }

    private static string DocumentRels(int images)
    {
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<Relationships xmlns=\"").Append(OfficeParts.RelsNs).Append("\">")
          .Append("<Relationship Id=\"rId1\" Type=\"").Append(OfficeParts.RelType).Append("styles\" Target=\"styles.xml\"/>");
        for (int i = 0; i < images; i++)
        {
            sb.Append("<Relationship Id=\"").Append(ImageRelId(i)).Append("\" Type=\"").Append(OfficeParts.RelType)
              .Append("image\" Target=\"media/image").Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(".png\"/>");
        }
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private const string Styles = OfficeXml.Declaration +
        "<w:styles xmlns:w=\"" + W + "\">" +
        "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Calibri\" w:eastAsia=\"Calibri\" w:hAnsi=\"Calibri\" w:cs=\"Calibri\"/>" +
        "<w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/><w:lang w:val=\"en-US\" w:eastAsia=\"en-US\" w:bidi=\"ar-SA\"/></w:rPr></w:rPrDefault>" +
        "<w:pPrDefault><w:pPr><w:spacing w:after=\"120\" w:line=\"264\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault></w:docDefaults>" +
        "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
        "<w:style w:type=\"character\" w:default=\"1\" w:styleId=\"DefaultParagraphFont\"><w:name w:val=\"Default Paragraph Font\"/><w:uiPriority w:val=\"1\"/><w:semiHidden/><w:unhideWhenUsed/></w:style>" +
        "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:uiPriority w:val=\"99\"/><w:semiHidden/><w:unhideWhenUsed/>" +
        "<w:tblPr><w:tblInd w:w=\"0\" w:type=\"dxa\"/><w:tblCellMar><w:top w:w=\"0\" w:type=\"dxa\"/><w:left w:w=\"108\" w:type=\"dxa\"/><w:bottom w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"108\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>" +
        "<w:style w:type=\"paragraph\" w:styleId=\"Title\"><w:name w:val=\"Title\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:uiPriority w:val=\"10\"/><w:qFormat/>" +
        "<w:pPr><w:spacing w:after=\"120\"/></w:pPr><w:rPr><w:sz w:val=\"52\"/><w:szCs w:val=\"52\"/></w:rPr></w:style>" +
        "<w:style w:type=\"paragraph\" w:styleId=\"Subtitle\"><w:name w:val=\"Subtitle\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:uiPriority w:val=\"11\"/><w:qFormat/>" +
        "<w:pPr><w:spacing w:after=\"240\"/></w:pPr><w:rPr><w:color w:val=\"595959\"/><w:sz w:val=\"28\"/><w:szCs w:val=\"28\"/></w:rPr></w:style>" +
        "<w:style w:type=\"paragraph\" w:styleId=\"Heading1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:uiPriority w:val=\"9\"/><w:qFormat/>" +
        "<w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"360\" w:after=\"120\"/><w:outlineLvl w:val=\"0\"/></w:pPr><w:rPr><w:b/><w:bCs/><w:color w:val=\"1F3864\"/><w:sz w:val=\"32\"/><w:szCs w:val=\"32\"/></w:rPr></w:style>" +
        "<w:style w:type=\"paragraph\" w:styleId=\"Heading2\"><w:name w:val=\"heading 2\"/><w:basedOn w:val=\"Normal\"/><w:next w:val=\"Normal\"/><w:uiPriority w:val=\"9\"/><w:unhideWhenUsed/><w:qFormat/>" +
        "<w:pPr><w:keepNext/><w:keepLines/><w:spacing w:before=\"240\" w:after=\"80\"/><w:outlineLvl w:val=\"1\"/></w:pPr><w:rPr><w:color w:val=\"1F3864\"/><w:sz w:val=\"26\"/><w:szCs w:val=\"26\"/></w:rPr></w:style>" +
        "<w:style w:type=\"table\" w:styleId=\"TableGrid\"><w:name w:val=\"Table Grid\"/><w:basedOn w:val=\"TableNormal\"/><w:uiPriority w:val=\"39\"/>" +
        "<w:pPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr><w:tblPr><w:tblBorders>" +
        "<w:top w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/><w:left w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/>" +
        "<w:bottom w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/><w:right w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/>" +
        "<w:insideH w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/><w:insideV w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\"auto\"/>" +
        "</w:tblBorders></w:tblPr></w:style>" +
        "</w:styles>";
}

/// <summary>Parts shared by the Word and PowerPoint packages.</summary>
internal static class OfficeParts
{
    public const string RelsNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    public const string RelType = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";

    public static string PackageRels(string mainPart) =>
        OfficeXml.Declaration +
        "<Relationships xmlns=\"" + RelsNs + "\">" +
        "<Relationship Id=\"rId1\" Type=\"" + RelType + "officeDocument\" Target=\"" + mainPart + "\"/>" +
        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
        "</Relationships>";

    public static string CoreProperties(string title, DateTime created)
    {
        var sb = new StringBuilder(OfficeXml.Declaration);
        sb.Append("<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" ")
          .Append("xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" ")
          .Append("xmlns:dcmitype=\"http://purl.org/dc/dcmitype/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">")
          .Append("<dc:title>").Append(OfficeXml.Escape(title)).Append("</dc:title>")
          .Append("<dc:creator>CrispShot</dc:creator>");
        if (created != default)
        {
            // W3CDTF needs a zone; a time without a kind is taken as UTC so output never depends on the machine.
            var utc = created.Kind == DateTimeKind.Local ? created.ToUniversalTime() : created;
            string w3c = utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            sb.Append("<dcterms:created xsi:type=\"dcterms:W3CDTF\">").Append(w3c).Append("</dcterms:created>")
              .Append("<dcterms:modified xsi:type=\"dcterms:W3CDTF\">").Append(w3c).Append("</dcterms:modified>");
        }
        sb.Append("</cp:coreProperties>");
        return sb.ToString();
    }
}
