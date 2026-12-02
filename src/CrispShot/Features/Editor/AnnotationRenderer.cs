using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;

namespace CrispShot.Features.Editor;

/// <summary>
/// Turns one annotation into a frozen WPF <see cref="Drawing"/> in image-pixel coordinates. The
/// canvas shows these drawings under its view transform and export draws the very same objects
/// at identity, so the saved image is exactly what the user saw.
/// </summary>
internal static class AnnotationRenderer
{
    private static readonly Typeface TextFace = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface StepFace = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush ShadowBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)));
    private static readonly Brush PlaceholderBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)));

    /// <summary>Renders the annotation. <paramref name="complete"/> is false when a pixel effect
    /// is still being computed and a placeholder was drawn instead.</summary>
    public static Drawing Render(Annotation a, SizeI imageSize, Func<BoxAnnotation, EffectBitmap?> effects, out bool complete)
    {
        complete = true;
        var group = new DrawingGroup();
        using (var dc = group.Open())
        {
            switch (a)
            {
                case HighlightAnnotation h:
                    complete = DrawEffect(dc, h, imageSize, effects(h), Brush(h.Color, 0x66));
                    break;
                case RedactAnnotation r when r.Mode == RedactMode.Solid:
                    var area = EffectCache.AreaOf(r, imageSize);
                    if (!area.IsEmpty) dc.DrawRectangle(Brush(r.Color), null, ToRect(area));
                    break;
                case RedactAnnotation r:
                    complete = DrawEffect(dc, r, imageSize, effects(r), PlaceholderBrush);
                    break;
                default:
                    if (a.Shadow)
                    {
                        double o = a.ShadowOffset;
                        dc.PushTransform(new TranslateTransform(o, o));
                        DrawShape(dc, a, shadow: true);
                        dc.Pop();
                    }
                    DrawShape(dc, a, shadow: false);
                    break;
            }
        }
        group.Freeze();
        return group;
    }

    /// <summary>The label box size for a text annotation (stored in <see cref="TextAnnotation.Measured"/>).</summary>
    public static PointD MeasureText(string text, double fontSize, bool filled)
    {
        var ft = Format(text, fontSize, Brushes.Black, TextFace);
        var pad = TextPadding(fontSize, filled);
        return new PointD(Math.Ceiling(Math.Max(ft.WidthIncludingTrailingWhitespace, fontSize * 0.3) + pad.X * 2),
            Math.Ceiling(ft.Height + pad.Y * 2));
    }

    /// <summary>Space between the label box and its text, in image pixels.</summary>
    public static PointD TextPadding(double fontSize, bool filled) =>
        filled ? new PointD(Math.Round(fontSize * 0.4), Math.Round(fontSize * 0.2)) : new PointD(Math.Round(fontSize * 0.15), Math.Round(fontSize * 0.05));

    public static FontFamily TextFontFamily => TextFace.FontFamily;
    public static FontWeight TextFontWeight => TextFace.Weight;

    public static Color ToColor(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static Brush Brush(uint argb, byte? alpha = null)
    {
        var c = ToColor(argb);
        if (alpha.HasValue) c.A = alpha.Value;
        return Frozen(new SolidColorBrush(c));
    }

    public static string NormalizeText(string text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');

    private static bool DrawEffect(DrawingContext dc, BoxAnnotation a, SizeI imageSize, EffectBitmap? effect, Brush placeholder)
    {
        var area = EffectCache.AreaOf(a, imageSize);
        if (area.IsEmpty) return true;
        if (effect == null)
        {
            dc.DrawRectangle(placeholder, null, ToRect(area));
            return false;
        }
        var image = new DrawingGroup { ClipGeometry = Frozen(new RectangleGeometry(ToRect(effect.Patch.Area))) };
        // Pixelate blocks and 1:1 patches must stay exact; reduced-resolution patches are smoothed.
        RenderOptions.SetBitmapScalingMode(image, effect.Patch.Smooth ? BitmapScalingMode.Linear : BitmapScalingMode.NearestNeighbor);
        image.Children.Add(new ImageDrawing(effect.Bitmap, ToRect(effect.Patch.Target)));
        image.Freeze();
        dc.DrawDrawing(image);
        return true;
    }

    private static void DrawShape(DrawingContext dc, Annotation a, bool shadow)
    {
        var color = shadow ? ShadowBrush : Brush(a.Color);
        double w = a.StrokeWidth + (shadow ? 1 : 0);
        switch (a)
        {
            case ArrowAnnotation arrow:
                {
                    var head = arrow.Head;
                    if (arrow.Length > 0.5) dc.DrawLine(RoundPen(color, w), P(arrow.Start), P(head.ShaftEnd));
                    var tri = new StreamGeometry();
                    using (var g = tri.Open())
                    {
                        g.BeginFigure(P(head.Tip), isFilled: true, isClosed: true);
                        g.LineTo(P(head.Left), isStroked: true, isSmoothJoin: true);
                        g.LineTo(P(head.Right), isStroked: true, isSmoothJoin: true);
                    }
                    tri.Freeze();
                    // A thin round-joined outline softens the corners like Windows' own ink arrows.
                    dc.DrawGeometry(color, RoundPen(color, Math.Max(1, a.StrokeWidth * 0.35)), tri);
                    break;
                }
            case LineAnnotation line:
                dc.DrawLine(RoundPen(color, w), P(line.Start), P(line.End));
                break;
            case RectangleAnnotation rect:
                {
                    var r = ToRect(rect.Rect);
                    double radius = Math.Min(a.StrokeWidth, Math.Min(r.Width, r.Height) / 2);
                    if (rect.Filled) dc.DrawRoundedRectangle(color, null, r, radius, radius);
                    else dc.DrawRoundedRectangle(null, RoundPen(color, w), r, radius, radius);
                    break;
                }
            case EllipseAnnotation ellipse:
                {
                    var r = ellipse.Rect;
                    var center = new Point(r.Center.X, r.Center.Y);
                    if (ellipse.Filled) dc.DrawEllipse(color, null, center, r.Width / 2, r.Height / 2);
                    else dc.DrawEllipse(null, RoundPen(color, w), center, r.Width / 2, r.Height / 2);
                    break;
                }
            case PenAnnotation pen:
                {
                    var pts = pen.Points;
                    if (pts.Count == 0) break;
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(P(pts[0]), isFilled: false, isClosed: false);
                        if (pts.Count == 1) g.LineTo(P(pts[0].Offset(0.01, 0)), true, true);
                        for (int i = 1; i < pts.Count; i++) g.LineTo(P(pts[i]), true, true);
                    }
                    geo.Freeze();
                    dc.DrawGeometry(null, RoundPen(color, w), geo);
                    break;
                }
            case StepAnnotation step:
                {
                    var c = P(step.Center);
                    double r = step.Radius;
                    if (shadow)
                    {
                        dc.DrawEllipse(color, null, c, r + 1, r + 1);
                        break;
                    }
                    // A white ring keeps dark badges readable on dark screens and vice versa.
                    var ring = Frozen(new Pen(Brush(step.Color == AnnotationMetrics.White ? AnnotationMetrics.Black : AnnotationMetrics.White), Math.Max(1.5, r * 0.12)));
                    dc.DrawEllipse(color, ring, c, r, r);
                    var label = step.Number.ToString(CultureInfo.InvariantCulture);
                    double size = r * (label.Length > 2 ? 0.8 : label.Length > 1 ? 1.0 : 1.2);
                    var ft = Format(label, size, Brush(AnnotationMetrics.ContrastingColor(step.Color)), StepFace);
                    // Centre on the ink, not the line box, so digits sit in the optical middle.
                    var ink = ft.BuildGeometry(new Point(0, 0));
                    var b = ink.Bounds;
                    var origin = new Point(c.X - b.Left - b.Width / 2, c.Y - b.Top - b.Height / 2);
                    var glyphs = ft.BuildGeometry(origin);
                    glyphs.Freeze();
                    dc.DrawGeometry(Brush(AnnotationMetrics.ContrastingColor(step.Color)), null, glyphs);
                    break;
                }
            case TextAnnotation text:
                DrawText(dc, text, shadow);
                break;
            case ClickMarkerAnnotation marker:
                DrawClickMarker(dc, marker, color, shadow);
                break;
        }
    }

    /// <summary>A ring with a centre dot (a second, inner ring for a double-click). A light halo
    /// under every part keeps the accent-coloured mark readable on dark and busy screens alike.</summary>
    private static void DrawClickMarker(DrawingContext dc, ClickMarkerAnnotation marker, Brush color, bool shadow)
    {
        var c = P(marker.Center);
        double r = marker.Radius;
        double ring = Math.Max(2, Math.Round(r * 0.18, 1));
        double halo = Math.Max(1.5, Math.Round(r * 0.12, 1));
        double dot = Math.Max(2.5, r * 0.24);
        bool twice = marker.Button == ClickMarkerButton.Double;
        double inner = r * 0.62;
        if (shadow)
        {
            var shadowPen = Frozen(new Pen(color, ring + halo));
            dc.DrawEllipse(null, shadowPen, c, r, r);
            dc.DrawEllipse(color, null, c, dot + halo, dot + halo);
            return;
        }
        var haloBrush = Brush(AnnotationMetrics.White, 0xE6);
        var haloPen = Frozen(new Pen(haloBrush, ring + 2 * halo));
        dc.DrawEllipse(null, haloPen, c, r, r);
        if (twice) dc.DrawEllipse(null, haloPen, c, inner, inner);
        dc.DrawEllipse(haloBrush, null, c, dot + halo, dot + halo);
        var ringPen = Frozen(new Pen(color, ring));
        dc.DrawEllipse(null, ringPen, c, r, r);
        if (twice) dc.DrawEllipse(null, ringPen, c, inner, inner);
        dc.DrawEllipse(color, null, c, dot, dot);
    }

    private static void DrawText(DrawingContext dc, TextAnnotation t, bool shadow)
    {
        string s = NormalizeText(t.Text);
        if (s.Length == 0) return;
        var box = ToRect(t.Bounds);
        var pad = TextPadding(t.FontSize, t.Filled);
        var origin = new Point(box.X + pad.X, box.Y + pad.Y);
        var ft = Format(s, t.FontSize, Brushes.Black, TextFace);
        var glyphs = ft.BuildGeometry(origin);
        glyphs.Freeze();
        if (t.Filled)
        {
            double radius = Math.Round(t.FontSize * 0.25);
            if (shadow)
            {
                dc.DrawRoundedRectangle(ShadowBrush, null, box, radius, radius);
                return;
            }
            dc.DrawRoundedRectangle(Brush(t.Color), null, box, radius, radius);
            dc.DrawGeometry(Brush(AnnotationMetrics.ContrastingColor(t.Color)), null, glyphs);
            return;
        }
        if (shadow)
        {
            dc.DrawGeometry(ShadowBrush, null, glyphs);
            return;
        }
        // A halo in the contrasting colour keeps coloured text readable on any screenshot.
        var halo = new Pen(Brush(AnnotationMetrics.ContrastingColor(t.Color), 0xE6), Math.Max(2, t.FontSize * 0.16))
        {
            LineJoin = PenLineJoin.Round,
        };
        halo.Freeze();
        dc.DrawGeometry(null, halo, glyphs);
        dc.DrawGeometry(Brush(t.Color), null, glyphs);
    }

    // pixelsPerDip is 1: drawings live in image pixels and are scaled by the view transform, so
    // glyph layout must not depend on the monitor's DPI (export and screen stay identical).
    private static FormattedText Format(string text, double size, Brush brush, Typeface face) =>
        new FormattedText(text.Length == 0 ? " " : text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, brush, 1.0);

    private static Pen RoundPen(Brush brush, double width)
    {
        var pen = new Pen(brush, width)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static Point P(PointD p) => new Point(p.X, p.Y);

    public static Rect ToRect(RectD r) => new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height));

    public static Rect ToRect(RectI r) => new Rect(r.X, r.Y, r.Width, r.Height);

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }
}
