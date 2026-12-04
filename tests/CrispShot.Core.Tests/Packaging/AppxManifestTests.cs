using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using CrispShot.Core.Json;
using CrispShot.Packaging;
using CrispShot.Tests.Guards;
using Xunit;

namespace CrispShot.Tests.Packaging;

/// <summary>The Store manifest that tools/make-msix.ps1 renders (PLAN 11.3).</summary>
public class AppxManifestTests
{
    private const string Name = "A4Labs.CrispShot";
    private const string Publisher = "CN=12345678-90AB-CDEF-1234-567890ABCDEF";

    private static string Repo => CoreSourceGuardTests.FindRepoRoot() ?? throw new InvalidOperationException("Repository not found.");

    private static string Template => File.ReadAllText(Path.Combine(Repo, "packaging", "AppxManifest.template.xml"));

    private static XmlDocument Load(string xml)
    {
        var doc = new XmlDocument();
        doc.LoadXml(xml);
        return doc;
    }

    private static XmlNamespaceManager Ns(XmlDocument doc)
    {
        var ns = new XmlNamespaceManager(doc.NameTable);
        ns.AddNamespace("f", AppxManifestRenderer.FoundationNs);
        ns.AddNamespace("uap", AppxManifestRenderer.UapNs);
        ns.AddNamespace("uap3", AppxManifestRenderer.Uap3Ns);
        ns.AddNamespace("desktop", AppxManifestRenderer.DesktopNs);
        ns.AddNamespace("rescap", AppxManifestRenderer.RescapNs);
        return ns;
    }

    [Theory]
    [InlineData("0.4.1", "0.4.1.0")]
    [InlineData("1.2", "1.2.0.0")]
    [InlineData("0.5.0-beta.2", "0.5.0.0")]
    [InlineData("2.10.3+abc123", "2.10.3.0")]
    [InlineData("1.2.3.4", "1.2.3.0")]
    [InlineData(" 01.02.03 ", "1.2.3.0")]
    public void PackageVersionEndsInZero(string app, string expected) => Assert.Equal(expected, AppxManifestRenderer.PackageVersion(app));

    [Theory]
    [InlineData("")]
    [InlineData("v1.2.3")]
    [InlineData("1")]
    [InlineData("1.70000.0")]
    public void PackageVersionRejectsUnusableVersions(string app) => Assert.Throws<ArgumentException>(() => AppxManifestRenderer.PackageVersion(app));

    [Fact]
    public void RendersIdentityAndVersion()
    {
        string xml = AppxManifestRenderer.Render(Template, Name, Publisher, "A4 Labs", "0.4.1");
        var doc = Load(xml);
        var ns = Ns(doc);
        var identity = (XmlElement)doc.SelectSingleNode("/f:Package/f:Identity", ns)!;
        Assert.Equal(Name, identity.GetAttribute("Name"));
        Assert.Equal(Publisher, identity.GetAttribute("Publisher"));
        Assert.Equal("0.4.1.0", identity.GetAttribute("Version"));
        Assert.Equal("A4 Labs", doc.SelectSingleNode("/f:Package/f:Properties/f:PublisherDisplayName", ns)!.InnerText);
        Assert.Equal("CrispShot", doc.SelectSingleNode("/f:Package/f:Properties/f:DisplayName", ns)!.InnerText);
        Assert.DoesNotContain("{{", xml);
        Assert.Empty(AppxManifestRenderer.Validate(xml));
    }

    [Fact]
    public void EscapesValuesForXml()
    {
        string xml = AppxManifestRenderer.Render(Template, Name, "CN=\"A4 Labs, LLC\"", "A4 Labs & <Friends>", "1.0.0");
        var doc = Load(xml);
        var ns = Ns(doc);
        Assert.Equal("CN=\"A4 Labs, LLC\"", ((XmlElement)doc.SelectSingleNode("/f:Package/f:Identity", ns)!).GetAttribute("Publisher"));
        Assert.Equal("A4 Labs & <Friends>", doc.SelectSingleNode("/f:Package/f:Properties/f:PublisherDisplayName", ns)!.InnerText);
    }

    [Theory]
    [InlineData("ab", Publisher)]
    [InlineData("A4 Labs.CrispShot", Publisher)]
    [InlineData(Name, "12345678-90AB-CDEF-1234-567890ABCDEF")]
    [InlineData(Name, "")]
    public void RejectsInvalidIdentity(string name, string publisher) =>
        Assert.Throws<ArgumentException>(() => AppxManifestRenderer.Render(Template, name, publisher, "A4 Labs", "0.4.1"));

