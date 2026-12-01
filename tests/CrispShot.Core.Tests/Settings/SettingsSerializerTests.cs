using System.Linq;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class SettingsSerializerTests
{
    [Fact]
    public void DefaultsMatchThePlan()
    {
        var s = new AppSettings();
        Assert.False(s.General.StartWithWindows);
        Assert.Equal(ThemePreference.System, s.General.Theme);
        Assert.Equal(TrayClickAction.CaptureRegion, s.General.TrayLeftClick);
        Assert.True(s.Capture.CopyToClipboard);
        Assert.True(s.Capture.SaveToFile);
        Assert.True(s.Capture.ShowToast);
        Assert.Equal(AfterCapture.OpenInApp, s.Capture.AfterCapture);
        Assert.Equal("", s.General.MainWindowBounds);
        Assert.Equal("Screenshot {yyyy}-{MM}-{dd} {HH}{mm}{ss}", s.Capture.FileNamePattern);
        Assert.Equal(ImageFormat.Png, s.Capture.ImageFormat);
        Assert.Equal(90, s.Capture.JpegQuality);
        Assert.Equal(5, s.Toast.DurationSeconds);
        Assert.Equal(RedactMode.Pixelate, s.Editor.RedactMode);
        Assert.Equal(RecordingFormat.Mp4, s.Recording.Format);
        Assert.Equal(30, s.Recording.Mp4Fps);
        Assert.Equal(15, s.Recording.GifFps);
        Assert.Equal(700, s.Scrolling.SettleTimeoutMs);
        Assert.Equal(30000, s.Scrolling.MaxHeightPx);
        Assert.Equal("", s.Ocr.Language);
        Assert.Empty(s.Hotkeys.Bindings);
    }

    [Fact]
    public void RoundTripPreservesEveryValue()
    {
        var s = new AppSettings();
        s.General.Theme = ThemePreference.Dark;
        s.General.FirstRunDone = true;
        s.Capture.SaveFolder = @"D:\Shots \u00e9";
        s.Capture.ImageFormat = ImageFormat.Jpg;
        s.Capture.JpegQuality = 77;
        s.Hotkeys.Bindings["capture.region"] = "Ctrl+Alt+R";
        s.Hotkeys.Bindings["capture.window"] = "";
        s.Editor.Tools["arrow"] = new EditorToolMemory { Color = "#0090FF", Size = 3 };
        s.Recording.Quality = RecordingQuality.High;
        s.Scrolling.Method = ScrollMethod.PageDown;
        s.Ocr.Language = "de-DE";

        string json = SettingsSerializer.ToJson(s);
        var back = SettingsSerializer.FromJson(json);
        Assert.Equal(json, SettingsSerializer.ToJson(back));
        Assert.Equal(ThemePreference.Dark, back.General.Theme);
        Assert.Equal("", back.Hotkeys.Bindings["capture.window"]);
        Assert.Equal("#0090FF", back.Editor.Tools["arrow"].Color);
        Assert.Equal(3, back.Editor.Tools["arrow"].Size);
        Assert.Equal(@"D:\Shots \u00e9", back.Capture.SaveFolder);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"General\":")]
    public void InvalidTextGivesDefaults(string? text)
    {
        Assert.False(SettingsSerializer.TryFromJson(text, out var s, out var error));
        Assert.NotNull(error);
        Assert.Equal(SettingsSerializer.ToJson(new AppSettings()), SettingsSerializer.ToJson(s));
        Assert.NotNull(SettingsSerializer.FromJson(text));
    }

    [Fact]
    public void PartialAndUnknownContentNeverThrows()
    {
        var s = SettingsSerializer.FromJson(
            "{\"general\":{\"theme\":\"light\",\"Future\":1},\"Capture\":null,\"Toast\":{\"DurationSeconds\":\"x\"},\"Plugins\":[1]}");
        Assert.Equal(ThemePreference.Light, s.General.Theme);
        Assert.NotNull(s.Capture);
        Assert.True(s.Capture.CopyToClipboard);
        Assert.Equal(5, s.Toast.DurationSeconds);
    }

    [Fact]
    public void RangedValuesAreClampedAndNullsRestored()
    {
        var s = SettingsSerializer.FromJson(
            "{\"Capture\":{\"JpegQuality\":500,\"DelaySeconds\":-3,\"FileNamePattern\":null},\"Toast\":{\"DurationSeconds\":0},\"Hotkeys\":{\"Bindings\":null}}");
        Assert.Equal(100, s.Capture.JpegQuality);
        Assert.Equal(0, s.Capture.DelaySeconds);
        Assert.Equal(CaptureSettings.DefaultFileNamePattern, s.Capture.FileNamePattern);
        Assert.Equal(1, s.Toast.DurationSeconds);
        Assert.NotNull(s.Hotkeys.Bindings);
    }

    [Fact]
    public void CloneIsDeep()
    {
        var s = new AppSettings();
        s.Hotkeys.Bindings["a"] = "Ctrl+A";
        var c = s.Clone();
        c.Hotkeys.Bindings["a"] = "Ctrl+B";
        c.Capture.SaveToFile = false;
        Assert.Equal("Ctrl+A", s.Hotkeys.Bindings["a"]);
        Assert.True(s.Capture.SaveToFile);
    }

    [Fact]
    public void HotkeyResolveUsesOverrideOrDefault()
    {
        var h = new HotkeySettings();
        Assert.Equal("Ctrl+PrintScreen", h.Resolve("capture.region", "Ctrl+PrintScreen"));
        h.Bindings["capture.region"] = "";
        Assert.Equal("", h.Resolve("capture.region", "Ctrl+PrintScreen"));
    }

    [Fact]
    public void Version02FileWithOpenEditorLoads()
    {
        const string json = "{\"Capture\":{\"CopyToClipboard\":true,\"ShowToast\":false,\"OpenEditor\":true},\"General\":{\"TrayLeftClick\":\"CaptureRegionAndEdit\"}}";
        var s = SettingsSerializer.FromJson(json);
        Assert.Equal(AfterCapture.OpenInApp, s.Capture.AfterCapture);
        Assert.False(s.Capture.ShowToast);
        Assert.Equal(TrayClickAction.CaptureRegionAndEdit, s.General.TrayLeftClick);
        var back = SettingsSerializer.FromJson(SettingsSerializer.ToJson(s));
        Assert.Equal(AfterCapture.OpenInApp, back.Capture.AfterCapture);
    }

    [Fact]
    public void AfterCaptureRoundTrips()
    {
        var s = new AppSettings();
        s.Capture.AfterCapture = AfterCapture.ShowPreview;
        s.General.MainWindowBounds = "10,20,1100,720";
        var back = SettingsSerializer.FromJson(SettingsSerializer.ToJson(s));
        Assert.Equal(AfterCapture.ShowPreview, back.Capture.AfterCapture);
        Assert.Equal("10,20,1100,720", back.General.MainWindowBounds);
    }
}
