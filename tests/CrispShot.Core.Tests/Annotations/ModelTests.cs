using System.Linq;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Annotations;

public class ModelTests
{
    private static (AnnotationDocument doc, CommandStack stack) NewDoc(int w = 400, int h = 300)
    {
        var doc = new AnnotationDocument(new SizeI(w, h));
        return (doc, new CommandStack(doc));
    }

    private static StepAnnotation Step(double x, double y) => new StepAnnotation { Center = new PointD(x, y) };

    [Fact]
    public void AddAssignsIdsAndUndoRedoRestores()
    {
        var (doc, stack) = NewDoc();
        var rect = new RectangleAnnotation { Rect = new RectD(10, 10, 50, 40) };
        stack.Execute(new AddCommand(rect));
        Assert.Single(doc.Items);
        Assert.True(rect.Id > 0);
        Assert.True(stack.IsDirty);
        Assert.True(stack.Undo());
        Assert.Empty(doc.Items);
        Assert.False(stack.IsDirty);
        Assert.True(stack.Redo());
        Assert.Same(rect, doc.Items[0]);
        Assert.False(stack.Redo());
    }

    [Fact]
    public void RemoveRestoresZOrderOnUndo()
    {
        var (doc, stack) = NewDoc();
        var a = new LineAnnotation { Start = new PointD(0, 0), End = new PointD(10, 10) };
        var b = new LineAnnotation { Start = new PointD(5, 0), End = new PointD(10, 10) };
        var c = new LineAnnotation { Start = new PointD(6, 0), End = new PointD(10, 10) };
        foreach (var x in new[] { a, b, c }) stack.Execute(new AddCommand(x));
        stack.Execute(new RemoveCommand(b.Id));
        Assert.Equal(new[] { a.Id, c.Id }, doc.Items.Select(i => i.Id));
        stack.Undo();
        Assert.Equal(new[] { a.Id, b.Id, c.Id }, doc.Items.Select(i => i.Id));
    }

    [Fact]
    public void ModifySwapsInstancesAndUndoes()
    {
        var (doc, stack) = NewDoc();
        var rect = new RectangleAnnotation { Rect = new RectD(10, 10, 50, 40) };
        stack.Execute(new AddCommand(rect));
        var moved = (RectangleAnnotation)rect.Clone();
        moved.Translate(5, 7);
        stack.Execute(new ModifyCommand(rect, moved, "Move"));
        Assert.Equal(new RectD(15, 17, 50, 40), ((RectangleAnnotation)doc.Items[0]).Rect);
        Assert.Equal(new RectD(10, 10, 50, 40), rect.Rect);
        stack.Undo();
        Assert.Same(rect, doc.Items[0]);
    }

    [Fact]
    public void NewCommandAfterUndoClearsRedoAndDirtyTracksSavePoint()
    {
        var (doc, stack) = NewDoc();
        stack.Execute(new AddCommand(Step(10, 10)));
        stack.MarkSaved();
        Assert.False(stack.IsDirty);
        stack.Execute(new AddCommand(Step(20, 10)));
        Assert.True(stack.IsDirty);
        stack.Undo();
        Assert.False(stack.IsDirty);
        stack.Undo();
        Assert.True(stack.IsDirty);
        stack.Execute(new AddCommand(Step(30, 10)));
        Assert.False(stack.CanRedo);
        Assert.True(stack.IsDirty);
        stack.Undo();
        Assert.True(stack.IsDirty); // the saved state is gone for good
        Assert.Empty(doc.Items);
    }

    [Fact]
    public void StepsRenumberOnDeleteAndUndo()
    {
        var (doc, stack) = NewDoc();
        var s1 = Step(10, 10);
        var s2 = Step(20, 10);
        var s3 = Step(30, 10);
        stack.Execute(new AddCommand(s1));
        stack.Execute(new AddCommand(new ArrowAnnotation { Start = new PointD(0, 0), End = new PointD(9, 9) }));
        stack.Execute(new AddCommand(s2));
        stack.Execute(new AddCommand(s3));
        Assert.Equal(4, doc.NextStepNumber);
        Assert.Equal(new[] { 1, 2, 3 }, Numbers(doc));
        stack.Execute(new RemoveCommand(s1.Id));
        Assert.Equal(new[] { 1, 2 }, Numbers(doc));
        Assert.Equal(new[] { s2.Id, s3.Id }, doc.Items.OfType<StepAnnotation>().Select(s => s.Id));
        Assert.Equal(3, doc.NextStepNumber);
        stack.Undo();
        Assert.Equal(new[] { 1, 2, 3 }, Numbers(doc));
        Assert.Equal(new[] { s1.Id, s2.Id, s3.Id }, doc.Items.OfType<StepAnnotation>().Select(s => s.Id));
        // Renumbering never mutates instances held by undo history.
        Assert.Equal(1, s1.Number);
    }

