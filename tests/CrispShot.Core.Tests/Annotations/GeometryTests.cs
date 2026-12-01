using System;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using Xunit;

namespace CrispShot.Tests.Annotations;

public class GeometryTests
{
    [Fact]
    public void ArrowHeadTipIsEndAndHeadIsSymmetric()
    {
        var start = new PointD(10, 20);
        var end = new PointD(110, 20);
        var h = ArrowGeometry.Compute(start, end, 4);
        Assert.Equal(end, h.Tip);
        Assert.Equal(16, h.Length, 6);
        Assert.Equal(h.Left.X, h.Right.X, 6);
        Assert.Equal(94, h.BaseCenter.X, 6);
        Assert.Equal(20, h.BaseCenter.Y, 6);
        Assert.Equal(h.HalfWidth * 2, PointD.Distance(h.Left, h.Right), 6);
        // Left of travel when moving right in y-down coordinates is up (smaller y).
        Assert.True(h.Left.Y < h.Right.Y);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(10)]
    public void ShaftEndsInsideTheHeadAndItsCapStaysCovered(double width)
    {
        var start = new PointD(0, 0);
        var end = new PointD(300, 400);
        var h = ArrowGeometry.Compute(start, end, width);
        double fromTip = PointD.Distance(h.ShaftEnd, h.Tip);
        Assert.True(fromTip < h.Length, "shaft reaches past the head base");
        // The head's half width at the cap's front edge must exceed the shaft's half width.
        double capFront = fromTip - width / 2;
        Assert.True(capFront > 0);
        Assert.True(h.HalfWidth * capFront / h.Length > width / 2 - 1e-9, "the round cap would poke out of the head");
        // Shaft end lies on the arrow's line.
        Assert.True(GeometryMath.DistanceToSegment(h.ShaftEnd, start, end) < 1e-9);
    }

    [Fact]
    public void ShortArrowHeadIsLimitedToItsShareOfTheLength()
    {
        var h = ArrowGeometry.Compute(new PointD(0, 0), new PointD(10, 0), 10);
        Assert.Equal(10 * ArrowGeometry.MaxShare, h.Length, 6);
    }

    [Fact]
    public void ZeroLengthArrowDoesNotProduceNaN()
    {
        var h = ArrowGeometry.Compute(new PointD(5, 5), new PointD(5, 5), 4);
        Assert.False(double.IsNaN(h.Left.X) || double.IsNaN(h.ShaftEnd.Y));
    }

    [Fact]
    public void LineHitTestUsesStrokeAndTolerance()
    {
        var line = new LineAnnotation { Start = new PointD(0, 0), End = new PointD(100, 0), Size = 1 }; // 4 px
        Assert.True(line.HitTest(new PointD(50, 2), 0));
        Assert.True(line.HitTest(new PointD(50, 5), 3));
        Assert.False(line.HitTest(new PointD(50, 6), 3));
        Assert.False(line.HitTest(new PointD(110, 0), 3));
    }

    [Fact]
    public void ArrowHitTestIncludesHead()
    {
        var arrow = new ArrowAnnotation { Start = new PointD(0, 50), End = new PointD(100, 50), Size = 1 };
        var h = arrow.Head;
        var insideHead = new PointD(h.BaseCenter.X + 2, h.BaseCenter.Y + h.HalfWidth * 0.7);
        Assert.True(arrow.HitTest(insideHead, 0));
        Assert.False(new LineAnnotation { Start = arrow.Start, End = arrow.End, Size = 1 }.HitTest(insideHead, 0));
    }

    [Fact]
    public void OutlinedShapesHitOnlyNearTheOutline()
    {
        var rect = new RectangleAnnotation { Rect = new RectD(0, 0, 100, 60) };
        Assert.True(rect.HitTest(new PointD(0, 30), 2));
        Assert.True(rect.HitTest(new PointD(50, 61), 2));
        Assert.False(rect.HitTest(new PointD(50, 30), 2));
        rect.Filled = true;
        Assert.True(rect.HitTest(new PointD(50, 30), 2));

        var ellipse = new EllipseAnnotation { Rect = new RectD(0, 0, 100, 60) };
        Assert.True(ellipse.HitTest(new PointD(100, 30), 2));
        Assert.True(ellipse.HitTest(new PointD(50, 0), 2));
        Assert.False(ellipse.HitTest(new PointD(50, 30), 2));
        Assert.False(ellipse.HitTest(new PointD(2, 2), 2));
        ellipse.Filled = true;
        Assert.True(ellipse.HitTest(new PointD(50, 30), 0));
    }

    [Fact]
    public void StepTextPenAndAreasHitTest()
    {
        var step = new StepAnnotation { Center = new PointD(50, 50), Size = 1 };
        Assert.True(step.HitTest(new PointD(50 + step.Radius, 50), 0));
        Assert.False(step.HitTest(new PointD(50 + step.Radius + 3, 50), 2));

        var text = new TextAnnotation { Position = new PointD(10, 10), Measured = new PointD(80, 24) };
        Assert.True(text.HitTest(new PointD(85, 30), 0));
        Assert.False(text.HitTest(new PointD(95, 30), 2));

        var pen = new PenAnnotation();
        pen.AddPoint(new PointD(0, 0));
        pen.AddPoint(new PointD(50, 50));
        pen.AddPoint(new PointD(100, 0));
        Assert.True(pen.HitTest(new PointD(75, 25), 1));
        Assert.False(pen.HitTest(new PointD(50, 10), 1));

        var redact = new RedactAnnotation { Rect = new RectD(0, 0, 10, 10) };
        Assert.True(redact.HitTest(new PointD(5, 5), 0));
        var hl = new HighlightAnnotation { Rect = new RectD(0, 0, 10, 10) };
        Assert.True(hl.HitTest(new PointD(11, 5), 2));
    }

