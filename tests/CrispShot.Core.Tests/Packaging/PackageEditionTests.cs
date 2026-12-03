using CrispShot.Core.CommandLine;
using CrispShot.Core.Packaging;
using Xunit;

namespace CrispShot.Tests.Packaging;

public class PackageEditionTests
{
    [Theory]
    [InlineData(0, true)]      // ERROR_SUCCESS (the buffer was big enough)
    [InlineData(122, true)]    // ERROR_INSUFFICIENT_BUFFER (the first call, with no buffer)
    [InlineData(15700, false)] // APPMODEL_ERROR_NO_PACKAGE
    [InlineData(87, false)]    // ERROR_INVALID_PARAMETER: unexpected, so treated as portable
    [InlineData(-1, false)]
    public void DetectsPackageFromGetCurrentPackageFullName(int result, bool packaged) =>
        Assert.Equal(packaged, PackageDetection.IsPackaged(result));

    [Fact]
    public void PortableKeepsItsBehaviour()
    {
        var e = EditionBehavior.For(false);
        Assert.Same(EditionBehavior.Portable, e);
        Assert.False(e.IsPackaged);
        Assert.True(e.UsesRunKey);
        Assert.False(e.UsesStartupTask);
        Assert.True(e.OffersStartMenuShortcut);
        Assert.True(e.TakesOverOlderCopies);
        Assert.True(e.AllowsPortableSettings);
        Assert.True(e.RelativeCaptureFolderBesideExe);
        Assert.True(e.SetsExplicitAppUserModelId);
        Assert.Null(e.EditionLabel);
    }

    [Fact]
    public void StorePackageSwitchesEveryPortableBehaviourOff()
    {
        var e = EditionBehavior.For(true);
        Assert.Same(EditionBehavior.Store, e);
        Assert.True(e.IsPackaged);
        Assert.True(e.UsesStartupTask);
        Assert.False(e.UsesRunKey);
        Assert.False(e.OffersStartMenuShortcut);
        Assert.False(e.TakesOverOlderCopies);
        Assert.False(e.AllowsPortableSettings);
        Assert.False(e.RelativeCaptureFolderBesideExe);
        Assert.False(e.SetsExplicitAppUserModelId);
        Assert.Equal("Microsoft Store edition", e.EditionLabel);
    }

    [Theory]
    [InlineData(StartupTaskState.Disabled, false, true, false)]
    [InlineData(StartupTaskState.Enabled, true, true, false)]
    [InlineData(StartupTaskState.DisabledByUser, false, false, true)]
    [InlineData(StartupTaskState.DisabledByPolicy, false, false, true)]
    [InlineData(StartupTaskState.EnabledByPolicy, true, false, true)]
    public void StartupTaskStateDrivesTheSwitch(StartupTaskState state, bool on, bool canChange, bool explained)
    {
        var t = StartupToggleState.Describe(state);
        Assert.Equal(on, t.IsOn);
        Assert.Equal(canChange, t.CanChange);
        Assert.Equal(explained, t.Explanation != null);
        if (t.Explanation != null) Assert.DoesNotContain("\n", t.Explanation);
    }

    [Fact]
    public void DisabledByUserPointsToWindowsSettings() =>
        Assert.Contains("Settings > Apps > Startup", StartupToggleState.Describe(StartupTaskState.DisabledByUser).Explanation);

    [Fact]
    public void DisabledByPolicyMentionsPolicy() =>
        Assert.Contains("policy", StartupToggleState.Describe(StartupTaskState.DisabledByPolicy).Explanation);

    [Theory]
    [InlineData(0, StartupTaskState.Disabled)]
    [InlineData(1, StartupTaskState.DisabledByUser)]
    [InlineData(2, StartupTaskState.Enabled)]
    [InlineData(3, StartupTaskState.DisabledByPolicy)]
    [InlineData(4, StartupTaskState.EnabledByPolicy)]
    [InlineData(9, StartupTaskState.Disabled)]
    [InlineData(-3, StartupTaskState.Disabled)]
    public void RawStatesMapToTheEnum(int raw, StartupTaskState expected) => Assert.Equal(expected, StartupToggleState.FromRaw(raw));

    [Fact]
    public void UnavailableStartupTaskIsDisabledWithReason()
    {
        var t = StartupToggleState.Unavailable("boom");
        Assert.False(t.IsOn);
        Assert.False(t.CanChange);
        Assert.Contains("boom", t.Explanation);
    }

    [Fact]
    public void StartupTaskActivationIsASignInStart()
    {
        var adjusted = PackagedLaunch.Adjust(CommandLineRequest.None(), packaged: true, activationKind: PackagedLaunch.StartupTaskActivationKind);
        Assert.True(adjusted.StartedAtSignIn);
        Assert.Equal(LaunchAction.TrayOnly, LaunchPolicy.Decide(adjusted));
    }

    [Fact]
    public void OtherStartsAreUnchanged()
    {
        var none = CommandLineRequest.None();
        Assert.Same(none, PackagedLaunch.Adjust(none, packaged: true, activationKind: 0)); // ActivationKind.Launch
        Assert.Same(none, PackagedLaunch.Adjust(none, packaged: true, activationKind: null));
        Assert.Same(none, PackagedLaunch.Adjust(none, packaged: false, activationKind: PackagedLaunch.StartupTaskActivationKind));
        var action = CommandLineRequest.ForAction("capture.region");
        Assert.Same(action, PackagedLaunch.Adjust(action, packaged: true, activationKind: PackagedLaunch.StartupTaskActivationKind));
        Assert.Equal(LaunchAction.ShowMainWindow, LaunchPolicy.Decide(PackagedLaunch.Adjust(none, true, 0)));
    }
}
