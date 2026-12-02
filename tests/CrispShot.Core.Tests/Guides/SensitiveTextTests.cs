using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Ocr;
using Xunit;

namespace CrispShot.Tests.Guides;

public class SensitiveTextTests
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

    private static List<(SensitiveKind, string)> Find(string[] lines, params string[] terms) =>
        SensitiveText.Find(Words(lines), terms).Select(m => (m.Kind, m.Text)).ToList();

    [Fact]
    public void FindsEmails()
    {
        var found = Find(new[] { "Contact: jane.doe+tag@mail.example.co.uk, or bob@x.io." });
        Assert.Contains((SensitiveKind.Email, "jane.doe+tag@mail.example.co.uk"), found);
        Assert.Contains((SensitiveKind.Email, "bob@x.io"), found);
        Assert.DoesNotContain(Find(new[] { "not@an email @ here a@b" }), f => f.Item1 == SensitiveKind.Email);
    }

    [Theory]
    [InlineData("Call +44 20 7946 0958 now", "+44 20 7946 0958")]
    [InlineData("Phone (555) 123-4567", "(555) 123-4567")]
    [InlineData("Tel 555-123-4567.", "555-123-4567")]
    [InlineData("Tel 030.1234.5678", "030.1234.5678")]
    public void FindsPhoneNumbers(string line, string expected) =>
        Assert.Equal(new[] { (SensitiveKind.Phone, expected) }, Find(new[] { line }));

    [Theory]
    [InlineData("Order 123456 shipped", "123456")]
    [InlineData("IBAN DE89370400440532013000", null)]
    [InlineData("Card 4111 1111 1111 1111", "4111 1111 1111 1111")]
    [InlineData("Total 12,345,678", "12,345,678")]
    [InlineData("Account 9876543210", "9876543210")]
    public void FindsLongNumbers(string line, string? expected)
    {
        var found = Find(new[] { line });
        if (expected == null) Assert.Empty(found);
        else Assert.Equal(new[] { (SensitiveKind.LongNumber, expected) }, found);
    }

    [Theory]
    [InlineData("Due 2024-01-15 at 09:30:15")]
    [InlineData("Date 15/01/2024 time 9:30pm")]
    [InlineData("On 15.01.2024 and 1.2.24")]
    [InlineData("Short 12345 and 1234")]
    public void IgnoresDatesTimesAndShortNumbers(string line) => Assert.Empty(Find(new[] { line }));

    [Fact]
    public void WideGapSplitsNumbers()
    {
        // Two table columns of four digits each are not one eight-digit number.
        var words = new List<OcrWordBox> { new OcrWordBox("1234", 10, 10, 40, 18), new OcrWordBox("5678", 300, 10, 40, 18) };
        Assert.Empty(SensitiveText.Find(words, null));
    }

    [Fact]
    public void FindsTermsCaseInsensitiveAcrossWords()
    {
        var found = SensitiveText.Find(Words("Invoice for ACME corp, attn Project", "Acme", "acme corp again"), new[] { "Acme Corp", " ", "project" });
        var terms = found.Where(m => m.Kind == SensitiveKind.Term).ToList();
        Assert.Equal(new[] { "ACME corp", "Project", "acme corp" }, terms.Select(t => t.Text));
        Assert.Equal(2, terms[0].Boxes.Count);
        Assert.Single(terms[1].Boxes);
        // A term never spans two lines.
        Assert.DoesNotContain(terms, t => t.Text == "Acme");
    }

    [Fact]
    public void BoxesAreTheWordBoxesRoundedOutwards()
    {
        var words = new List<OcrWordBox>
        {
            new OcrWordBox("Mail", 10.2, 5.5, 30, 12.2),
            new OcrWordBox("a@b.com", 44.6, 5.9, 50.1, 12.0),
        };
        var m = Assert.Single(SensitiveText.Find(words, null));
        Assert.Equal(SensitiveKind.Email, m.Kind);
        Assert.Equal(RectI.FromLTRB(44, 5, 95, 18), m.Boxes[0]);
        Assert.Equal(m.Boxes[0], m.Bounds);
    }

    [Fact]
    public void GroupsWordsIntoLinesWhateverTheInputOrder()
    {
        var words = new List<OcrWordBox>
        {
            new OcrWordBox("Corp", 60, 52, 40, 18),
            new OcrWordBox("Acme", 10, 50, 40, 20),
            new OcrWordBox("other", 10, 10, 40, 18),
        };
        var lines = SensitiveText.GroupLines(words);
        Assert.Equal(2, lines.Count);
        Assert.Equal(new[] { "Acme", "Corp" }, lines[1].Select(w => w.Text));
        Assert.Single(SensitiveText.Find(words, new[] { "acme corp" }));
    }

    [Fact]
    public void ReplaceHidesMatchedTextInTitles()
    {
        var matches = SensitiveText.Find(Words("Mail jane@x.org about ACME Corp"), new[] { "acme corp" });
        Assert.Equal("Send to [hidden] for **[hidden]** and [hidden].",
            SensitiveText.Replace("Send to jane@x.org for **Acme Corp** and acme   corp.", matches));
        Assert.Equal("x $1 y", SensitiveText.ReplaceTexts("x secret y", new[] { "secret" }, "$1"));
        Assert.Equal("", SensitiveText.Replace(null, matches));
    }
}