    [Fact]
    public void ChangedEventReportsRenumberedSteps()
    {
        var (doc, stack) = NewDoc();
        var s1 = Step(10, 10);
        var s2 = Step(20, 10);
        stack.Execute(new AddCommand(s1));
        stack.Execute(new AddCommand(s2));
        DocumentChangedEventArgs? last = null;
        doc.Changed += (_, e) => last = e;
        stack.Execute(new RemoveCommand(s1.Id));
        Assert.NotNull(last);
        Assert.Contains(s1.Id, last!.Ids);
        Assert.Contains(s2.Id, last.Ids);
    }

    [Fact]
    public void CropIsUndoableAndClamped()
    {
        var (doc, stack) = NewDoc(400, 300);
        Assert.False(doc.IsCropped);
        stack.Execute(new CropCommand(new RectI(350, 250, 200, 200)));
        Assert.Equal(new RectI(350, 250, 50, 50), doc.Crop);
        Assert.True(doc.IsCropped);
        stack.Undo();
        Assert.Equal(new RectI(0, 0, 400, 300), doc.Crop);
        stack.Execute(new CropCommand(new RectI(500, 500, 10, 10)));
        Assert.Equal(doc.ImageBounds, doc.Crop);
    }

    [Fact]
    public void CompositeUndoesInReverse()
    {
        var (doc, stack) = NewDoc();
        var a = new RectangleAnnotation { Rect = new RectD(0, 0, 10, 10) };
        stack.Execute(new AddCommand(a));
        var moved = (RectangleAnnotation)a.Clone();
        moved.Translate(3, 3);
        stack.Execute(new CompositeCommand("Move and delete", new IDocumentCommand[] { new ModifyCommand(a, moved), new RemoveCommand(a.Id) }));
        Assert.Empty(doc.Items);
        stack.Undo();
        Assert.Same(a, doc.Items.Single());
    }

    [Fact]
    public void DuplicateGetsNewIdAndDeepCopiedPoints()
    {
        var (doc, stack) = NewDoc();
        var pen = new PenAnnotation();
        pen.AddPoint(new PointD(1, 1));
        pen.AddPoint(new PointD(5, 5));
        stack.Execute(new AddCommand(pen));
        var copy = (PenAnnotation)pen.CloneAsNew();
        copy.Translate(10, 0);
        stack.Execute(new AddCommand(copy));
        Assert.NotEqual(pen.Id, copy.Id);
        Assert.Equal(1, pen.Points[0].X);
        Assert.Equal(11, copy.Points[0].X);
    }

    [Fact]
    public void HitTestFindsTopmost()
    {
        var (doc, stack) = NewDoc();
        var bottom = new RectangleAnnotation { Rect = new RectD(0, 0, 100, 100), Filled = true };
        var top = new EllipseAnnotation { Rect = new RectD(20, 20, 40, 40), Filled = true };
        stack.Execute(new AddCommand(bottom));
        stack.Execute(new AddCommand(top));
        Assert.Same(top, doc.HitTest(new PointD(40, 40), 2));
        Assert.Same(bottom, doc.HitTest(new PointD(5, 5), 2));
        Assert.Null(doc.HitTest(new PointD(200, 200), 2));
    }

    [Fact]
    public void BoxRectIsNormalised()
    {
        var r = new RedactAnnotation { Rect = RectD.FromLTRB(50, 60, 10, 20) };
        Assert.Equal(new RectD(10, 20, 40, 40), r.Rect);
        Assert.Equal(RedactMode.Pixelate, r.Mode);
    }

    private static int[] Numbers(AnnotationDocument doc) => doc.Items.OfType<StepAnnotation>().Select(s => s.Number).ToArray();
}
