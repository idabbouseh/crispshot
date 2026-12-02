using System.Linq;
using CrispShot.Core.Guides;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class GuideSettingsTests
{
    [Fact]
    public void AlwaysHideIsOneTermPerLineTrimmedWithoutDuplicates()
    {
        var s = new GuideSettings { AlwaysHide = "  Contoso \r\n\r\nPRJ-4711\nContoso\n   \n" };
        Assert.Equal(new[] { "Contoso", "PRJ-4711" }, s.AlwaysHideTerms());
        Assert.Empty(GuideSettings.SplitTerms(null));
    }

    [Fact]
    public void AlwaysHideUsesTheMultilineEditor()
    {
        var section = SettingsSchema.FindSection("Guides")!;
        Assert.Equal(SettingKind.MultilineText, section.Settings.Single(x => x.Name == nameof(GuideSettings.AlwaysHide)).Kind);
        Assert.Equal(SettingKind.Choice, section.Settings.Single(x => x.Name == nameof(GuideSettings.DefaultMode)).Kind);
    }

    [Fact]
    public void GuideSettingsRoundTrip()
    {
        var settings = new AppSettings();
        settings.Guides.AlwaysHide = "a\nb";
        settings.Guides.DefaultMode = GuideMode.TestEvidence;
        settings.Guides.DefaultScope = GuideStepScope.FullScreen;
        settings.Guides.OpenAfterExport = false;
        var back = SettingsSerializer.FromJson(SettingsSerializer.ToJson(settings));
        Assert.Equal("a\nb", back.Guides.AlwaysHide);
        Assert.Equal(GuideMode.TestEvidence, back.Guides.DefaultMode);
        Assert.Equal(GuideStepScope.FullScreen, back.Guides.DefaultScope);
        Assert.False(back.Guides.OpenAfterExport);
        Assert.True(new AppSettings().Guides.ClickMarker);
    }
}
