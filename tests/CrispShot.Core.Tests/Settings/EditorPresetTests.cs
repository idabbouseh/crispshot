using CrispShot.Core.Annotations;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class EditorPresetTests
{
    [Fact]
    public void DefaultPresetsAreRedArrowRedRectangleAndYellowHighlighter()
    {
        var editor = new EditorSettings();

        var one = EditorStartup.ResolvePreset(EditorStartup.Preset(editor, 1));
        var two = EditorStartup.ResolvePreset(EditorStartup.Preset(editor, 2));
        var three = EditorStartup.ResolvePreset(EditorStartup.Preset(editor, 3));

        Assert.Equal(("arrow", (uint?)AnnotationMetrics.Red, (int?)1), (one.ToolKey, one.Color, one.Size));
        Assert.Equal(("rectangle", (uint?)AnnotationMetrics.Red, (int?)1), (two.ToolKey, two.Color, two.Size));
        Assert.Equal(("highlight", (uint?)AnnotationMetrics.Yellow, (int?)null), (three.ToolKey, three.Color, three.Size));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void OnlyPresetsOneToThreeExist(int number)
    {
        Assert.Null(EditorStartup.Preset(new EditorSettings(), number));
        Assert.Null(EditorStartup.Preset(null, 1));
    }

    [Fact]
    public void EveryPresetToolIsAStartableEditorTool()
    {
        foreach (EditorPresetTool tool in System.Enum.GetValues(typeof(EditorPresetTool)))
        {
            var choice = EditorStartup.ResolvePreset(EditorStylePreset.Of(tool, "", EditorStartSize.LastUsed));
            Assert.True(EditorStartup.IsStartable(choice.ToolKey), tool + " should map to an editor tool");
        }
    }

    [Fact]
    public void APresetWithoutColourOrSizeKeepsTheToolsLastStyle()
    {
        var choice = EditorStartup.ResolvePreset(EditorStylePreset.Of(EditorPresetTool.Pen, "", EditorStartSize.LastUsed));

        Assert.Equal("pen", choice.ToolKey);
        Assert.Null(choice.Color);
        Assert.Null(choice.Size);
    }

    [Fact]
    public void ANullOrUndefinedPresetFallsBackToThePlainArrow()
    {
        Assert.Equal("arrow", EditorStartup.ResolvePreset(null).ToolKey);
        var odd = EditorStartup.ResolvePreset(new EditorStylePreset { Tool = (EditorPresetTool)42, Color = "nope", Size = (EditorStartSize)9 });
        Assert.Equal("arrow", odd.ToolKey);
        Assert.Null(odd.Color);
        Assert.Null(odd.Size);
    }

    [Fact]
    public void PresetsRoundTripThroughJsonAndCopiesAreIndependent()
    {
        var settings = new AppSettings();
        settings.Editor.Preset2 = EditorStylePreset.Of(EditorPresetTool.Step, "#0090FF", EditorStartSize.Large);

        var back = SettingsSerializer.FromJson(SettingsSerializer.ToJson(settings));
        var copy = back.Editor.Preset2.Copy();
        copy.Color = "#000000";

        Assert.Equal(EditorPresetTool.Step, back.Editor.Preset2.Tool);
        Assert.Equal("#0090FF", back.Editor.Preset2.Color);
        Assert.Equal(EditorStartSize.Large, back.Editor.Preset2.Size);
        Assert.Equal(EditorPresetTool.Arrow, back.Editor.Preset1.Tool);
    }

    [Fact]
    public void ANullPresetInTheFileComesBackAsTheDefault()
    {
        var settings = SettingsSerializer.FromJson("{ \"Editor\": { \"Preset3\": null, \"Preset1\": { \"Tool\": \"Ellipse\" } } }");

        Assert.Equal(EditorPresetTool.Highlight, settings.Editor.Preset3.Tool);
        Assert.Equal(EditorPresetTool.Ellipse, settings.Editor.Preset1.Tool);
        Assert.Equal("#E5484D", settings.Editor.Preset1.Color);
    }

    [Fact]
    public void PresetsUseThePresetEditor()
    {
        var section = SettingsSchema.FindSection("Editor")!;
        foreach (var name in new[] { nameof(EditorSettings.Preset1), nameof(EditorSettings.Preset2), nameof(EditorSettings.Preset3) })
            Assert.Equal(SettingKind.Preset, System.Linq.Enumerable.Single(section.Settings, x => x.Name == name).Kind);
    }

    [Theory]
    [InlineData(1, AnnotationMetrics.Red)]
    [InlineData(3, AnnotationMetrics.Yellow)]
    [InlineData(5, AnnotationMetrics.Blue)]
    [InlineData(8, AnnotationMetrics.White)]
    public void NumberKeysPickTheSwatchesInOrder(int number, uint expected)
    {
        Assert.True(EditorStartup.TrySwatchForNumber(number, out uint argb));
        Assert.Equal(expected, argb);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void NumberKeysOutsideThePaletteDoNothing(int number)
    {
        Assert.False(EditorStartup.TrySwatchForNumber(number, out _));
    }
}
