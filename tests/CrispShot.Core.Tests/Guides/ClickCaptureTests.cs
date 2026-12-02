using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Ocr;
using Xunit;

namespace CrispShot.Tests.Guides;

public class ClickCaptureTests
{
    [Fact]
    public void RawInputRequestsTheMouseOnly()
    {
        var register = RawMouseRequest.Register();
        var entry = Assert.Single(register);
        Assert.Equal(1, entry.UsagePage);
        Assert.Equal(2, entry.Usage);
        Assert.Equal(0x100u, entry.Flags);
        Assert.True(entry.WithWindow);
        var remove = Assert.Single(RawMouseRequest.Remove());
        Assert.Equal(1, remove.UsagePage);
        Assert.Equal(2, remove.Usage);
        Assert.Equal(0x1u, remove.Flags);
        Assert.False(remove.WithWindow);
        // The keyboard is usage 6 and the keypad 7 on the same page; neither may ever appear.
        Assert.DoesNotContain(register.Concat(RawMouseRequest.Remove()), r => r.Usage != 2 || r.UsagePage != 1);
    }

    [Theory]
    [InlineData(0x0001, ClickAction.Click)]
    [InlineData(0x0004, ClickAction.RightClick)]
    [InlineData(0x0002, ClickAction.None)]   // left up
    [InlineData(0x0008, ClickAction.None)]   // right up
    [InlineData(0x0010, ClickAction.None)]   // middle down
    [InlineData(0x0400, ClickAction.None)]   // wheel
    [InlineData(0x0000, ClickAction.None)]   // movement
    public void OnlyButtonDownsStartAClick(int flags, ClickAction expected) =>
        Assert.Equal(expected, RawMouseRequest.FromButtonFlags((ushort)flags));

    private static ClickThrottle Throttle() => new ClickThrottle(500, new SizeI(4, 4));

    [Fact]
    public void DoubleClickIsOneStep()
    {
        var t = Throttle();
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.Click, new PointI(100, 100), 1000));
        Assert.Equal(ClickDecision.MakeDoubleClick, t.Next(ClickAction.Click, new PointI(101, 100), 1150));
        // A third quick press is dropped, not another upgrade.
        Assert.Equal(ClickDecision.Ignore, t.Next(ClickAction.Click, new PointI(101, 100), 1300));
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.Click, new PointI(101, 100), 1600));
    }

    [Fact]
    public void FarOrSlowSecondPressIsANewStep()
    {
        var t = Throttle();
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.Click, new PointI(100, 100), 1000));
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.Click, new PointI(100, 100), 1600));
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.Click, new PointI(300, 100), 1900));
    }

    [Fact]
    public void AtMostFourStepsASecond()
    {
        var t = Throttle();
        int steps = 0;
        for (int i = 0; i < 20; i++)
        {
            // Far apart, so none of them is a double-click.
            if (t.Next(i % 2 == 0 ? ClickAction.Click : ClickAction.RightClick, new PointI(i * 50, 0), 1000 + i * 50) == ClickDecision.Capture) steps++;
        }
        Assert.InRange(steps, 1, 4);
    }

    [Fact]
    public void RightClickNeverMakesADoubleClick()
    {
        var t = Throttle();
        Assert.Equal(ClickDecision.Capture, t.Next(ClickAction.RightClick, new PointI(10, 10), 1000));
        Assert.Equal(ClickDecision.Ignore, t.Next(ClickAction.RightClick, new PointI(10, 10), 1100));
    }

    [Theory]
    [InlineData("ControlType.Button", TargetKind.Button)]
    [InlineData("ControlType.SplitButton", TargetKind.Button)]
    [InlineData("ControlType.Hyperlink", TargetKind.Link)]
    [InlineData("ControlType.Edit", TargetKind.Field)]
    [InlineData("ControlType.CheckBox", TargetKind.CheckBox)]
    [InlineData("ControlType.RadioButton", TargetKind.RadioButton)]
    [InlineData("ControlType.ComboBox", TargetKind.List)]
    [InlineData("ControlType.ListItem", TargetKind.ListItem)]
    [InlineData("ControlType.MenuItem", TargetKind.MenuItem)]
    [InlineData("ControlType.TabItem", TargetKind.Tab)]
    [InlineData("ControlType.TreeItem", TargetKind.TreeItem)]
    [InlineData("ControlType.Text", TargetKind.Text)]
    [InlineData("ControlType.Pane", TargetKind.Unknown)]
    [InlineData("", TargetKind.Unknown)]
    public void ControlTypesMapToKinds(string type, TargetKind kind) => Assert.Equal(kind, ClickTargetChooser.KindOf(type));

    [Fact]
    public void ButtonTextResolvesToTheButton()
    {
        var r = ClickTargetChooser.Choose(new[]
        {
            new UiaNode("ControlType.Text", "Save draft"),
            new UiaNode("ControlType.Button", "Save draft"),
            new UiaNode("ControlType.Window", "Editor"),
        });
        Assert.Equal((TargetKind.Button, "Save draft"), r);
    }

    [Fact]
    public void UnnamedCheckBoxBorrowsItsLabel()
    {
        var r = ClickTargetChooser.Choose(new[]
        {
            new UiaNode("ControlType.Text", " Remember me: "),
            new UiaNode("ControlType.CheckBox", ""),
        });
        Assert.Equal((TargetKind.CheckBox, "Remember me"), r);
    }

    [Fact]
    public void WindowsAndContainersDoNotName()
    {
        Assert.Null(ClickTargetChooser.Choose(new[]
        {
            new UiaNode("ControlType.Pane", "Main panel"),
            new UiaNode("ControlType.Window", "Editor"),
        }));
        Assert.Null(ClickTargetChooser.Choose(new UiaNode[0]));
        Assert.Equal((TargetKind.Unknown, "Total"), ClickTargetChooser.Choose(new[]
        {
            new UiaNode("ControlType.Custom", "Total"),
            new UiaNode("ControlType.Group", "Summary"),
        }));
    }

    [Fact]
    public void OcrPicksTheNearestShortLine()
    {
        var lines = new[]
        {
            new OcrLineBox(new[] { new OcrWordBox("Save", 10, 10, 40, 16), new OcrWordBox("draft", 54, 10, 40, 16) }, "Save draft"),
            new OcrLineBox(new[] { new OcrWordBox("Cancel", 10, 60, 50, 16) }, "Cancel"),
        };
        Assert.Equal("Save draft", OcrNearest.Pick(lines, 60, 18, 40));
        Assert.Equal("Cancel", OcrNearest.Pick(lines, 30, 70, 40));
        Assert.Equal("", OcrNearest.Pick(lines, 500, 500, 40));
    }

    [Fact]
    public void OcrTakesTheWordFromALongLine()
    {
        string text = "This is a long sentence that is clearly not the label of one control";
        var words = text.Split(' ').Select((w, i) => new OcrWordBox(w, i * 60, 0, 50, 16)).ToList();
        var lines = new[] { new OcrLineBox(words, text) };
        Assert.Equal("sentence", OcrNearest.Pick(lines, 4 * 60 + 10, 8, 40));
    }
}
