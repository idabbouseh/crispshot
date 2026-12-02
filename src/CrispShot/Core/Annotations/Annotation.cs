using System;
using System.Collections.Generic;
using CrispShot.Core.Settings;

namespace CrispShot.Core.Annotations;

public enum AnnotationKind { Arrow, Line, Rectangle, Ellipse, Text, Step, Highlight, Pen, Redact, ClickMarker }

/// <summary>Which click a <see cref="ClickMarkerAnnotation"/> shows.</summary>
public enum ClickMarkerButton { Left, Right, Double }

/// <summary>
/// One mark on the image. Coordinates are image pixels of the base (uncropped) image. Instances
/// in a document are treated as immutable by the editor: an edit clones the annotation, changes
/// the clone and swaps it in through a command, so undo can keep the old instance.
/// </summary>
public abstract class Annotation
{
    /// <summary>Unique within its document; assigned by <see cref="AnnotationDocument"/>.</summary>
    public int Id { get; internal set; }

    public abstract AnnotationKind Kind { get; }

    /// <summary>0xAARRGGBB.</summary>
    public uint Color { get; set; } = AnnotationMetrics.Red;

    /// <summary>Size step: 0 = S, 1 = M, 2 = L, 3 = XL.</summary>
    public int Size { get; set; } = AnnotationMetrics.DefaultSize;

    /// <summary>Soft shadow under the mark (ignored by highlight and redaction).</summary>
    public bool Shadow { get; set; }

    public double StrokeWidth => AnnotationMetrics.StrokeWidth(Size);

    /// <summary>The geometric extent (without stroke width or shadow).</summary>
    public abstract RectD Bounds { get; }

    /// <summary>Everything the mark can paint on, including stroke, arrowhead and shadow.</summary>
    public virtual RectD RenderBounds => Bounds.Inflate(StrokeWidth + ShadowOffset + 2);

    /// <summary>How far the shadow is offset down and right, in image pixels.</summary>
    public double ShadowOffset => Shadow ? Math.Round(1 + StrokeWidth * 0.35, 1) : 0;

    /// <summary>True when the point (image pixels) is on the mark, allowing
    /// <paramref name="tolerance"/> pixels of slack around thin strokes.</summary>
    public abstract bool HitTest(PointD p, double tolerance);

    public abstract void Translate(double dx, double dy);

    /// <summary>A deep copy with the same id.</summary>
    public Annotation Clone()
    {
        var copy = (Annotation)MemberwiseClone();
        copy.CloneMembers();
        return copy;
    }

    /// <summary>A deep copy without an id, for duplicating (the document assigns a new one).</summary>
    public Annotation CloneAsNew()
    {
        var copy = Clone();
        copy.Id = 0;
        return copy;
    }

    /// <summary>Deep-copies reference members after <see cref="object.MemberwiseClone"/>.</summary>
    protected virtual void CloneMembers()
    {
    }
}

/// <summary>A straight line from <see cref="Start"/> to <see cref="End"/>.</summary>
public class LineAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Line;
    public PointD Start { get; set; }
    public PointD End { get; set; }
    public double Length => PointD.Distance(Start, End);

    public override RectD Bounds => RectD.FromPoints(Start, End);

    public override bool HitTest(PointD p, double tolerance) =>
        GeometryMath.DistanceToSegment(p, Start, End) <= tolerance + StrokeWidth / 2;

    public override void Translate(double dx, double dy)
    {
        Start = Start.Offset(dx, dy);
        End = End.Offset(dx, dy);
    }
}

/// <summary>A line with an arrowhead at <see cref="LineAnnotation.End"/>.</summary>
public sealed class ArrowAnnotation : LineAnnotation
{
    public override AnnotationKind Kind => AnnotationKind.Arrow;

    public ArrowHead Head => ArrowGeometry.Compute(Start, End, StrokeWidth);

    public override RectD RenderBounds
    {
        get
        {
            var h = Head;
            return Bounds.Union(RectD.FromPoints(h.Left, h.Right)).Inflate(StrokeWidth + ShadowOffset + 2);
        }
    }

    public override bool HitTest(PointD p, double tolerance)
    {
        if (base.HitTest(p, tolerance)) return true;
        var h = Head;
        return GeometryMath.PointInTriangle(p, h.Tip, h.Left, h.Right) ||
               GeometryMath.DistanceToSegment(p, h.Left, h.Right) <= tolerance;
    }
}

/// <summary>An annotation defined by a rectangle.</summary>
public abstract class BoxAnnotation : Annotation
{
    private RectD _rect;

    /// <summary>Always normalised (non-negative width and height).</summary>
    public RectD Rect
    {
        get => _rect;
        set => _rect = RectD.FromLTRB(Math.Min(value.Left, value.Right), Math.Min(value.Top, value.Bottom),
            Math.Max(value.Left, value.Right), Math.Max(value.Top, value.Bottom));
    }

    public override RectD Bounds => Rect;

    public override void Translate(double dx, double dy) => Rect = Rect.Offset(dx, dy);
}

public sealed class RectangleAnnotation : BoxAnnotation
{
    public override AnnotationKind Kind => AnnotationKind.Rectangle;

    /// <summary>Filled with the colour instead of outlined.</summary>
    public bool Filled { get; set; }

    public override bool HitTest(PointD p, double tolerance)
    {
        if (Filled) return Rect.Inflate(tolerance).Contains(p);
        return GeometryMath.DistanceToRectOutline(p, Rect) <= tolerance + StrokeWidth / 2;
    }
}

public sealed class EllipseAnnotation : BoxAnnotation
{
    public override AnnotationKind Kind => AnnotationKind.Ellipse;

    public bool Filled { get; set; }

