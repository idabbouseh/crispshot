using System.Linq;
using CrispShot.Core.Guides;
using Xunit;

namespace CrispShot.Tests.Guides;

public class StepTextTests
{
    private static string D(TargetKind kind, string name, ClickAction action = ClickAction.Click) =>
        StepText.Describe(new ClickTarget { Action = action, Kind = kind, Name = name }, 7);

    [Theory]
    [InlineData(TargetKind.Button, "Click **Save**.")]
    [InlineData(TargetKind.Link, "Click the **Save** link.")]
    [InlineData(TargetKind.Field, "Click the **Save** field.")]
    [InlineData(TargetKind.CheckBox, "Select the **Save** check box.")]
    [InlineData(TargetKind.RadioButton, "Select **Save**.")]
    [InlineData(TargetKind.ListItem, "Select **Save**.")]
    [InlineData(TargetKind.TreeItem, "Select **Save**.")]
    [InlineData(TargetKind.List, "Open the **Save** list.")]
    [InlineData(TargetKind.MenuItem, "Choose **Save**.")]
    [InlineData(TargetKind.Tab, "Go to the **Save** tab.")]
    [InlineData(TargetKind.Unknown, "Click **Save**.")]
    [InlineData(TargetKind.Text, "Click **Save**.")]
    public void TableOfTitles(TargetKind kind, string expected) => Assert.Equal(expected, D(kind, "Save"));

    [Theory]
    [InlineData(TargetKind.Button, ClickAction.RightClick, "Right-click **Save**.")]
    [InlineData(TargetKind.Link, ClickAction.DoubleClick, "Double-click the **Save** link.")]
    [InlineData(TargetKind.CheckBox, ClickAction.RightClick, "Right-click the **Save** check box.")]
    [InlineData(TargetKind.ListItem, ClickAction.DoubleClick, "Double-click **Save**.")]
    [InlineData(TargetKind.List, ClickAction.RightClick, "Right-click the **Save** list.")]
    [InlineData(TargetKind.MenuItem, ClickAction.RightClick, "Right-click **Save**.")]
    [InlineData(TargetKind.Tab, ClickAction.DoubleClick, "Double-click the **Save** tab.")]
    public void RightAndDoubleClickReplaceTheVerb(TargetKind kind, ClickAction action, string expected) =>
        Assert.Equal(expected, D(kind, "Save", action));

    [Theory]
    [InlineData(ClickAction.Click, "Click the marked spot.")]
    [InlineData(ClickAction.RightClick, "Right-click the marked spot.")]
    [InlineData(ClickAction.DoubleClick, "Double-click the marked spot.")]
    public void NoUsableName(ClickAction action, string expected)
    {
        Assert.Equal(expected, D(TargetKind.Button, "   ", action));
        Assert.Equal(expected, D(TargetKind.Field, ":", action));
    }

    [Fact]
    public void ShortcutCaptureWithoutAClickIsStepN()
    {
        Assert.Equal("Step 7", StepText.Describe(null, 7));
        Assert.Equal("Step 3", StepText.Describe(new ClickTarget { Action = ClickAction.None, Kind = TargetKind.Button, Name = "OK" }, 3));
    }

    [Theory]
    [InlineData("  User   name: ", "User name")]
    [InlineData("Name::", "Name")]
    [InlineData("Line\r\nbreak\tand tab", "Line break and tab")]
    [InlineData("a**b**", "ab")]
    [InlineData("Ratio 1:2", "Ratio 1:2")]
    [InlineData(null, "")]
    public void CleanName(string? raw, string expected) => Assert.Equal(expected, StepText.CleanName(raw));

    [Fact]
    public void CleanNameCapsAt80Characters()
    {
        string name = new string('x', 79) + " yyyyyy";
        Assert.Equal(new string('x', 79), StepText.CleanName(name));
        Assert.Equal(80, StepText.CleanName(new string('z', 200)).Length);
        // Never cuts a surrogate pair in half.
        string emoji = new string('e', 79) + "\U0001F600";
        Assert.Equal(new string('e', 79), StepText.CleanName(emoji));
    }

    [Fact]
    public void RunsSplitPlainAndBold()
    {
        var runs = StepText.Runs("Click the **Save** link.");
        Assert.Equal(new[] { new TextRun("Click the ", false), new TextRun("Save", true), new TextRun(" link.", false) }, runs);
        Assert.Equal(new[] { new TextRun("A", true), new TextRun("B", false), new TextRun("C", true) }, StepText.Runs("**A**B**C**"));
        Assert.Equal(new[] { new TextRun("Unclosed **bold", false) }, StepText.Runs("Unclosed **bold"));
        Assert.Equal(new[] { new TextRun("ab", false) }, StepText.Runs("a****b"));
        Assert.Empty(StepText.Runs(null));
        Assert.Equal("Click the Save link.", StepText.Plain("Click the **Save** link."));
    }

    [Fact]
    public void DescribedTitlesSplitBackIntoTheName()
    {
        string title = D(TargetKind.Link, "Terms & conditions:");
        Assert.Equal("Terms & conditions", StepText.Runs(title).Single(r => r.Bold).Text);
    }
}
