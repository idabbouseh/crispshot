using System;
using System.Linq;
using CrispShot.Core.Settings;
using Xunit;

namespace CrispShot.Tests.Settings;

public class WhatsNewTests
{
    [Fact]
    public void AnUpdateFromAnOlderVersionShowsTheNote()
    {
        // 0.4.x had no seen version at all.
        var release = WhatsNew.ToShow("0.5.0", "", firstRunDone: true);

        Assert.NotNull(release);
        Assert.Equal("0.5.0", release!.Version);
    }

    [Fact]
    public void AFreshInstallShowsNoNote() =>
        Assert.Null(WhatsNew.ToShow("0.5.0", "", firstRunDone: false));

    [Theory]
    [InlineData("0.5.0")]
    [InlineData("0.6.0")]
    [InlineData("0.5.0.0")]
    public void ANoteAlreadyClosedForThisOrANewerVersionStaysClosed(string seen) =>
        Assert.Null(WhatsNew.ToShow("0.5.0", seen, firstRunDone: true));

    [Fact]
    public void AnOlderSeenVersionShowsTheNewNote() =>
        Assert.NotNull(WhatsNew.ToShow("0.5.0", "0.4.1", firstRunDone: true));

    [Theory]
    [InlineData("0.5.1")]
    [InlineData("1.0.0")]
    public void AnUpdateThatSkipsAVersionWithANoteStillShowsIt(string current) =>
        Assert.Equal("0.5.0", WhatsNew.ToShow(current, "0.4.1", firstRunDone: true)?.Version);

    [Fact]
    public void ALaterVersionWithoutANoteShowsNothingOnceTheLastNoteWasSeen() =>
        Assert.Null(WhatsNew.ToShow("0.5.1", "0.5.0", firstRunDone: true));

    [Fact]
    public void AVersionOlderThanEveryNoteShowsNothing() =>
        Assert.Null(WhatsNew.ToShow("0.4.1", "", firstRunDone: true));

    [Theory]
    [InlineData("")]
    [InlineData("not a version")]
    [InlineData("1")]
    public void AnUnreadableCurrentVersionShowsNothing(string current) =>
        Assert.Null(WhatsNew.ToShow(current, "", firstRunDone: true));

    [Fact]
    public void AnUnreadableSeenVersionCountsAsNoneSeen() =>
        Assert.NotNull(WhatsNew.ToShow("0.5.0", "garbage", firstRunDone: true));

    [Theory]
    [InlineData("0.5.0", 0, 5, 0)]
    [InlineData(" 0.5.0 ", 0, 5, 0)]
    [InlineData("0.5.0.0", 0, 5, 0)]
    [InlineData("0.5.0-beta", 0, 5, 0)]
    [InlineData("0.5.0+abc", 0, 5, 0)]
    public void ParsesThreePartVersions(string text, int major, int minor, int patch)
    {
        Assert.True(WhatsNew.TryParse(text, out var version));
        Assert.Equal(new Version(major, minor, patch), version);
    }

    [Fact]
    public void ReleasesAreValidNewestFirstAndNotEmpty()
    {
        var versions = WhatsNew.Releases.Select(r =>
        {
            Assert.True(WhatsNew.TryParse(r.Version, out var v), r.Version);
            Assert.NotEmpty(r.Items);
            Assert.All(r.Items, item => Assert.False(string.IsNullOrWhiteSpace(item)));
            return v;
        }).ToList();

        Assert.Equal(versions.OrderByDescending(v => v), versions);
        Assert.Equal(versions.Count, versions.Distinct().Count());
    }

    [Fact]
    public void TextIsOneBulletPerItem()
    {
        var release = new WhatsNewRelease("1.0.0", new[] { "One", "Two" });

        Assert.Equal("• One\n• Two", release.Text);
    }
}
