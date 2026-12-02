using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using Xunit;

namespace CrispShot.Tests.Guides;

public class GuidePackageTests
{
    private static byte[] Save(Guide g, IStepContent c)
    {
        using var ms = new MemoryStream();
        GuidePackage.Save(ms, g, c);
        return ms.ToArray();
    }

    private static Guide Load(byte[] zip, out IStepContent content)
    {
        using var ms = new MemoryStream(zip);
        return GuidePackage.Load(ms, out content);
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var e in entries)
            {
                using var s = z.CreateEntry(e.Name).Open();
                var b = Encoding.UTF8.GetBytes(e.Text);
                s.Write(b, 0, b.Length);
            }
        }
        return ms.ToArray();
    }

    [Fact]
    public void RoundTripsEveryField()
    {
        var (g, content, _) = GuideFixtures.Sample(GuideMode.TestEvidence);
        var loaded = Load(Save(g, content), out var c2);
        Assert.Equal(g.Title, loaded.Title);
        Assert.Equal(GuideMode.TestEvidence, loaded.Mode);
        Assert.Equal(g.Created, loaded.Created);
        Assert.Equal(DateTimeKind.Utc, loaded.Created.Kind);
        Assert.Equal(g.Tester, loaded.Tester);
        Assert.Equal(g.Environment, loaded.Environment);
        Assert.Equal(g.TestCase, loaded.TestCase);
        Assert.Equal(g.AlwaysHide, loaded.AlwaysHide);
        Assert.Equal(g.Steps.Count, loaded.Steps.Count);
        for (int i = 0; i < g.Steps.Count; i++)
        {
            var a = g.Steps[i];
            var b = loaded.Steps[i];
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Title, b.Title);
            Assert.Equal(a.Description, b.Description);
            Assert.Equal(a.Time, b.Time);
            Assert.Equal(a.IsNote, b.IsNote);
            Assert.Equal(a.ImageWidth, b.ImageWidth);
            Assert.Equal(a.ImageHeight, b.ImageHeight);
            Assert.Equal(a.Click, b.Click);
            Assert.Equal(a.Expected, b.Expected);
            Assert.Equal(a.Actual, b.Actual);
            Assert.Equal(a.Comment, b.Comment);
            Assert.Equal(a.Status, b.Status);
            Assert.Equal(content.GetPng(a.Id), c2.GetPng(b.Id));
            Assert.Equal(content.GetAnnotationsJson(a.Id), c2.GetAnnotationsJson(b.Id));
        }
        Assert.Equal(new PointI(120, 80), loaded.Steps[0].Click);
        Assert.Null(c2.GetPng("n1"));
    }

    [Fact]
    public void UsesTheDocumentedLayoutAndIsDeterministic()
    {
        var (g, content, _) = GuideFixtures.Sample(GuideMode.HowTo);
        var first = Save(g, content);
        Assert.Equal(first, Save(g, content));
        using var z = new ZipArchive(new MemoryStream(first), ZipArchiveMode.Read);
        Assert.Equal(new[]
        {
            "guide.json", "steps/001.png", "steps/001.annotations.json", "steps/003.png", "steps/003.annotations.json",
            "steps/004.png", "steps/004.annotations.json",
        }, z.Entries.Select(e => e.FullName));
        Assert.All(z.Entries, e => Assert.Equal(2000, e.LastWriteTime.Year));
    }

    [Fact]
    public void IgnoresUnknownFieldsAndEntries()
    {
        string json = "{\"format\":\"crispguide\",\"version\":1,\"title\":\"T\",\"future\":{\"x\":[1,2]},\"mode\":\"Sideways\"," +
                      "\"steps\":[{\"id\":\"a\",\"title\":\"One\",\"status\":\"Pass\",\"click\":[1,\"x\"],\"newThing\":true}," +
                      "\"junk\",{\"id\":\"a\",\"title\":\"Dup\"},{}]}";
        var g = Load(Zip(("guide.json", json), ("extra/readme.txt", "hi")), out var c);
        Assert.Equal("T", g.Title);
        Assert.Equal(GuideMode.HowTo, g.Mode);
        Assert.Equal(3, g.Steps.Count);
        Assert.Equal(StepStatus.Pass, g.Steps[0].Status);
        Assert.Null(g.Steps[0].Click);
        Assert.Equal("a", g.Steps[0].Id);
        Assert.NotEqual("a", g.Steps[1].Id);
        Assert.NotEqual("", g.Steps[2].Id);
        Assert.Null(c.GetPng("a"));
    }

    [Fact]
    public void MissingImageGivesAClearError()
    {
        string json = "{\"steps\":[{\"id\":\"a\"},{\"id\":\"b\",\"image\":\"steps/002.png\"}]}";
        var ex = Assert.Throws<GuidePackageException>(() => Load(Zip(("guide.json", json)), out _));
        Assert.Contains("step 2's image is missing", ex.Message);
    }

    [Theory]
    [InlineData("not a zip at all")]
    [InlineData("")]
    public void NotAZipGivesAClearError(string text)
    {
        var ex = Assert.Throws<GuidePackageException>(() => Load(Encoding.UTF8.GetBytes(text), out _));
        Assert.Contains("not a CrispShot guide", ex.Message);
    }

    [Fact]
    public void DamagedEntriesGiveClearErrors()
    {
        Assert.Contains("guide.json is missing", Assert.Throws<GuidePackageException>(() => Load(Zip(("other.json", "{}")), out _)).Message);
        Assert.Contains("not valid JSON", Assert.Throws<GuidePackageException>(() => Load(Zip(("guide.json", "{\"steps\":[")), out _)).Message);
        Assert.Contains("no guide", Assert.Throws<GuidePackageException>(() => Load(Zip(("guide.json", "[1]")), out _)).Message);
        Assert.Contains("newer version", Assert.Throws<GuidePackageException>(() => Load(Zip(("guide.json", "{\"version\":99}")), out _)).Message);
        Assert.Contains("not a CrispShot guide", Assert.Throws<GuidePackageException>(() => Load(Zip(("guide.json", "{\"format\":\"other\"}")), out _)).Message);
    }

    [Fact]
    public void CorruptCompressedDataGivesAClearError()
    {
        var (g, content, _) = GuideFixtures.Sample(GuideMode.HowTo);
        var bytes = Save(g, content);
        // guide.json is the first entry and is deflated: wreck its compressed bytes.
        int nameLen = bytes[26] | (bytes[27] << 8), extraLen = bytes[28] | (bytes[29] << 8);
        int data = 30 + nameLen + extraLen;
        for (int i = data; i < data + 40; i++) bytes[i] = 0xFF;
        Assert.Throws<GuidePackageException>(() => Load(bytes, out _));
    }

    [Fact]
    public void SaveRejectsDuplicateIds()
    {
        var g = new Guide();
        g.Steps.Add(new GuideStep { Id = "x" });
        g.Steps.Add(new GuideStep { Id = "x" });
        Assert.Throws<ArgumentException>(() => Save(g, new MemoryStepContent()));
    }
}
