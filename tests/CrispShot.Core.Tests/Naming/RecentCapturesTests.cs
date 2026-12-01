using System;
using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Naming;
using Xunit;

namespace CrispShot.Tests.Naming;

public class RecentCapturesTests
{
    private static KeyValuePair<string, DateTime> F(string path, int minute) =>
        new KeyValuePair<string, DateTime>(path, new DateTime(2026, 12, 1, 10, minute, 0, DateTimeKind.Utc));

    [Fact]
    public void NewestImagesFirstAndRecordingsLeftOut()
    {
        var files = new[]
        {
            F(@"c:\s\a.png", 1), F(@"c:\s\2026-12\b.JPG", 5), F(@"c:\s\rec.mp4", 9), F(@"c:\s\rec.gif", 8),
            F(@"c:\s\c.jpeg", 3), F(@"c:\s\notes.txt", 7),
        };
        Assert.Equal(new[] { @"c:\s\2026-12\b.JPG", @"c:\s\c.jpeg", @"c:\s\a.png" }, RecentCaptures.Newest(files));
    }

    [Fact]
    public void TakesAtMostTheCount()
    {
        var files = Enumerable.Range(0, 20).Select(i => F(@"c:\s\" + i.ToString("00") + ".png", i));
        var newest = RecentCaptures.Newest(files);
        Assert.Equal(RecentCaptures.DefaultCount, newest.Count);
        Assert.Equal(@"c:\s\19.png", newest[0]);
        Assert.Empty(RecentCaptures.Newest(files, 0));
    }

    [Fact]
    public void NewestCapturesIncludeRecordings()
    {
        var files = new[] { F(@"c:\s\a.png", 1), F(@"c:\s\rec.mp4", 9), F(@"c:\s\rec.gif", 8), F(@"c:\s\notes.txt", 7) };
        Assert.Equal(new[] { @"c:\s\rec.mp4", @"c:\s\rec.gif", @"c:\s\a.png" }, RecentCaptures.NewestCaptures(files));
        Assert.True(RecentCaptures.IsRecording(@"c:\s\REC.MP4"));
        Assert.False(RecentCaptures.IsRecording(@"c:\s\a.png"));
    }
}
