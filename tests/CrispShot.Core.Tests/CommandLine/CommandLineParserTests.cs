using CrispShot.Core.CommandLine;
using Xunit;

namespace CrispShot.Tests.CommandLine;

public class CommandLineParserTests
{
    [Theory]
    [InlineData("capture region", "capture.region")]
    [InlineData("Capture Window", "capture.window")]
    [InlineData("capture fullscreen", "capture.fullscreen")]
    [InlineData("capture scroll", "capture.scroll")]
    [InlineData("record", "tools.record")]
    [InlineData("OCR", "tools.ocr")]
    [InlineData("settings", "app.settings")]
    public void ParsesActionVerbs(string line, string actionId)
    {
        var r = CommandLineParser.Parse(line.Split(' '));
        Assert.Equal(CommandKind.Action, r.Kind);
        Assert.Equal(actionId, r.ActionId);
        Assert.Equal(actionId, CommandLineParser.Parse(r.ToArguments()).ActionId);
    }

    [Fact]
    public void EmptyMeansNone()
    {
        Assert.Equal(CommandKind.None, CommandLineParser.Parse(new string[0]).Kind);
        Assert.Equal(CommandKind.None, CommandLineParser.Parse(null).Kind);
        Assert.Equal(CommandKind.None, CommandLineParser.Parse(new[] { " " }).Kind);
    }

    [Fact]
    public void ParsesEditWithPathContainingSpaces()
    {
        var r = CommandLineParser.Parse(new[] { "edit", @"C:\My Shots\a.png" });
        Assert.Equal(CommandKind.Edit, r.Kind);
        Assert.Equal(@"C:\My Shots\a.png", r.FilePath);
        Assert.Equal(r.FilePath, CommandLineParser.Parse(r.ToArguments()).FilePath);
    }

    [Fact]
    public void ParsesSelfTest()
    {
        var r = CommandLineParser.Parse(new[] { "--selftest", "out dir", "--filter", "Clipboard" });
        Assert.Equal(CommandKind.SelfTest, r.Kind);
        Assert.Equal("out dir", r.SelfTestDir);
        Assert.Equal("Clipboard", r.SelfTestFilter);
        Assert.Null(CommandLineParser.Parse(new[] { "--selftest", "x" }).SelfTestFilter);
    }

    [Theory]
    [InlineData("capture")]
    [InlineData("capture everything")]
    [InlineData("edit")]
    [InlineData("edit a b")]
    [InlineData("--selftest")]
    [InlineData("--selftest dir --bogus")]
    [InlineData("hello")]
    public void RejectsInvalidInput(string line)
    {
        var r = CommandLineParser.Parse(line.Split(' '));
        Assert.Equal(CommandKind.Invalid, r.Kind);
        Assert.False(string.IsNullOrEmpty(r.Error));
    }
}
