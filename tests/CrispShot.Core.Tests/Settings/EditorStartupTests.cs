using System.Linq;
using CrispShot.Core.Annotations;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class EditorStartupTests
{
    [Fact]
    public void DefaultsOpenOnTheArrowWithTheRememberedStyle()
    {
        var start = EditorStartup.Resolve(new EditorSettings());

        Assert.Equal("arrow", start.ToolKey);
        Assert.Null(start.Color);
        Assert.Null(start.Size);
    }

    [Fact]
    public void NoSettingsOpensOnTheArrow()
    {
        var start = EditorStartup.Resolve(null);

        Assert.Equal("arrow", start.ToolKey);
        Assert.Null(start.Color);
        Assert.Null(start.Size);
    }

    [Theory]
    [InlineData(EditorStartTool.Arrow, "arrow")]
    [InlineData(EditorStartTool.Select, "select")]
    [InlineData(EditorStartTool.Line, "line")]
    [InlineData(EditorStartTool.Rectangle, "rectangle")]
    [InlineData(EditorStartTool.Ellipse, "ellipse")]
    [InlineData(EditorStartTool.Text, "text")]
    [InlineData(EditorStartTool.Step, "step")]
    [InlineData(EditorStartTool.Highlight, "highlight")]
    [InlineData(EditorStartTool.Pen, "pen")]
    [InlineData(EditorStartTool.Redact, "redact")]
    public void AFixedStartToolMapsToItsEditorKey(EditorStartTool tool, string key)
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartTool = tool, LastTool = "pen" });

        Assert.Equal(key, start.ToolKey);
        Assert.True(EditorStartup.IsStartable(key));
    }

    [Fact]
    public void LastUsedOpensOnTheRememberedTool()
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartTool = EditorStartTool.LastUsed, LastTool = "highlight" });

        Assert.Equal("highlight", start.ToolKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("crop")]
    [InlineData("laser")]
    public void LastUsedFallsBackToTheArrowForAMissingOrUnknownTool(string? lastTool)
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartTool = EditorStartTool.LastUsed, LastTool = lastTool! });

        Assert.Equal("arrow", start.ToolKey);
    }

    [Fact]
    public void LastUsedAcceptsAHandEditedKeyInAnyCase()
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartTool = EditorStartTool.LastUsed, LastTool = " Rectangle " });

        Assert.Equal("rectangle", start.ToolKey);
    }

    [Fact]
    public void AnUndefinedStartToolValueOpensOnTheArrow()
    {
        Assert.Equal("arrow", EditorStartup.ToolKey((EditorStartTool)99));
        Assert.Equal("arrow", EditorStartup.ToolKey(EditorStartTool.LastUsed));
    }

    [Theory]
    [InlineData("#E5484D", 0xFFE5484Du)]
    [InlineData("e5484d", 0xFFE5484Du)]
    [InlineData("  #0090ff ", 0xFF0090FFu)]
    [InlineData("#fff", 0xFFFFFFFFu)]
    public void AStartColourIsParsedAndMadeOpaque(string text, uint expected)
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartColor = text });

        Assert.Equal(expected, start.Color);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("red")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("#80E5484D")]
    public void AnEmptyOrInvalidStartColourKeepsTheRememberedColour(string text)
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartColor = text });

        Assert.Null(start.Color);
    }

    [Theory]
    [InlineData(EditorStartSize.Small, 0)]
    [InlineData(EditorStartSize.Medium, 1)]
    [InlineData(EditorStartSize.Large, 2)]
    [InlineData(EditorStartSize.ExtraLarge, 3)]
    public void AStartSizeMapsToTheStripsSizeStep(EditorStartSize size, int step)
    {
        var start = EditorStartup.Resolve(new EditorSettings { StartSize = size });

        Assert.Equal(step, start.Size);
        Assert.Equal(step, AnnotationMetrics.ClampSize(step));
    }

    [Theory]
    [InlineData("", true, "")]
    [InlineData("  ", true, "")]
    [InlineData("#ffc53d", true, "#FFC53D")]
    [InlineData("0090FF", true, "#0090FF")]
    [InlineData("#abc", true, "#AABBCC")]
    [InlineData("blue", false, "")]
    public void StartColourTextIsNormalisedForStorage(string text, bool ok, string stored)
    {
        Assert.Equal(ok, EditorStartup.TryNormalizeStartColor(text, out string normalized));
        Assert.Equal(stored, normalized);
    }

    [Fact]
    public void TheNewSettingsUseTheRightEditors()
    {
        var section = SettingsSchema.FindSection("Editor")!;

        Assert.Equal(SettingKind.Choice, section.Settings.Single(x => x.Name == nameof(EditorSettings.StartTool)).Kind);
        Assert.Equal(SettingKind.Color, section.Settings.Single(x => x.Name == nameof(EditorSettings.StartColor)).Kind);
        Assert.Equal(SettingKind.Choice, section.Settings.Single(x => x.Name == nameof(EditorSettings.StartSize)).Kind);
        Assert.Equal(SettingKind.Hidden, section.Settings.Single(x => x.Name == nameof(EditorSettings.LastTool)).Kind);
    }

    [Fact]
    public void StartSettingsRoundTripThroughJson()
    {
        var settings = new AppSettings();
        settings.Editor.StartTool = EditorStartTool.Highlight;
        settings.Editor.StartColor = "#30A46C";
        settings.Editor.StartSize = EditorStartSize.ExtraLarge;
        settings.Editor.LastTool = "rectangle";
        settings.Editor.Shadow = false;

        var back = SettingsSerializer.FromJson(SettingsSerializer.ToJson(settings));

        Assert.Equal(EditorStartTool.Highlight, back.Editor.StartTool);
        Assert.Equal("#30A46C", back.Editor.StartColor);
        Assert.Equal(EditorStartSize.ExtraLarge, back.Editor.StartSize);
        Assert.Equal("rectangle", back.Editor.LastTool);
        Assert.False(back.Editor.Shadow);
    }

    [Fact]
    public void ASettingsFileFromBeforeThisVersionStillOpensOnTheArrowWithItsOldStyle()
    {
        const string oldFile = "{ \"SchemaVersion\": 1, \"Editor\": { \"CloseAfterCopy\": false, \"Shadow\": false, " +
                               "\"Tools\": { \"arrow\": { \"Color\": \"#0090FF\", \"Size\": 3 } } } }";

        var settings = SettingsSerializer.FromJson(oldFile);
        var start = EditorStartup.Resolve(settings.Editor);

        Assert.False(settings.Editor.CloseAfterCopy);
        Assert.False(settings.Editor.Shadow);
        Assert.Equal("#0090FF", settings.Editor.Tools["arrow"].Color);
        Assert.Equal("arrow", start.ToolKey);
        Assert.Null(start.Color);
        Assert.Null(start.Size);
    }

    [Fact]
    public void AnUnknownStartToolNameInTheFileFallsBackToTheDefault()
    {
        var settings = SettingsSerializer.FromJson("{ \"Editor\": { \"StartTool\": \"Laser\", \"StartSize\": \"Huge\" } }");

        Assert.Equal(EditorStartTool.Arrow, settings.Editor.StartTool);
        Assert.Equal(EditorStartSize.LastUsed, settings.Editor.StartSize);
    }

    [Fact]
    public void ANullStartColourOrLastToolInTheFileComesBackAsTheDefault()
    {
        var settings = SettingsSerializer.FromJson("{ \"Editor\": { \"StartColor\": null, \"LastTool\": null } }");

        Assert.Equal("", settings.Editor.StartColor);
        Assert.Equal("arrow", settings.Editor.LastTool);
    }
}
