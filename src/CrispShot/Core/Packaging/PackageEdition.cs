using CrispShot.Core.CommandLine;

namespace CrispShot.Core.Packaging;

/// <summary>Reads the result of kernel32 <c>GetCurrentPackageFullName</c> (PLAN 11.3).</summary>
public static class PackageDetection
{
    public const int ErrorSuccess = 0;
    public const int ErrorInsufficientBuffer = 122;
    /// <summary>APPMODEL_ERROR_NO_PACKAGE: the process has no package identity.</summary>
    public const int AppModelErrorNoPackage = 15700;

    /// <summary>True when the process runs with package identity: the call either filled the
    /// buffer or asked for a bigger one. Every other answer (no package, an unexpected error, a
    /// Windows without the API) means the portable exe.</summary>
    public static bool IsPackaged(int result) => result == ErrorSuccess || result == ErrorInsufficientBuffer;
}

/// <summary>What differs between the portable exe and the Microsoft Store (MSIX) package.</summary>
public sealed class EditionBehavior
{
    private EditionBehavior(bool packaged) => IsPackaged = packaged;

    public static readonly EditionBehavior Portable = new EditionBehavior(false);
    public static readonly EditionBehavior Store = new EditionBehavior(true);

    public static EditionBehavior For(bool packaged) => packaged ? Store : Portable;

    public bool IsPackaged { get; }

    /// <summary>"Start with Windows" uses the manifest's StartupTask, never the HKCU Run value.</summary>
    public bool UsesStartupTask => IsPackaged;

    /// <summary>The HKCU Run value may be read, written and repaired.</summary>
    public bool UsesRunKey => !IsPackaged;

    /// <summary>The "Show in Start menu" setting and the main window's offer. Windows adds the
    /// Start entry for an installed package.</summary>
    public bool OffersStartMenuShortcut => !IsPackaged;

    /// <summary>A newer copy asks an older running portable copy to exit. The Store client
    /// updates the package, so the packaged app never replaces another copy.</summary>
    public bool TakesOverOlderCopies => !IsPackaged;

    /// <summary>A settings.json next to the exe is used. The install folder is read-only.</summary>
    public bool AllowsPortableSettings => !IsPackaged;

    /// <summary>A relative captures folder is relative to the exe folder (portable use); the
    /// packaged app resolves it against the Pictures folder instead.</summary>
    public bool RelativeCaptureFolderBesideExe => !IsPackaged;

    /// <summary>The process sets its own AppUserModelID. A package already has one (the package
    /// family name plus the app id), and overriding it would split the taskbar button from the
    /// Start entry.</summary>
    public bool SetsExplicitAppUserModelId => !IsPackaged;

    /// <summary>Shown in About and Settings, or null for the portable exe.</summary>
    public string? EditionLabel => IsPackaged ? "Microsoft Store edition" : null;
}

/// <summary>Windows.ApplicationModel.StartupTaskState values.</summary>
public enum StartupTaskState
{
    Disabled = 0,
    DisabledByUser = 1,
    Enabled = 2,
    DisabledByPolicy = 3,
    EnabledByPolicy = 4,
}

/// <summary>How the "Start with Windows" switch looks for a StartupTask state.</summary>
public sealed class StartupToggleState
{
    public StartupToggleState(bool isOn, bool canChange, string? explanation)
    {
        IsOn = isOn;
        CanChange = canChange;
        Explanation = explanation;
    }

    public bool IsOn { get; }

    /// <summary>False when only Windows settings or policy can change it: the switch is disabled.</summary>
    public bool CanChange { get; }

    /// <summary>One line under a disabled switch, or null.</summary>
    public string? Explanation { get; }

    public static StartupToggleState Describe(StartupTaskState state)
    {
        switch (state)
        {
            case StartupTaskState.Enabled:
                return new StartupToggleState(true, true, null);
            case StartupTaskState.DisabledByUser:
                return new StartupToggleState(false, false,
                    "Turned off in Windows. To turn it on, open Settings > Apps > Startup (or Task Manager > Startup apps) and switch " + AppInfo.Name + " on.");
            case StartupTaskState.DisabledByPolicy:
                return new StartupToggleState(false, false, "Your organization's policy does not allow " + AppInfo.Name + " to start with Windows.");
            case StartupTaskState.EnabledByPolicy:
                return new StartupToggleState(true, false, "Your organization's policy starts " + AppInfo.Name + " with Windows.");
            default:
                return new StartupToggleState(false, true, null);
        }
    }

    /// <summary>The switch when the startup task cannot be read at all.</summary>
    public static StartupToggleState Unavailable(string reason) =>
        new StartupToggleState(false, false, "Windows did not report the startup setting: " + reason);

    /// <summary>A raw state number from Windows; unknown values count as off and changeable.</summary>
    public static StartupTaskState FromRaw(int value) =>
        value >= 0 && value <= 4 ? (StartupTaskState)value : StartupTaskState.Disabled;
}

/// <summary>Start-up decisions for the packaged app.</summary>
public static class PackagedLaunch
{
    /// <summary>Windows.ApplicationModel.Activation.ActivationKind.StartupTask.</summary>
    public const int StartupTaskActivationKind = 1020;

    /// <summary>A StartupTask start has no command line (the Run value passed <c>--autostart</c>),
    /// so the activation kind marks it as a sign-in start: stay in the tray.</summary>
    public static CommandLineRequest Adjust(CommandLineRequest request, bool packaged, int? activationKind)
    {
        if (!packaged || request.Kind != CommandKind.None || request.StartedAtSignIn) return request;
        return activationKind == StartupTaskActivationKind ? CommandLineRequest.None(startedAtSignIn: true) : request;
    }
}