    [Fact]
    public void OnlyCapabilityIsRunFullTrust()
    {
        var doc = Load(AppxManifestRenderer.Render(Template, Name, Publisher, "A4 Labs", "0.4.1"));
        var caps = doc.SelectSingleNode("/f:Package/f:Capabilities", Ns(doc))!.ChildNodes.OfType<XmlElement>().ToList();
        var only = Assert.Single(caps);
        Assert.Equal(AppxManifestRenderer.RescapNs, only.NamespaceURI);
        Assert.Equal("runFullTrust", only.GetAttribute("Name"));
        // Nothing that could reach the network or a device, anywhere in the manifest.
        string withoutComments = Regex.Replace(Template, "<!--.*?-->", "", RegexOptions.Singleline);
        Assert.DoesNotMatch(new Regex("internetClient|privateNetwork|DeviceCapability|webcam|microphone|location", RegexOptions.IgnoreCase), withoutComments);
    }

    [Fact]
    public void ValidateCatchesExtraCapability()
    {
        string xml = AppxManifestRenderer.Render(Template, Name, Publisher, "A4 Labs", "0.4.1")
            .Replace("<rescap:Capability Name=\"runFullTrust\" />", "<rescap:Capability Name=\"runFullTrust\" /><Capability Name=\"internetClient\" />");
        Assert.Contains(AppxManifestRenderer.Validate(xml), p => p.Contains("runFullTrust"));
    }

    [Fact]
    public void FullTrustDesktopAppWithStartupTaskAndAlias()
    {
        var doc = Load(AppxManifestRenderer.Render(Template, Name, Publisher, "A4 Labs", "0.4.1"));
        var ns = Ns(doc);
        var app = (XmlElement)doc.SelectSingleNode("/f:Package/f:Applications/f:Application", ns)!;
        Assert.Equal("Windows.FullTrustApplication", app.GetAttribute("EntryPoint"));
        Assert.Equal("CrispShot.exe", app.GetAttribute("Executable"));

        var task = (XmlElement)app.SelectSingleNode("f:Extensions/desktop:Extension[@Category='windows.startupTask']/desktop:StartupTask", ns)!;
        Assert.Equal("CrispShotStartup", task.GetAttribute("TaskId"));
        Assert.Equal("false", task.GetAttribute("Enabled"));
        Assert.Equal("CrispShot", task.GetAttribute("DisplayName"));

        var alias = (XmlElement)app.SelectSingleNode("f:Extensions/uap3:Extension[@Category='windows.appExecutionAlias']/uap3:AppExecutionAlias/desktop:ExecutionAlias", ns)!;
        Assert.Equal("crispshot.exe", alias.GetAttribute("Alias"));

        var family = (XmlElement)doc.SelectSingleNode("/f:Package/f:Dependencies/f:TargetDeviceFamily", ns)!;
        Assert.Equal("Windows.Desktop", family.GetAttribute("Name"));
        Assert.Equal("10.0.17763.0", family.GetAttribute("MinVersion"));
        Assert.Equal("en-us", ((XmlElement)doc.SelectSingleNode("/f:Package/f:Resources/f:Resource", ns)!).GetAttribute("Language"));

        var visual = (XmlElement)app.SelectSingleNode("uap:VisualElements", ns)!;
        Assert.Equal("CrispShot", visual.GetAttribute("DisplayName"));
        Assert.Matches("^#[0-9A-Fa-f]{6}$", visual.GetAttribute("BackgroundColor"));
    }

    /// <summary>Every image the manifest names is one tools/make-icon.py --store writes.</summary>
    [Fact]
    public void ReferencedAssetsAreGenerated()
    {
        string script = File.ReadAllText(Path.Combine(Repo, "tools", "make-icon.py"));
        var referenced = Regex.Matches(Template, @"Assets\\(\w+)\.png").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("Square44x44Logo", referenced);
        Assert.Contains("StoreLogo", referenced);
        foreach (string asset in referenced) Assert.Contains("\"" + asset + "\"", script);
    }

    [Fact]
    public void CommittedIdentityRendersAndIsMarkedPlaceholder()
    {
        var json = (JsonObject)JsonText.Parse(File.ReadAllText(Path.Combine(Repo, "packaging", "identity.json")))!;
        string Get(string key) => json.TryGetValue(key, out var v) ? (string)v! : throw new InvalidOperationException(key + " missing");
        string props = File.ReadAllText(Path.Combine(Repo, "Directory.Build.props"));
        string version = Regex.Match(props, "<Version>([^<]+)</Version>").Groups[1].Value;

        string xml = AppxManifestRenderer.Render(Template, Get("name"), Get("publisher"), Get("publisherDisplayName"), version);
        Assert.Empty(AppxManifestRenderer.Validate(xml));
        Assert.Equal("A4 Labs", Get("publisherDisplayName"));
        // Until the owner pastes the Partner Center values, the identity says so.
        Assert.Equal(Get("name").Contains("PLACEHOLDER"), AppxManifestRenderer.IsPlaceholder(Get("name"), Get("publisher")));
        Assert.True(AppxManifestRenderer.IsPlaceholder("A4Labs.CrispShot-PLACEHOLDER", Publisher));
        Assert.False(AppxManifestRenderer.IsPlaceholder(Name, Publisher));
    }
}
