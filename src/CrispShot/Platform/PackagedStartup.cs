using System;
using CrispShot.Core.Packaging;

namespace CrispShot.Platform;

/// <summary>
/// "Start with Windows" for the Microsoft Store copy: the windows.startupTask extension in the
/// package manifest (Windows.ApplicationModel.StartupTask), bound late like the OCR engine. A
/// packaged app's writes to the HKCU Run key are virtualised and never reach Windows, so the
/// portable copy's Run value cannot be used.
/// </summary>
internal static class PackagedStartup
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The task's state, or null when it cannot be read (logged).</summary>
    public static StartupTaskState? ReadState()
    {
        try
        {
            object task = GetTask(out _);
            return (StartupTaskState)Convert.ToInt32(task.GetType().GetProperty("State")!.GetValue(task));
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read the startup task.", WinRt.Unwrap(ex));
            return null;
        }
    }

    public static bool IsEnabled => ReadState() is StartupTaskState state && StartupTaskRules.IsOn(state);

    /// <summary>Asks Windows to turn the task on or off. False, with a reason for the user when
    /// there is one, when Windows keeps it as it is.</summary>
    public static bool Set(bool enabled, out string? blockedReason)
    {
        blockedReason = null;
        try
        {
            object task = GetTask(out Type taskType);
            var state = (StartupTaskState)Convert.ToInt32(taskType.GetProperty("State")!.GetValue(task));
            if (StartupTaskRules.IsOn(state) == enabled) return true;
            blockedReason = StartupTaskRules.BlockedReason(state, enabled);
            if (blockedReason != null)
            {
                Log.Warn("Windows keeps the startup task " + state + ".");
                return false;
            }
            if (enabled)
            {
                object operation = WinRt.Method(taskType, "RequestEnableAsync", 0).Invoke(task, null)!;
                var stateType = WinRt.Type("Windows.ApplicationModel.StartupTaskState");
                state = (StartupTaskState)Convert.ToInt32(WinRt.Await(operation, stateType, Timeout));
            }
            else
            {
                WinRt.Method(taskType, "Disable", 0).Invoke(task, null);
                state = (StartupTaskState)Convert.ToInt32(taskType.GetProperty("State")!.GetValue(task));
            }
            bool ok = StartupTaskRules.IsOn(state) == enabled;
            if (ok) Log.Info("Start with Windows " + (enabled ? "enabled" : "disabled") + " (startup task).");
            else
            {
                blockedReason = StartupTaskRules.BlockedReason(state, enabled);
                Log.Warn("The startup task is " + state + " after asking for " + (enabled ? "on." : "off."));
            }
            return ok;
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the startup task.", WinRt.Unwrap(ex));
            return false;
        }
    }

    /// <summary>True when Windows started this process at sign-in through the startup task. A
    /// packaged startup task passes no arguments, so this takes the place of <c>--autostart</c>.</summary>
    public static bool WasStartedAtSignIn()
    {
        try
        {
            var appInstance = WinRt.Type("Windows.ApplicationModel.AppInstance");
            object? args = WinRt.Method(appInstance, "GetActivatedEventArgs", 0).Invoke(null, null);
            if (args == null) return false;
            var argsInterface = WinRt.Type("Windows.ApplicationModel.Activation.IActivatedEventArgs");
            int kind = Convert.ToInt32(WinRt.Property(argsInterface, "Kind").GetValue(args));
            return kind == StartupTaskRules.StartupTaskActivationKind;
        }
        catch (Exception ex)
        {
            // Without the answer the app starts as if opened by the user: the main window shows.
            Log.Warn("Could not read how Windows started the app.", WinRt.Unwrap(ex));
            return false;
        }
    }

    private static object GetTask(out Type taskType)
    {
        taskType = WinRt.Type("Windows.ApplicationModel.StartupTask");
        object operation = WinRt.Method(taskType, "GetAsync", 1).Invoke(null, new object[] { StartupTaskRules.TaskId })!;
        return WinRt.Await(operation, taskType, Timeout)
               ?? throw new InvalidOperationException("The package declares no startup task " + StartupTaskRules.TaskId + ".");
    }
}
