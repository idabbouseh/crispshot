using System;
using System.Runtime.InteropServices;

namespace CrispShot.Platform;

/// <summary>The process's explicit AppUserModelID. Windows groups every window of a process with
/// the same ID under one taskbar button, ties the jump list to it, and "Pin to taskbar" on that
/// button relaunches the process's exe (or the Start menu shortcut carrying the same ID).</summary>
public static class AppIdentity
{
    /// <summary>Sets the ID. Must run before the first window exists, or that window keeps the
    /// default, exe-derived identity and gets a taskbar button of its own. The Store copy keeps
    /// the ID Windows gives its package, which its Start menu entry and taskbar pin carry; setting
    /// another one would split its windows from that entry.</summary>
    public static bool Apply()
    {
        if (PackageInfo.IsPackaged) return true;
        try
        {
            int hr = SetCurrentProcessExplicitAppUserModelID(AppInfo.AppUserModelId);
            if (hr >= 0) return true;
            Log.Warn("SetCurrentProcessExplicitAppUserModelID failed, HRESULT 0x" + hr.ToString("X8") + ".");
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
        {
            Log.Warn("The AppUserModelID API is not available.", ex);
        }
        return false;
    }

    /// <summary>The ID this process should carry: <see cref="AppInfo.AppUserModelId"/> for the
    /// portable copy, the package's ID for the Store copy.</summary>
    public static string Expected => PackageInfo.AppUserModelId ?? AppInfo.AppUserModelId;

    /// <summary>The ID in effect for this process: the explicit one when set, else the package's.</summary>
    public static string? Current
    {
        get
        {
            IntPtr text = IntPtr.Zero;
            try
            {
                if (GetCurrentProcessExplicitAppUserModelID(out text) < 0 || text == IntPtr.Zero) return PackageInfo.AppUserModelId;
                return Marshal.PtrToStringUni(text);
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
            {
                return null;
            }
            finally
            {
                // The shell allocates the string with CoTaskMemAlloc; the caller frees it.
                if (text != IntPtr.Zero) Marshal.FreeCoTaskMem(text);
            }
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appID);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int GetCurrentProcessExplicitAppUserModelID(out IntPtr appID);
}
