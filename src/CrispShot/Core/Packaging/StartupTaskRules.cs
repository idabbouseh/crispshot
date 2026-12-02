namespace CrispShot.Core.Packaging;

/// <summary>Windows.ApplicationModel.StartupTaskState, by value (the app binds WinRT late).</summary>
public enum StartupTaskState
{
    Disabled = 0,
    DisabledByUser = 1,
    Enabled = 2,
    DisabledByPolicy = 3,
    EnabledByPolicy = 4,
}

/// <summary>
/// "Start with Windows" for the Microsoft Store (MSIX) copy. Windows owns the sign-in start of a
/// packaged app through the manifest's startup task; the app can only ask for it to be turned on
/// or off, and the user's or the organisation's choice wins.
/// </summary>
public static class StartupTaskRules
{
    /// <summary>The TaskId of the windows.startupTask extension in packaging/AppxManifest.xml.</summary>
    public const string TaskId = "CrispShotStartup";

    /// <summary>The app execution alias in packaging/AppxManifest.xml.</summary>
    public const string ExecutionAlias = "crispshot.exe";

    /// <summary>Windows.ApplicationModel.Activation.ActivationKind.StartupTask: the app was started
    /// at sign-in by its startup task.</summary>
    public const int StartupTaskActivationKind = 1020;

    public static bool IsOn(StartupTaskState state) =>
        state == StartupTaskState.Enabled || state == StartupTaskState.EnabledByPolicy;

    /// <summary>Why the app cannot move the task to <paramref name="wanted"/> from
    /// <paramref name="state"/>, in words for the user; null when it can (or already is there).</summary>
    public static string? BlockedReason(StartupTaskState state, bool wanted)
    {
        if (IsOn(state) == wanted) return null;
        switch (state)
        {
            case StartupTaskState.DisabledByUser:
                return "Starting " + AppInfo.Name + " at sign-in was turned off in Task Manager or in Settings > Apps > Startup. " +
                       "Windows only lets you turn it back on there.";
            case StartupTaskState.DisabledByPolicy:
                return "Your organisation's policy does not allow " + AppInfo.Name + " to start at sign-in.";
            case StartupTaskState.EnabledByPolicy:
                return "Your organisation's policy starts " + AppInfo.Name + " at sign-in, so it cannot be turned off here.";
            default:
                return null;
        }
    }
}
