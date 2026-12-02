using System;
using System.Collections.Generic;
using System.Globalization;
using CrispShot.Core.Geometry;
using CrispShot.Core.Json;
using CrispShot.Core.Settings;

namespace CrispShot.Core.Annotations;

/// <summary>The document's editable state as JSON (annotations and crop, not the image), so a
/// session can be stored next to an image and edited again later. Unknown kinds and fields are
/// skipped on load.</summary>
public static class AnnotationSerializer
{
    public const int FormatVersion = 1;

    public static string ToJson(AnnotationDocument document)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        var root = new JsonObject();
        root.Set("version", FormatVersion);
        root.Set("width", document.ImageSize.Width);
        root.Set("height", document.ImageSize.Height);
        root.Set("crop", new List<object?> { document.Crop.X, document.Crop.Y, document.Crop.Width, document.Crop.Height });
        var items = new List<object?>();
        foreach (var a in document.Items) items.Add(Write(a));
        root.Set("annotations", items);
        return JsonText.Serialize(root, indented: false);
    }

    /// <summary>Builds a new document. Throws <see cref="JsonException"/> or
    /// <see cref="FormatException"/> for text that is not a saved document.</summary>
    public static AnnotationDocument FromJson(string json)
    {
        if (JsonText.Parse(json) is not JsonObject root) throw new FormatException("Not an annotation document.");
        int w = (int)Number(root, "width"), h = (int)Number(root, "height");
        if (w <= 0 || h <= 0) throw new FormatException("The document has no image size.");
        var doc = new AnnotationDocument(new SizeI(w, h));
        var stack = new CommandStack(doc);
        if (root.TryGetValue("annotations", out var list) && list is List<object?> items)
        {
            foreach (var item in items)
            {
                if (item is JsonObject o && Read(o) is Annotation a) stack.Execute(new AddCommand(a));
            }
        }
        if (root.TryGetValue("crop", out var c) && c is List<object?> crop && crop.Count == 4)
        {
            var r = new RectI(ToInt(crop[0]), ToInt(crop[1]), ToInt(crop[2]), ToInt(crop[3]));
            if (r != doc.ImageBounds) stack.Execute(new CropCommand(r));
        }
        return doc;
    }

    private static JsonObject Write(Annotation a)
    {
        var o = new JsonObject();
        o.Set("kind", a.Kind.ToString());
        o.Set("color", AnnotationMetrics.ToHex(a.Color));
        o.Set("size", a.Size);
        o.Set("shadow", a.Shadow);
        switch (a)
        {
            case LineAnnotation line:
                o.Set("start", Pt(line.Start));
                o.Set("end", Pt(line.End));
                break;
            case BoxAnnotation box:
                o.Set("rect", new List<object?> { box.Rect.X, box.Rect.Y, box.Rect.Width, box.Rect.Height });
                if (box is RectangleAnnotation rect) o.Set("filled", rect.Filled);
                if (box is EllipseAnnotation ellipse) o.Set("filled", ellipse.Filled);
                if (box is RedactAnnotation redact) o.Set("mode", redact.Mode.ToString());
                break;
            case TextAnnotation text:
                o.Set("position", Pt(text.Position));
                o.Set("text", text.Text);
                o.Set("fontSize", text.FontSize);
                o.Set("filled", text.Filled);
                break;
            case StepAnnotation step:
                o.Set("center", Pt(step.Center));
                break;
            case ClickMarkerAnnotation marker:
                o.Set("center", Pt(marker.Center));
                o.Set("button", marker.Button.ToString());
                break;
            case PenAnnotation pen:
                var pts = new List<object?>();
                foreach (var p in pen.Points)
                {
                    pts.Add(p.X);
                    pts.Add(p.Y);
                }
                o.Set("points", pts);
                break;
        }
        return o;
    }

    private static Annotation? Read(JsonObject o)
    {
        if (!o.TryGetValue("kind", out var k) || k is not string kindText ||
            !Enum.TryParse(kindText, out AnnotationKind kind)) return null;
        Annotation a;
        switch (kind)
        {
            case AnnotationKind.Arrow:
            case AnnotationKind.Line:
                var line = kind == AnnotationKind.Arrow ? new ArrowAnnotation() : new LineAnnotation();
                line.Start = ReadPt(o, "start");
                line.End = ReadPt(o, "end");
                a = line;
                break;
            case AnnotationKind.Rectangle:
                a = new RectangleAnnotation { Rect = ReadRect(o), Filled = Bool(o, "filled") };
                break;
            case AnnotationKind.Ellipse:
                a = new EllipseAnnotation { Rect = ReadRect(o), Filled = Bool(o, "filled") };
                break;
            case AnnotationKind.Highlight:
                a = new HighlightAnnotation { Rect = ReadRect(o) };
                break;
            case AnnotationKind.Redact:
                var redact = new RedactAnnotation { Rect = ReadRect(o) };
                if (o.TryGetValue("mode", out var m) && m is string ms && Enum.TryParse(ms, out RedactMode mode)) redact.Mode = mode;
                a = redact;
                break;
            case AnnotationKind.Text:
                a = new TextAnnotation
                {
                    Position = ReadPt(o, "position"),
                    Text = o.TryGetValue("text", out var t) && t is string s ? s : "",
                    FontSize = AnnotationMetrics.ClampFontSize(Number(o, "fontSize", AnnotationMetrics.DefaultFontSize)),
                    Filled = Bool(o, "filled"),
                };
                break;
            case AnnotationKind.Step:
                a = new StepAnnotation { Center = ReadPt(o, "center") };
                break;
            case AnnotationKind.ClickMarker:
                var marker = new ClickMarkerAnnotation { Center = ReadPt(o, "center") };
                if (o.TryGetValue("button", out var bt) && bt is string bs && Enum.TryParse(bs, out ClickMarkerButton button) &&
                    Enum.IsDefined(typeof(ClickMarkerButton), button)) marker.Button = button;
                a = marker;
                break;
            case AnnotationKind.Pen:
                var pen = new PenAnnotation();
                if (o.TryGetValue("points", out var p) && p is List<object?> values)
                {
                    for (int i = 0; i + 1 < values.Count; i += 2) pen.AddPoint(new PointD(ToDouble(values[i]), ToDouble(values[i + 1])));
                }
                a = pen;
                break;
            default:
                return null;
        }
        if (o.TryGetValue("color", out var c) && c is string hex && AnnotationMetrics.TryParseHex(hex, out uint argb)) a.Color = argb;
        a.Size = AnnotationMetrics.ClampSize((int)Number(o, "size", AnnotationMetrics.DefaultSize));
        a.Shadow = Bool(o, "shadow");
        return a;
    }

    private static List<object?> Pt(PointD p) => new List<object?> { p.X, p.Y };

    private static PointD ReadPt(JsonObject o, string name) =>
        o.TryGetValue(name, out var v) && v is List<object?> l && l.Count == 2 ? new PointD(ToDouble(l[0]), ToDouble(l[1])) : default;

    private static RectD ReadRect(JsonObject o) =>
        o.TryGetValue("rect", out var v) && v is List<object?> l && l.Count == 4
            ? new RectD(ToDouble(l[0]), ToDouble(l[1]), ToDouble(l[2]), ToDouble(l[3]))
            : default;

    private static bool Bool(JsonObject o, string name) => o.TryGetValue(name, out var v) && v is bool b && b;

    private static double Number(JsonObject o, string name, double fallback = 0) =>
        o.TryGetValue(name, out var v) && (v is long || v is double) ? ToDouble(v) : fallback;

    private static double ToDouble(object? v) => v switch
    {
        long l => l,
        double d => d,
        int i => i,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) => d,
        _ => 0,
    };

    private static int ToInt(object? v) => (int)Math.Round(ToDouble(v));
}
