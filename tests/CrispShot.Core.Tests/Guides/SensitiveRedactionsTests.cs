using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Ocr;
using Xunit;

namespace CrispShot.Tests.Guides;

public class SensitiveRedactionsTests
{
    /// <summary>Lays words out on lines: each word 10 px per character, 4 px apart, lines 30 px apart.</summary>
    private static List<OcrWordBox> Words(params string[] lines)
    {
        var words = new List<OcrWordBox>();
        for (int l = 0; l < lines.Length; l++)
        {
            double x = 10;
            foreach (var w in lines[l].Split(' '))
            {
                words.Add(new OcrWordBox(w, x, 20 + l * 30, w.Length * 10, 18));
                x += w.Length * 10 + 4;
            }
        }
        return words;
    }

    [Fact]
    public void EmailPhoneAndLongNumberWordsGetAPaddedBoxEach()
    {
        var words = Words("Mail anna.berg@example.com today", "Call +1 425 555 0142 or quote 48213977");

        var plan = SensitiveRedactions.Plan(words, null, null, 1000, 200);

        var email = words.Single(w => w.Text.Contains("@"));
        Assert.Contains(new RectI((int)email.X - 2, (int)email.Y - 2, (int)email.Width + 4, (int)email.Height + 4), plan);
        Assert.True(plan.Count >= 3, "expected the email, the phone words and the long number, got " + plan.Count);
        Assert.DoesNotContain(plan, r => r.X < 20 && r.Y < 30);
    }

    [Fact]
    public void NothingSensitiveGivesNoBoxes()
    {
        Assert.Empty(SensitiveRedactions.Plan(Words("Click Save to finish the task"), null, null, 800, 100));
    }

    [Fact]
    public void AlwaysHideTermsAreCovered()
    {
        var plan = SensitiveRedactions.Plan(Words("Project Bluefin starts soon"), new[] { "Bluefin" }, null, 800, 100);

        Assert.Single(plan);
    }

    [Fact]
    public void WordsAlreadyUnderARedactionAreSkipped()
    {
        var words = Words("Mail anna.berg@example.com today");
        var email = words.Single(w => w.Text.Contains("@"));
        var cover = new RectI((int)email.X - 5, (int)email.Y - 5, (int)email.Width + 10, (int)email.Height + 10);

        Assert.Empty(SensitiveRedactions.Plan(words, null, new[] { cover }, 1000, 100));
    }

    [Fact]
    public void BoxesStayInsideTheImageAndAreNotRepeated()
    {
        var words = new List<OcrWordBox> { new OcrWordBox("48213977", 0, 0, 80, 18), new OcrWordBox("48213977", 0, 0, 80, 18) };

        var plan = SensitiveRedactions.Plan(words, null, null, 50, 10);

        Assert.Equal(new[] { new RectI(0, 0, 50, 10) }, plan);
    }
}
