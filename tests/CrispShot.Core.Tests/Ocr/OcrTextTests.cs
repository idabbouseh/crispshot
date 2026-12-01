using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Ocr;
using Xunit;

namespace CrispShot.Tests.Ocr;

public class OcrTextTests
{
    // A line of words laid out left to right from x, each 10 px per character plus a 6 px space.
    private static OcrLineBox Line(double x, double y, string text, double height = 20)
    {
        var words = text.Split(' ').Select(w =>
        {
            var box = new OcrWordBox(w, x, y, w.Length * 10, height);
            x += w.Length * 10 + 6;
            return box;
        });
        return new OcrLineBox(words.ToList());
    }

    [Fact]
    public void JoinsWordsAndLines()
    {
        string text = OcrTextAssembler.Assemble(new[] { Line(10, 10, "Hello world"), Line(10, 36, "second line") });
        Assert.Equal("Hello world\nsecond line", text);
    }

    [Fact]
    public void WideVerticalGapStartsAParagraph()
    {
        string text = OcrTextAssembler.Assemble(new[] { Line(10, 10, "First"), Line(10, 36, "still first"), Line(10, 90, "Second") });
        Assert.Equal("First\nstill first\n\nSecond", text);
    }

    [Fact]
    public void LinesOnOneRowAreJoinedLeftToRight()
    {
        // The engine reports the value before the label; geometry puts them back in order.
        var lines = new[] { Line(300, 12, "42.00"), Line(10, 10, "Total amount"), Line(10, 36, "Next row") };
        Assert.Equal("Total amount\t42.00\nNext row", OcrTextAssembler.Assemble(lines));
    }

    [Fact]
    public void CloseLinesOnOneRowGetASpace()
    {
        var lines = new[] { Line(10, 10, "split"), Line(70, 10, "line") };
        Assert.Equal("split line", OcrTextAssembler.Assemble(lines));
    }

    [Fact]
    public void RowsAreSortedTopToBottom()
    {
        var lines = new[] { Line(10, 60, "bottom"), Line(10, 10, "top"), Line(10, 35, "middle") };
        Assert.Equal("top\nmiddle\nbottom", OcrTextAssembler.Assemble(lines));
    }

    [Fact]
    public void CjkWordsAreJoinedWithoutSpaces()
    {
        Assert.Equal("日本語のテキスト", OcrTextAssembler.JoinWords(new[] { "日本語", "の", "テキスト" }));
        Assert.Equal("Windows 11 の設定", OcrTextAssembler.JoinWords(new[] { "Windows", "11", "の", "設定" }));
    }

    [Fact]
    public void LinesWithoutWordsUseTheirText()
    {
        var lines = new[] { Line(10, 10, "boxed"), new OcrLineBox(Enumerable.Empty<OcrWordBox>(), " plain text ") };
        Assert.Equal("boxed\nplain text", OcrTextAssembler.Assemble(lines));
    }

    [Fact]
    public void EmptyInputGivesEmptyText()
    {
        Assert.Equal("", OcrTextAssembler.Assemble(Enumerable.Empty<OcrLineBox>()));
        Assert.Equal("", OcrTextAssembler.Assemble(new[] { new OcrLineBox(new[] { new OcrWordBox("", 0, 0, 5, 5) }) }));
    }

    [Fact]
    public void ComparisonIgnoresCaseSpacingAndPunctuation()
    {
        Assert.Equal("helloworld42", OcrTextComparison.Normalize("Hello,  World 42!"));
        Assert.Equal(1.0, OcrTextComparison.Similarity("The QUICK fox", "the quick\nfox."));
        Assert.True(OcrTextComparison.Similarity("The quick brown fox", "The quiek brovvn fox") > 0.8);
        Assert.True(OcrTextComparison.Similarity("The quick brown fox", "nothing alike") < 0.5);
    }

    [Theory]
    [InlineData(400, 200, true, 2600, 2.0)]
    [InlineData(400, 200, false, 2600, 1.0)]
    [InlineData(1500, 200, true, 2600, 1.0)]
    [InlineData(5200, 1000, true, 2600, 0.5)]
    [InlineData(300, 300, true, 0, 2.0)]
    public void ChoosesTheScale(int w, int h, bool upscale, int max, double expected)
    {
        Assert.Equal(expected, OcrScaling.ChooseScale(w, h, upscale, max), 6);
    }

    [Fact]
    public void PlacesBelowThenAboveThenBeside()
    {
        var work = new RectI(0, 0, 1920, 1040);
        var size = new SizeI(300, 200);
        Assert.Equal(new RectI(100, 508, 300, 200), AnchoredPlacement.Place(new RectI(100, 100, 400, 400), size, work, 8));
        Assert.Equal(new RectI(100, 492, 300, 200), AnchoredPlacement.Place(new RectI(100, 700, 400, 300), size, work, 8));
        Assert.Equal(new RectI(508, 20, 300, 200), AnchoredPlacement.Place(new RectI(100, 20, 400, 1000), size, work, 8));
        // Clamped to the right edge of the work area.
        Assert.Equal(new RectI(1620, 508, 300, 200), AnchoredPlacement.Place(new RectI(1800, 100, 100, 400), size, work, 8));
        // Nothing fits outside a full-screen region: inside, bottom centre.
        Assert.Equal(new RectI(810, 832, 300, 200), AnchoredPlacement.Place(work, size, work, 8));
    }
}
