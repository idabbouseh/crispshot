namespace CrispShot.Core.CommandLine;

/// <summary>What the app shows for a command line.</summary>
public enum LaunchAction
{
    /// <summary>Nothing beyond the tray icon (started by Windows at sign-in).</summary>
    TrayOnly,
    /// <summary>Show and activate the main window.</summary>
    ShowMainWindow,
    /// <summary>Run the command (an action verb, edit, or report an invalid command line).</summary>
    RunCommand,
}

/// <summary>Decides what a start of the exe shows. The answer is the same whether this process
/// is the first instance (the tray icon appears as well) or the running instance receiving a
/// second start's arguments.</summary>
public static class LaunchPolicy
{
    public static LaunchAction Decide(CommandLineRequest request)
    {
        switch (request.Kind)
        {
            case CommandKind.None:
                // A sign-in start stays in the tray. Every other start without arguments (a
                // double-click, the pinned taskbar button, the Start menu) means "show me the
                // app", whether or not it is already running.
                return request.StartedAtSignIn ? LaunchAction.TrayOnly : LaunchAction.ShowMainWindow;
            case CommandKind.SelfTest:
                return LaunchAction.TrayOnly;
            default:
                return LaunchAction.RunCommand;
        }
    }
}
