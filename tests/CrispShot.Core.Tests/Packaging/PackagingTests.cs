using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CrispShot.Core.Packaging;
using Xunit;

namespace CrispShot.Tests.Packaging;

public class StartupTaskRulesTests
{
    [Theory]
    [InlineData(StartupTaskState.Enabled, true)]
    [InlineData(StartupTaskState.EnabledByPolicy, true)]
    [InlineData(StartupTaskState.Disabled, false)]
    [InlineData(StartupTaskState.DisabledByUser, false)]
    [InlineData(StartupTaskState.DisabledByPolicy, false)]
    public void IsOn(StartupTaskState state, bool on) => Assert.Equal(on, StartupTaskRules.IsOn(state));

    [Theory]
    [InlineData(StartupTaskState.Disabled, true)]
    [InlineData(StartupTaskState.Enabled, false)]
    public void TheAppCanSwitchATaskItControls(StartupTaskState state, bool wanted) =>
        Assert.Null(StartupTaskRules.BlockedReason(state, wanted));

    [Theory]
    [InlineData(StartupTaskState.Enabled, true)]
    [InlineData(StartupTaskState.DisabledByUser, false)]
    [InlineData(StartupTaskState.DisabledByPolicy, false)]
    [InlineData(StartupTaskState.EnabledByPolicy, true)]
    public void NothingIsBlockedWhenAlreadyThere(StartupTaskState state, bool wanted) =>
        Assert.Null(StartupTaskRules.BlockedReason(state, wanted));

    [Fact]
    public void TheUsersChoiceIsExplained() =>
        Assert.Contains("Task Manager", StartupTaskRules.BlockedReason(StartupTaskState.DisabledByUser, true));

    [Theory]
    [InlineData(StartupTaskState.DisabledByPolicy, true)]
    [InlineData(StartupTaskState.EnabledByPolicy, false)]
    public void PolicyIsExplained(StartupTaskState state, bool wanted) =>
        Assert.Contains("policy", StartupTaskRules.BlockedReason(state, wanted));

    [Fact]
    public void StateValuesMatchWindows()
    {
        // Windows.ApplicationModel.StartupTaskState: the app converts the WinRT enum by value.
        Assert.Equal(0, (int)StartupTaskState.Disabled);
        Assert.Equal(1, (int)StartupTaskState.DisabledByUser);
        Assert.Equal(2, (int)StartupTaskState.Enabled);
        Assert.Equal(3, (int)StartupTaskState.DisabledByPolicy);
        Assert.Equal(4, (int)StartupTaskState.EnabledByPolicy);
    }
}

/// <summary>packaging/AppxManifest.xml agrees with the code that relies on it.</summary>
public class AppxManifestTests
{
    private static readonly XNamespace Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
    private static readonly XNamespace Uap3 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/3";
    private static readonly XNamespace Uap5 = "http://schemas.microsoft.com/appx/manifest/uap/windows10/5";
    private static readonly XNamespace Desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";
    private static readonly XNamespace Rescap = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "CrispShot.sln"))) dir = dir.Parent;
        Assert.True(dir != null, "CrispShot.sln not found above " + AppContext.BaseDirectory);
        return dir!.FullName;
    }

    private static XDocument Manifest() => XDocument.Load(Path.Combine(RepoRoot(), "packaging", "AppxManifest.xml"));

    [Fact]
    public void StartupTaskIdMatchesTheCode()
    {
        var task = Manifest().Descendants(Uap5 + "StartupTask").Single();
        Assert.Equal(StartupTaskRules.TaskId, (string?)task.Attribute("TaskId"));
        Assert.Equal("false", (string?)task.Attribute("Enabled"));
    }

    [Fact]
    public void ExecutionAliasMatchesTheCode()
    {
        var alias = Manifest().Descendants(Desktop + "ExecutionAlias").Single();
        Assert.Equal(StartupTaskRules.ExecutionAlias, (string?)alias.Attribute("Alias"));
    }

    [Fact]
    public void EverythingStartsTheOneExe()
    {
        var doc = Manifest();
        var app = doc.Descendants(Foundation + "Application").Single();
        Assert.Equal("CrispShot.exe", (string?)app.Attribute("Executable"));
        Assert.Equal("Windows.FullTrustApplication", (string?)app.Attribute("EntryPoint"));
        foreach (var ext in doc.Descendants().Where(e => e.Name.LocalName == "Extension"))
            Assert.Equal("CrispShot.exe", (string?)ext.Attribute("Executable"));
        Assert.Contains(doc.Descendants(Rescap + "Capability"), c => (string?)c.Attribute("Name") == "runFullTrust");
    }

    [Fact]
    public void EveryLogoTheManifestNamesExists()
    {
        var doc = Manifest();
        var assets = Directory.GetFiles(Path.Combine(RepoRoot(), "packaging", "Assets")).Select(Path.GetFileName).ToList();
        var logos = doc.Descendants().Attributes().Where(a => a.Name.LocalName.EndsWith("Logo", StringComparison.Ordinal)).Select(a => a.Value)
            .Concat(doc.Descendants(Foundation + "Logo").Select(e => e.Value)).ToList();
        Assert.NotEmpty(logos);
        foreach (var logo in logos)
        {
            // Assets\Square44x44Logo.png resolves through resources.pri to Square44x44Logo.scale-100.png and its siblings.
            string stem = Path.GetFileNameWithoutExtension(logo.Replace('\\', '/'));
            Assert.Contains(stem + ".scale-100.png", assets);
            Assert.Contains(stem + ".scale-200.png", assets);
        }
    }

    [Fact]
    public void OnlyTheExpectedTokensAreLeftForThePackagingScript()
    {
        string text = File.ReadAllText(Path.Combine(RepoRoot(), "packaging", "AppxManifest.xml"));
        var tokens = System.Text.RegularExpressions.Regex.Matches(text, @"\$[A-Za-z]+\$").Cast<System.Text.RegularExpressions.Match>()
            .Select(m => m.Value).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "$Architecture$", "$IdentityName$", "$Publisher$", "$PublisherDisplayName$", "$Version$" }, tokens);
    }
}
