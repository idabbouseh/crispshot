using System;
using CrispShot.Core.Instances;
using Xunit;

namespace CrispShot.Tests.Instances;

public class TakeoverPolicyTests
{
    private static readonly Version Ours = new Version(0, 3, 0);
    private const string OurPath = @"C:\Users\a\Downloads\CrispShot.exe";

    [Theory]
    [InlineData("0.2.0.0", TakeoverDecision.TakeOver)]
    [InlineData("0.2.9", TakeoverDecision.TakeOver)]
    [InlineData("0.3.0.0", TakeoverDecision.ShowRunningCopy)]
    [InlineData("0.3", TakeoverDecision.ShowRunningCopy)]
    [InlineData("0.3.1", TakeoverDecision.ShowRunningCopy)]
    [InlineData("1.0.0", TakeoverDecision.ShowRunningCopy)]
    public void TakesOverOnlyFromOlderCopies(string theirs, TakeoverDecision expected) =>
        Assert.Equal(expected, TakeoverPolicy.Decide(Ours, OurPath, TakeoverPolicy.ParseVersion(theirs), @"C:\Tools\CrispShot.exe"));

    [Fact]
    public void UnknownRunningCopyIsLeftAlone()
    {
        Assert.Equal(TakeoverDecision.ShowRunningCopy, TakeoverPolicy.Decide(Ours, OurPath, null, @"C:\Tools\CrispShot.exe"));
        Assert.Equal(TakeoverDecision.ShowRunningCopy, TakeoverPolicy.Decide(Ours, OurPath, new Version(0, 2, 0), null));
        Assert.Equal(TakeoverDecision.ShowRunningCopy, TakeoverPolicy.Decide(Ours, OurPath, new Version(0, 2, 0), ""));
    }

    [Fact]
    public void RenamedOlderCopyIsStillAskedToExit() =>
        Assert.Equal(TakeoverDecision.TakeOver, TakeoverPolicy.Decide(Ours, OurPath, new Version(0, 2, 0), @"C:\Tools\CrispShot (1).exe"));

    [Theory]
    [InlineData(@"C:\Tools\CrispShot.exe", "0.2.0.0", true)]
    [InlineData(@"C:\Tools\crispshot.EXE", "0.1.0.0", true)]
    [InlineData(@"C:\Tools\CrispShot (1).exe", "0.2.0.0", false)]
    [InlineData(@"C:\Tools\Other.exe", "0.2.0.0", false)]
    [InlineData(@"C:\Tools\CrispShot.exe", "0.3.0.0", false)]
    [InlineData(@"C:\Tools\CrispShot.exe", "0.4.0.0", false)]
    [InlineData(@"C:\Tools\CrispShot.exe", "", false)]
    [InlineData("", "0.2.0.0", false)]
    public void EndsOnlySameNamedOlderCopies(string theirPath, string theirVersion, bool expected) =>
        Assert.Equal(expected, TakeoverPolicy.MayEndOldCopy(Ours, OurPath, TakeoverPolicy.ParseVersion(theirVersion), theirPath));

    [Theory]
    [InlineData("0.3.0", 0, 3, 0)]
    [InlineData("0.3.0+abc123", 0, 3, 0)]
    [InlineData(" 1.2.3.4 ", 1, 2, 3)]
    public void ParsesVersions(string text, int major, int minor, int build)
    {
        var v = TakeoverPolicy.ParseVersion(text);
        Assert.NotNull(v);
        Assert.Equal(major, v!.Major);
        Assert.Equal(minor, v.Minor);
        Assert.Equal(build, v.Build);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a version")]
    public void RejectsNonVersions(string? text) => Assert.Null(TakeoverPolicy.ParseVersion(text));
}
