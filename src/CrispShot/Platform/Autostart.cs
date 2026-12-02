using System;
using CrispShot.Core.CommandLine;
using Microsoft.Win32;

namespace CrispShot.Platform;

/// <summary>"Start with Windows": the HKCU Run value for the portable exe (PLAN rule 5: written only
/// when the user turns it on), or the package's startup task for the Microsoft Store copy.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string ValueName => AppInfo.Name;

    /// <summary>Portable copy: true when the Run value exists (it may point at an older copy of the
    /// exe; see <see cref="RegisteredCommand"/>). Store copy: true when the startup task is on.</summary>
    public static bool IsEnabled => PackageInfo.IsPackaged ? PackagedStartup.IsEnabled : RegisteredCommand != null;

    /// <summary>Why the last <see cref="Set"/> was refused, in words for the user, when Windows
    /// gave a reason (the Store copy's startup task was turned off by the user or by policy).</summary>
    public static string? LastBlockedReason { get; private set; }

    public static string? RegisteredCommand
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, false);
                return key?.GetValue(ValueName) as string;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not read the autostart registry value.", ex);
                return null;
            }
        }
    }

    /// <summary>The quoted exe path plus <c>--autostart</c>, so a sign-in start stays in the tray.</summary>
    public static string ExpectedCommand => AutostartCommand.Build(Paths.ExePath);

    /// <summary>The Run value when it starts a different copy of the app, else null. For the Store
    /// copy any Run value belongs to a portable copy, which then also starts at sign-in.</summary>
    public static string? OtherCopyCommand
    {
        get
        {
            string? command = RegisteredCommand;
            if (command == null) return null;
            return PackageInfo.IsPackaged || !AutostartCommand.PointsTo(command, Paths.ExePath) ? command : null;
        }
    }

    /// <summary>Rewrites a Run value that starts this exe without <c>--autostart</c> (written by
    /// v0.1), which would otherwise open the main window at every sign-in. An entry for another
    /// copy is left alone; the settings page explains that one.</summary>
    public static void RepairIfNeeded()
    {
        if (PackageInfo.IsPackaged) return;
        string? command = RegisteredCommand;
        if (command == null || !AutostartCommand.PointsTo(command, Paths.ExePath) || AutostartCommand.HasAutostartFlag(command)) return;
        Log.Info("Adding the sign-in argument to the Start with Windows entry.");
        Set(true);
    }

    /// <summary>After this copy took over from an older one: an existing entry that starts the
    /// older copy is pointed at this exe. Nothing is added when there is no entry.</summary>
    public static void PointAtThisExe()
    {
        // The Store copy never writes the Run value (Windows would virtualise the write).
        if (PackageInfo.IsPackaged) return;
        string? command = RegisteredCommand;
        if (command == null || (AutostartCommand.PointsTo(command, Paths.ExePath) && AutostartCommand.HasAutostartFlag(command))) return;
        Log.Info("Pointing the Start with Windows entry at this copy after taking over.");
        Set(true);
    }

    public static bool Set(bool enabled)
    {
        LastBlockedReason = null;
        if (PackageInfo.IsPackaged)
        {
            bool ok = PackagedStartup.Set(enabled, out string? reason);
            LastBlockedReason = reason;
            return ok;
        }
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return false;
            if (enabled) key.SetValue(ValueName, ExpectedCommand, RegistryValueKind.String);
            else if (key.GetValue(ValueName) != null) key.DeleteValue(ValueName, false);
            Log.Info("Start with Windows " + (enabled ? "enabled." : "disabled."));
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the autostart registry value.", ex);
            return false;
        }
    }
}
