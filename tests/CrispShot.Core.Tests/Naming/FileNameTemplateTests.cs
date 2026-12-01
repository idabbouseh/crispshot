using System;
using System.Collections.Generic;
using System.IO;
using CrispShot.Core.Naming;
using Xunit;

namespace CrispShot.Tests.Naming;

public class FileNameTemplateTests
{
    private static readonly FileNameContext Ctx = new FileNameContext
    {
        Time = new DateTime(2026, 5, 7, 14, 3, 9, 45),
        Width = 1280,
        Height = 720,
        Title = "Invoice: ACME <draft>?",
        Process = "EXCEL",
        Counter = 4,
    };

    [Fact]
    public void FormatsTheDefaultPattern() =>
        Assert.Equal("Screenshot 2026-05-07 140309", FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, Ctx));

    [Fact]
    public void FormatsEveryToken() =>
        Assert.Equal("26 02 PM 045 1280x720 #4 EXCEL Invoice_ ACME _draft__",
            FileNameTemplate.Format("{yy} {hh} {tt} {fff} {w}x{h} #{n} {process} {title}", Ctx));

    [Fact]
    public void UnknownTokensStayAndEmptyPatternUsesDefault()
    {
        Assert.Equal("a {nope} b", FileNameTemplate.Format("a {nope} b", Ctx));
        Assert.Equal("Screenshot 2026-05-07 140309", FileNameTemplate.Format("  ", Ctx));
        Assert.Equal("x{", FileNameTemplate.Format("x{", Ctx));
    }

    [Theory]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j")]
    [InlineData("  lots   of\tspace  ", "lots of space")]
    [InlineData("trailing dots...", "trailing dots")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("", "Screenshot")]
    [InlineData("...", "Screenshot")]
    [InlineData("line\r\nbreak\u0001", "line break_")]
    public void SanitizesNames(string input, string expected) => Assert.Equal(expected, FileNameTemplate.Sanitize(input));

    [Fact]
    public void SanitizeCapsLengthAndLongTitlesAreShortened()
    {
        Assert.Equal(FileNameTemplate.MaxNameLength, FileNameTemplate.Sanitize(new string('x', 500)).Length);
        var ctx = new FileNameContext { Title = new string('t', 200) };
        Assert.Equal(60, FileNameTemplate.Format("{title}", ctx).Length);
    }

    [Fact]
    public void MakeUniqueAppendsCounter()
    {
        var existing = new HashSet<string> { Path.Combine("dir", "a.png"), Path.Combine("dir", "a (2).png") };
        Assert.Equal(Path.Combine("dir", "b.png"), FileNameTemplate.MakeUnique(Path.Combine("dir", "b.png"), existing.Contains));
        Assert.Equal(Path.Combine("dir", "a (3).png"), FileNameTemplate.MakeUnique(Path.Combine("dir", "a.png"), existing.Contains));
    }

    [Fact]
    public void BuildSavePathUsesMonthFolderAndExtension()
    {
        string root = Path.Combine("root", "CrispShot");
        var ctx = new FileNameContext { Time = Ctx.Time };
        Assert.Equal(Path.Combine(root, "2026-05", "Screenshot 2026-05-07 140309.png"),
            FileNameTemplate.BuildSavePath(root, true, null, "png", ctx, _ => false));
        Assert.Equal(Path.Combine(root, "Recording 2026-05-07 140309.mp4"),
            FileNameTemplate.BuildSavePath(root, false, FileNameTemplate.DefaultRecordingPattern, ".mp4", ctx, _ => false));
    }

    [Fact]
    public void BuildSavePathFindsFreeCounterOrSuffix()
    {
        var existing = new HashSet<string> { Path.Combine("r", "Shot 1.png"), Path.Combine("r", "Shot 2.png"), Path.Combine("r", "Fixed.png") };
        var ctx = new FileNameContext();
        Assert.Equal(Path.Combine("r", "Shot 3.png"), FileNameTemplate.BuildSavePath("r", false, "Shot {n}", "png", ctx, existing.Contains));
        Assert.Equal(Path.Combine("r", "Fixed (2).png"), FileNameTemplate.BuildSavePath("r", false, "Fixed", "png", new FileNameContext(), existing.Contains));
    }
}