    public override bool HitTest(PointD p, double tolerance)
    {
        if (Filled) return GeometryMath.EllipseValue(p, Rect.Inflate(tolerance)) <= 1;
        return GeometryMath.DistanceToEllipseOutline(p, Rect) <= tolerance + StrokeWidth / 2;
    }
}

/// <summary>A marker-style highlight: the area is multiplied with the colour, so dark text under
/// it stays dark and crisp.</summary>
public sealed class HighlightAnnotation : BoxAnnotation
{
    public HighlightAnnotation() => Color = AnnotationMetrics.Yellow;

    public override AnnotationKind Kind => AnnotationKind.Highlight;
    public override RectD RenderBounds => Rect;

    public override bool HitTest(PointD p, double tolerance) => Rect.Inflate(tolerance).Contains(p);
}

/// <summary>Hides what is under the area: pixelated, blurred or filled with the colour.</summary>
public sealed class RedactAnnotation : BoxAnnotation
{
    public override AnnotationKind Kind => AnnotationKind.Redact;
    public RedactMode Mode { get; set; } = RedactMode.Pixelate;
    public override RectD RenderBounds => Rect;

    public override bool HitTest(PointD p, double tolerance) => Rect.Inflate(tolerance).Contains(p);
}

/// <summary>A text label. Its size depends on font metrics, which only the UI can measure, so
/// the editor stores the measured size in <see cref="Measured"/> whenever the text or font size
/// changes; hit-testing and bounds use it.</summary>
public sealed class TextAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Text;

    /// <summary>Top-left corner of the label box.</summary>
    public PointD Position { get; set; }

    public string Text { get; set; } = "";

    /// <summary>In image pixels.</summary>
    public double FontSize { get; set; } = AnnotationMetrics.DefaultFontSize;

    /// <summary>Drawn on a filled label in the colour (text in a contrasting colour) instead of
    /// coloured text with a halo.</summary>
    public bool Filled { get; set; }

    /// <summary>Width and height of the label box, from the last measurement.</summary>
    public PointD Measured { get; set; }

    public override RectD Bounds => new RectD(Position.X, Position.Y,
        Math.Max(Measured.X, FontSize * 0.5), Math.Max(Measured.Y, FontSize * 1.2));

    public override RectD RenderBounds => Bounds.Inflate(FontSize * 0.25 + ShadowOffset + 2);

    public override bool HitTest(PointD p, double tolerance) => Bounds.Inflate(tolerance).Contains(p);

    public override void Translate(double dx, double dy) => Position = Position.Offset(dx, dy);
}

/// <summary>A numbered badge. Numbers are assigned by the document in z-order (1, 2, 3, ...) so
/// deleting one renumbers the rest.</summary>
public sealed class StepAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.Step;
    public PointD Center { get; set; }
    public int Number { get; set; } = 1;
    public double Radius => AnnotationMetrics.StepRadius(Size);

    public override RectD Bounds => new RectD(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override RectD RenderBounds => Bounds.Inflate(ShadowOffset + 3);

    public override bool HitTest(PointD p, double tolerance) => PointD.Distance(p, Center) <= Radius + tolerance;

    public override void Translate(double dx, double dy) => Center = Center.Offset(dx, dy);
}

/// <summary>Where the pointer clicked when a guide step was captured: a ring around the point.
/// It moves and deletes like any mark but has no resize handles; its size comes from the size
/// step. Hit-testing covers the whole disc so the small ring is easy to grab.</summary>
public sealed class ClickMarkerAnnotation : Annotation
{
    public override AnnotationKind Kind => AnnotationKind.ClickMarker;
    public PointD Center { get; set; }
    public ClickMarkerButton Button { get; set; }
    public double Radius => AnnotationMetrics.ClickMarkerRadius(Size);

    public override RectD Bounds => new RectD(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override bool HitTest(PointD p, double tolerance) => PointD.Distance(p, Center) <= Radius + StrokeWidth / 2 + tolerance;

    public override void Translate(double dx, double dy) => Center = Center.Offset(dx, dy);
}

/// <summary>A freehand stroke.</summary>
public sealed class PenAnnotation : Annotation
{
    private List<PointD> _points = new List<PointD>();

    public override AnnotationKind Kind => AnnotationKind.Pen;

    public IReadOnlyList<PointD> Points => _points;

    public override RectD Bounds => GeometryMath.BoundsOf(_points);

    public void AddPoint(PointD p) => _points.Add(p);

    public void SetPoints(IEnumerable<PointD> points) => _points = new List<PointD>(points);

    /// <summary>Adds the point unless it is closer than <paramref name="minDistance"/> to the last
    /// one (keeps strokes small while dragging). Returns whether it was added.</summary>
    public bool AddPointIfMoved(PointD p, double minDistance)
    {
        if (_points.Count > 0 && PointD.Distance(_points[_points.Count - 1], p) < minDistance) return false;
        _points.Add(p);
        return true;
    }

    public override bool HitTest(PointD p, double tolerance) =>
        GeometryMath.DistanceToPolyline(p, _points) <= tolerance + StrokeWidth / 2;

    public override void Translate(double dx, double dy)
    {
        for (int i = 0; i < _points.Count; i++) _points[i] = _points[i].Offset(dx, dy);
    }

    /// <summary>Maps every point from one rectangle to another (resize by handles).</summary>
    public void MapPoints(RectD from, RectD to)
    {
        double sx = from.Width > 1e-9 ? to.Width / from.Width : 1;
        double sy = from.Height > 1e-9 ? to.Height / from.Height : 1;
        for (int i = 0; i < _points.Count; i++)
        {
            var p = _points[i];
            _points[i] = new PointD(to.X + (p.X - from.X) * sx, to.Y + (p.Y - from.Y) * sy);
        }
    }

    protected override void CloneMembers() => _points = new List<PointD>(_points);
}
