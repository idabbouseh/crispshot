using System;
using System.Linq;
using CrispShot.Core.Guides;
using Xunit;

namespace CrispShot.Tests.Guides;

public class GuideCommandTests
{
    private static (Guide, GuideCommandStack) Three()
    {
        var g = new Guide();
        g.Steps.Add(new GuideStep { Id = "a", Title = "A" });
        g.Steps.Add(new GuideStep { Id = "b", Title = "B" });
        g.Steps.Add(new GuideStep { Id = "c", Title = "C" });
        return (g, new GuideCommandStack(g));
    }

    private static string Order(Guide g) => string.Join("", g.Steps.Select(s => s.Id));

    [Fact]
    public void AddAppendsAndInsertsAndUndoes()
    {
        var (g, stack) = Three();
        stack.Execute(new AddStepCommand(new GuideStep { Id = "d" }));
        stack.Execute(new AddStepCommand(new GuideStep { Id = "e" }, 1));
        Assert.Equal("aebcd", Order(g));
        Assert.Equal("Add step", stack.UndoName);
        stack.Undo();
        Assert.Equal("abcd", Order(g));
        stack.Redo();
        Assert.Equal("aebcd", Order(g));
    }

    [Fact]
    public void AddingTheSameStepTwiceIsRefused()
    {
        var (g, stack) = Three();
        Assert.Throws<InvalidOperationException>(() => stack.Execute(new AddStepCommand(g.Steps[0])));
        Assert.False(stack.CanUndo);
    }

    [Fact]
    public void DeleteRestoresAtTheSamePosition()
    {
        var (g, stack) = Three();
        var b = g.Steps[1];
        stack.Execute(new DeleteStepCommand("b"));
        Assert.Equal("ac", Order(g));
        stack.Undo();
        Assert.Equal("abc", Order(g));
        Assert.Same(b, g.Steps[1]);
        Assert.Throws<InvalidOperationException>(() => stack.Execute(new DeleteStepCommand("zz")));
    }

    [Theory]
    [InlineData("a", 2, "bca")]
    [InlineData("c", 0, "cab")]
    [InlineData("b", 99, "acb")]
    [InlineData("b", -3, "bac")]
    public void MoveReordersAndUndoes(string id, int to, string expected)
    {
        var (g, stack) = Three();
        stack.Execute(new MoveStepCommand(id, to));
        Assert.Equal(expected, Order(g));
        stack.Undo();
        Assert.Equal("abc", Order(g));
        stack.Redo();
        Assert.Equal(expected, Order(g));
    }

    [Fact]
    public void InsertNoteAboveAndBelow()
    {
        var (g, stack) = Three();
        var t = new DateTime(2026, 1, 1);
        stack.Execute(AddStepCommand.InsertNote(g.IndexOf("b"), "Above b", "", t));
        stack.Execute(AddStepCommand.InsertNote(g.IndexOf("b") + 1, "Below b", "text", t));
        Assert.Equal(new[] { "A", "Above b", "B", "Below b", "C" }, g.Steps.Select(s => s.Title));
        Assert.True(g.Steps[1].IsNote);
        Assert.Equal("Add note", stack.UndoName);
        // Notes are not numbered.
        Assert.Equal(0, g.NumberOf(g.Steps[1]));
        Assert.Equal(2, g.NumberOf(g.Steps[2]));
        Assert.Equal(3, g.NumberOf(g.Steps[4]));
        Assert.Equal(4, g.NextNumber);
    }

    [Fact]
    public void EditStepSwapsFieldsOnUndoRedo()
    {
        var (g, stack) = Three();
        var b = g.Steps[1];
        stack.Execute(new EditStepCommand("b", s =>
        {
            s.Title = "New";
            s.Status = StepStatus.Fail;
            s.Id = "hijack";
        }, "Edit title"));
        Assert.Equal("New", b.Title);
        Assert.Equal("b", b.Id);
        Assert.Equal("Edit title", stack.UndoName);
        stack.Undo();
        Assert.Equal("B", b.Title);
        Assert.Equal(StepStatus.NotRun, b.Status);
        Assert.Same(b, g.Steps[1]);
        stack.Redo();
        Assert.Equal("New", b.Title);
        Assert.Equal(StepStatus.Fail, b.Status);
    }

    [Fact]
    public void EditGuideChangesHeaderButNotSteps()
    {
        var (g, stack) = Three();
        stack.Execute(new EditGuideCommand(x =>
        {
            x.Title = "T";
            x.Mode = GuideMode.TestEvidence;
            x.AlwaysHide.Add("secret");
            x.Steps = new System.Collections.Generic.List<GuideStep>();
        }));
        Assert.Equal("T", g.Title);
        Assert.Equal(3, g.Steps.Count);
        stack.Undo();
        Assert.Equal("", g.Title);
        Assert.Equal(GuideMode.HowTo, g.Mode);
        Assert.Empty(g.AlwaysHide);
        stack.Redo();
        Assert.Equal(new[] { "secret" }, g.AlwaysHide);
    }

    [Fact]
    public void CompositeRevertsInReverseOrder()
    {
        var (g, stack) = Three();
        stack.Execute(new CompositeGuideCommand("Hide", new IGuideCommand[]
        {
            new MoveStepCommand("a", 2),
            new DeleteStepCommand("b"),
        }));
        Assert.Equal("ca", Order(g));
        stack.Undo();
        Assert.Equal("abc", Order(g));
    }

    [Fact]
    public void DirtyAndRevisionTrackChanges()
    {
        var (_, stack) = Three();
        int events = 0;
        stack.Changed += (_, _) => events++;
        Assert.False(stack.IsDirty);
        stack.Execute(new DeleteStepCommand("a"));
        Assert.True(stack.IsDirty);
        stack.MarkSaved();
        Assert.False(stack.IsDirty);
        long rev = stack.Revision;
        stack.Undo();
        Assert.True(stack.IsDirty);
        Assert.True(stack.Revision > rev);
        stack.Redo();
        Assert.False(stack.IsDirty);
        // Undo then a different change: the saved state is gone for good.
        stack.Undo();
        stack.Execute(new DeleteStepCommand("b"));
        Assert.True(stack.IsDirty);
        Assert.Equal(6, events);
        Assert.False(stack.CanRedo);
    }
}
