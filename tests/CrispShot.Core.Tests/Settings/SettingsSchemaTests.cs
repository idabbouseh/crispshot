using System;
using System.Linq;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class SettingsSchemaTests
{
    [Fact]
    public void EverySectionIsDiscoveredInOrder()
    {
        var names = SettingsSchema.Sections.Select(s => s.Name).ToArray();
        Assert.Equal(new[] { "General", "Capture", "Hotkeys", "Toast", "Editor", "Recording", "Scrolling", "Ocr", "Guides" }, names);
        Assert.All(SettingsSchema.Sections, s =>
        {
            Assert.False(string.IsNullOrEmpty(s.Attribute.Title));
            Assert.False(string.IsNullOrEmpty(s.Attribute.Glyph));
        });
    }

    [Fact]
    public void EverySectionPropertyHasMetadata()
    {
        foreach (var section in SettingsSchema.Sections)
        {
            var described = section.Settings.Select(s => s.Name).ToHashSet();
            foreach (var p in section.SectionType.GetProperties().Where(p => p.CanWrite))
                Assert.True(described.Contains(p.Name), section.Name + "." + p.Name + " has no [Setting] attribute");
        }
    }

    [Fact]
    public void KindsAreInferredFromTypes()
    {
        var capture = SettingsSchema.FindSection("capture")!;
        SettingKind Kind(string n) => capture.Settings.Single(s => s.Name == n).Kind;
        Assert.Equal(SettingKind.Toggle, Kind(nameof(CaptureSettings.CopyToClipboard)));
        Assert.Equal(SettingKind.Choice, Kind(nameof(CaptureSettings.ImageFormat)));
        Assert.Equal(SettingKind.Slider, Kind(nameof(CaptureSettings.JpegQuality)));
        Assert.Equal(SettingKind.FolderPath, Kind(nameof(CaptureSettings.SaveFolder)));
        Assert.Equal(SettingKind.Text, Kind(nameof(CaptureSettings.FileNamePattern)));
        Assert.Equal(SettingKind.Hidden, SettingsSchema.FindSection("General")!.Settings.Single(s => s.Name == "FirstRunDone").Kind);
    }

    [Fact]
    public void RangedDefaultsLieInsideTheirRange()
    {
        var settings = new AppSettings();
        foreach (var section in SettingsSchema.Sections)
        {
            var obj = section.GetSection(settings);
            foreach (var s in section.Settings.Where(s => s.Attribute.HasRange))
            {
                double v = Convert.ToDouble(s.GetValue(obj));
                Assert.InRange(v, s.Attribute.Min, s.Attribute.Max);
            }
        }
    }

    [Fact]
    public void ResetRestoresSectionDefaults()
    {
        var s = new AppSettings();
        s.Recording.GifFps = 25;
        SettingsSchema.FindSection("Recording")!.Reset(s);
        Assert.Equal(15, s.Recording.GifFps);
    }
}