    [Fact]
    public void PenSkipsPointsThatDidNotMove()
    {
        var pen = new PenAnnotation();
        Assert.True(pen.AddPointIfMoved(new PointD(0, 0), 1.5));
        Assert.False(pen.AddPointIfMoved(new PointD(1, 0), 1.5));
        Assert.True(pen.AddPointIfMoved(new PointD(2, 0), 1.5));
        Assert.Equal(2, pen.Points.Count);
    }

    [Fact]
    public void HandlesForEachKind()
    {
        Assert.Equal(2, Handles.For(new ArrowAnnotation()).Count);
        Assert.Equal(8, Handles.For(new RectangleAnnotation { Rect = new RectD(0, 0, 10, 10) }).Count);
        Assert.Empty(Handles.For(new StepAnnotation()));
        Assert.Empty(Handles.For(new TextAnnotation()));
        var pen = new PenAnnotation();
        pen.AddPoint(new PointD(0, 0));
        pen.AddPoint(new PointD(10, 10));
        Assert.Equal(8, Handles.For(pen).Count);
    }

    [Fact]
    public void HandleHitTestPicksNearest()
    {
        var rect = new RectangleAnnotation { Rect = new RectD(0, 0, 100, 50) };
        Assert.Equal(HandleKind.BottomRight, Handles.HitTest(rect, new PointD(98, 49), 4));
        Assert.Equal(HandleKind.Top, Handles.HitTest(rect, new PointD(50, 2), 4));
        Assert.Equal(HandleKind.None, Handles.HitTest(rect, new PointD(30, 25), 4));
    }

    [Fact]
    public void DraggingHandlesResizesAndFlips()
    {
        var rect = new RectangleAnnotation { Rect = new RectD(10, 10, 100, 50) };
        Handles.Drag(rect, HandleKind.BottomRight, new PointD(60, 30));
        Assert.Equal(new RectD(10, 10, 50, 20), rect.Rect);
        Handles.Drag(rect, HandleKind.Left, new PointD(100, 0));
        Assert.Equal(new RectD(60, 10, 40, 20), rect.Rect);

        var arrow = new ArrowAnnotation { Start = new PointD(0, 0), End = new PointD(10, 10) };
        Handles.Drag(arrow, HandleKind.End, new PointD(50, 60));
        Assert.Equal(new PointD(50, 60), arrow.End);
        Assert.Equal(new PointD(0, 0), arrow.Start);
    }

    [Fact]
    public void DraggingPenHandleScalesPoints()
    {
        var pen = new PenAnnotation();
        pen.AddPoint(new PointD(0, 0));
        pen.AddPoint(new PointD(10, 20));
        Handles.Drag(pen, HandleKind.BottomRight, new PointD(20, 40));
        Assert.Equal(new PointD(20, 40), pen.Points[1]);
        Assert.Equal(new PointD(0, 0), pen.Points[0]);
    }

    [Fact]
    public void CropDragSnapsAndStaysInside()
    {
        var crop = new RectI(10, 10, 100, 100);
        var r = Handles.DragCrop(crop, HandleKind.TopLeft, new PointD(-20.4, 4.6), new SizeI(200, 200));
        Assert.Equal(RectI.FromLTRB(0, 5, 110, 110), r);
        var collapsed = Handles.DragCrop(crop, HandleKind.Right, new PointD(10, 50), new SizeI(200, 200));
        Assert.Equal(crop, collapsed);
    }

    [Fact]
    public void RectHelpers()
    {
        Assert.Equal(new RectI(1, 2, 4, 5), new RectD(1.2, 2.7, 3.5, 4).ToOuterRectI());
        Assert.Equal(new RectI(1, 3, 4, 4), new RectD(1.2, 2.7, 3.5, 4).ToRoundedRectI());
        Assert.Equal(0, GeometryMath.DistanceToRectOutline(new PointD(0, 5), new RectD(0, 0, 10, 10)));
        Assert.Equal(5, GeometryMath.DistanceToRectOutline(new PointD(15, 5), new RectD(0, 0, 10, 10)));
        Assert.Equal(Math.Sqrt(2), GeometryMath.DistanceToSegment(new PointD(1, 1), new PointD(0, 0), new PointD(0, 0)), 9);
    }

    [Fact]
    public void ColourHelpers()
    {
        Assert.True(AnnotationMetrics.TryParseHex("#e5484d", out uint c));
        Assert.Equal(AnnotationMetrics.Red, c);
        Assert.True(AnnotationMetrics.TryParseHex("fff", out c));
        Assert.Equal(0xFFFFFFFFu, c);
        Assert.False(AnnotationMetrics.TryParseHex("#12345", out _));
        Assert.False(AnnotationMetrics.TryParseHex("zzzzzz", out _));
        Assert.Equal("#0090FF", AnnotationMetrics.ToHex(AnnotationMetrics.Blue));
        Assert.Equal(AnnotationMetrics.Black, AnnotationMetrics.ContrastingColor(AnnotationMetrics.Yellow));
        Assert.Equal(AnnotationMetrics.Black, AnnotationMetrics.ContrastingColor(AnnotationMetrics.White));
        Assert.Equal(AnnotationMetrics.White, AnnotationMetrics.ContrastingColor(AnnotationMetrics.Red));
        Assert.Equal(AnnotationMetrics.White, AnnotationMetrics.ContrastingColor(AnnotationMetrics.Blue));
        Assert.Equal(8, AnnotationMetrics.Palette.Length);
        Assert.Equal(2, AnnotationMetrics.StrokeWidth(-5));
        Assert.Equal(10, AnnotationMetrics.StrokeWidth(9));
    }
}
