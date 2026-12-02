using System.Linq;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using Xunit;

namespace CrispShot.Tests.Annotations;

public class ClickMarkerTests
{
    [Fact]
    public void BoundsAndHitTestFollowTheSize()
    {
        var m = new ClickMarkerAnnotation { Center = new PointD(100, 50), Size = 1 };
        Assert.Equal(AnnotationKind.ClickMarker, m.Kind);
        Assert.Equal(16, m.Radius);
        Assert.Equal(new RectD(84, 34, 32, 32), m.Bounds);
        Assert.True(m.RenderBounds.Contains(new PointD(84 - 4, 50)));
        Assert.True(m.HitTest(new PointD(100, 50), 0));
        Assert.True(m.HitTest(new PointD(118, 50), 0));
        Assert.False(m.HitTest(new PointD(125, 50), 0));
        Assert.True(m.HitTest(new PointD(125, 50), 8));
        m.Size = 3;
        Assert.Equal(30, m.Radius);
        m.Size = 99;
        Assert.Equal(30, m.Radius);
    }

    [Fact]
    public void MovesClonesAndHasNoResizeHandles()
    {
        var m = new ClickMarkerAnnotation { Center = new PointD(10, 10), Button = ClickMarkerButton.Right };
        var c = (ClickMarkerAnnotation)m.Clone();
        c.Translate(5, -2);
        Assert.Equal(new PointD(15, 8), c.Center);
        Assert.Equal(new PointD(10, 10), m.Center);
        Assert.Equal(ClickMarkerButton.Right, c.Button);
        Assert.Empty(Handles.For(m));
        Assert.Equal("click marker", KindNames.Of(AnnotationKind.ClickMarker));
    }

    [Fact]
    public void DocumentAddsHitsAndDeletesIt()
    {
        var doc = new AnnotationDocument(new SizeI(200, 100));
        var stack = new CommandStack(doc);
        var m = new ClickMarkerAnnotation { Center = new PointD(50, 50) };
        stack.Execute(new AddCommand(m));
        Assert.Same(m, doc.HitTest(new PointD(55, 50), 2));
        Assert.Equal(1, doc.NextStepNumber);
        stack.Execute(new RemoveCommand(m.Id));
        Assert.Empty(doc.Items);
        stack.Undo();
        Assert.Single(doc.Items);
    }

    [Fact]
    public void SerializesAndLoads()
    {
        var doc = new AnnotationDocument(new SizeI(200, 100));
        var stack = new CommandStack(doc);
        stack.Execute(new AddCommand(new ClickMarkerAnnotation { Center = new PointD(12.5, 40), Button = ClickMarkerButton.Double, Size = 2, Color = AnnotationMetrics.Blue }));
        string json = AnnotationSerializer.ToJson(doc);
        Assert.Contains("\"kind\":\"ClickMarker\"", json);
        var m = Assert.IsType<ClickMarkerAnnotation>(AnnotationSerializer.FromJson(json).Items.Single());
        Assert.Equal(new PointD(12.5, 40), m.Center);
        Assert.Equal(ClickMarkerButton.Double, m.Button);
        Assert.Equal(2, m.Size);
        Assert.Equal(AnnotationMetrics.Blue, m.Color);

        // An unknown button value falls back to a left click instead of failing.
        var odd = AnnotationSerializer.FromJson(json.Replace("\"Double\"", "\"7\"")).Items.Single();
        Assert.Equal(ClickMarkerButton.Left, ((ClickMarkerAnnotation)odd).Button);
    }
}
