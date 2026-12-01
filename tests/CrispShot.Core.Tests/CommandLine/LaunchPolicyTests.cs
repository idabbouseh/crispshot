using CrispShot.Core.CommandLine;
using Xunit;

namespace CrispShot.Tests.CommandLine;

public class LaunchPolicyTests
{
    private static LaunchAction Decide(params string[] args) => LaunchPolicy.Decide(CommandLineParser.Parse(args));

    [Fact]
    public void NoArgumentsShowsTheMainWindow() => Assert.Equal(LaunchAction.ShowMainWindow, Decide());

    [Theory]
    [InlineData("--autostart")]
    [InlineData("--AUTOSTART")]
    public void SignInStartStaysInTheTray(string flag)
    {
        var r = CommandLineParser.Parse(new[] { flag });
        Assert.Equal(CommandKind.None, r.Kind);
        Assert.True(r.StartedAtSignIn);
        Assert.Equal(LaunchAction.TrayOnly, LaunchPolicy.Decide(r));
    }

    [Fact]
    public void SignInFlagSurvivesForwarding()
    {
        var forwarded = CommandLineParser.Parse(CommandLineParser.Parse(new[] { "--autostart" }).ToArguments());
        Assert.Equal(LaunchAction.TrayOnly, LaunchPolicy.Decide(forwarded));
        Assert.Empty(CommandLineRequest.None().ToArguments());
    }

    [Theory]
    [InlineData("capture", "region")]
    [InlineData("record")]
    [InlineData("edit", "a.png")]
    [InlineData("nonsense")]
    public void VerbsRunTheCommand(params string[] args) => Assert.Equal(LaunchAction.RunCommand, Decide(args));

    [Fact]
    public void SelfTestOpensNoWindow() => Assert.Equal(LaunchAction.TrayOnly, Decide("--selftest", "out"));
}

public class AutostartCommandTests
{
    private const string Exe = @"C:\Tools\Crisp Shot\CrispShot.exe";

    [Fact]
    public void BuildQuotesThePathAndAddsTheFlag()
    {
        string command = AutostartCommand.Build(Exe);
        Assert.Equal("\"" + Exe + "\" --autostart", command);
        Assert.True(AutostartCommand.HasAutostartFlag(command));
        Assert.True(AutostartCommand.PointsTo(command, Exe.ToUpperInvariant()));
    }

    [Fact]
    public void OldEntryWithoutTheFlagIsRecognised()
    {
        string old = "\"" + Exe + "\"";
        Assert.False(AutostartCommand.HasAutostartFlag(old));
        Assert.True(AutostartCommand.PointsTo(old, Exe));
        Assert.Equal(Exe, AutostartCommand.GetPath(old));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(@"C:\a.exe", @"C:\a.exe")]
    [InlineData("\"C:\\b c\\a.exe\" --autostart", @"C:\b c\a.exe")]
    [InlineData("\"C:\\unterminated.exe", @"C:\unterminated.exe")]
    public void GetPathReadsTheProgram(string? command, string? expected) => Assert.Equal(expected, AutostartCommand.GetPath(command));

    [Fact]
    public void OtherCopyDoesNotPointHere() => Assert.False(AutostartCommand.PointsTo(AutostartCommand.Build(@"D:\Other\CrispShot.exe"), Exe));
}
