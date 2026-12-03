using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace CrispShot.Platform;

/// <summary>What a shortcut file holds that matters here.</summary>
public sealed class ShortcutInfo
{
    public ShortcutInfo(string target, string? appUserModelId)
    {
        Target = target;
        AppUserModelId = appUserModelId;
    }

    public string Target { get; }
    public string? AppUserModelId { get; }
}

/// <summary>
/// The opt-in Start menu entry (PLAN rule 5): <c>%APPDATA%\Microsoft\Windows\Start Menu\Programs\
/// CrispShot.lnk</c>, written only while the user has "Show in Start menu" on. The shortcut carries
/// the app's AppUserModelID, so the Start menu tile, the taskbar button and a pinned icon are one app.
/// Built with the shell's own ShellLink object (IShellLinkW, IPropertyStore, IPersistFile).
/// </summary>
public static class StartMenuShortcut
{
    /// <summary>The real Start menu location. Tests pass a folder of their own instead.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppInfo.Name + ".lnk");

    public static bool Exists(string path)
    {
        try
        {
            return File.Exists(path);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return false;
        }
    }

    /// <summary>True when the shortcut exists and starts this exe with this app's ID.</summary>
    public static bool IsCurrent(string path)
    {
        var info = Read(path);
        return info != null && string.Equals(info.Target, Paths.ExePath, StringComparison.OrdinalIgnoreCase) &&
               info.AppUserModelId == AppInfo.AppUserModelId;
    }

    /// <summary>Writes (or overwrites) the shortcut to <paramref name="target"/>.</summary>
    public static bool Create(string path, string target, string appUserModelId)
    {
        object? link = null;
        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            link = CreateLink();
            var shellLink = (IShellLinkW)link;
            Check(shellLink.SetPath(target), "SetPath");
            Check(shellLink.SetArguments(""), "SetArguments");
            Check(shellLink.SetWorkingDirectory(Path.GetDirectoryName(target) ?? ""), "SetWorkingDirectory");
            Check(shellLink.SetIconLocation(target, 0), "SetIconLocation");
            Check(shellLink.SetDescription(AppInfo.Name + ": screenshots, annotation and screen recording"), "SetDescription");

            var store = (IPropertyStore)link;
            var key = AppUserModelIdKey;
            var value = PropVariant.FromString(appUserModelId);
            try
            {
                Check(store.SetValue(ref key, ref value), "IPropertyStore.SetValue");
                Check(store.Commit(), "IPropertyStore.Commit");
            }
            finally
            {
                value.Clear();
            }
            ((IPersistFile)link).Save(path, true);
            Log.Info("Start menu shortcut written.");
            return true;
        }
        catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is InvalidCastException || ex is ArgumentException)
        {
            Log.Error("Could not write the Start menu shortcut.", ex);
            return false;
        }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>The target and AppUserModelID of a shortcut, or null when it is missing or unreadable.</summary>
    public static ShortcutInfo? Read(string path)
    {
        if (!Exists(path)) return null;
        object? link = null;
        try
        {
            link = CreateLink();
            ((IPersistFile)link).Load(path, StgmRead);
            var target = new StringBuilder(MaxPath);
            Check(((IShellLinkW)link).GetPath(target, target.Capacity, IntPtr.Zero, SlgpRawPath), "GetPath");

            string? id = null;
            var store = (IPropertyStore)link;
            var key = AppUserModelIdKey;
            var value = new PropVariant();
            try
            {
                if (store.GetValue(ref key, out value) >= 0) id = value.AsString();
            }
            finally
            {
                value.Clear();
            }
            return new ShortcutInfo(target.ToString(), id);
        }
        catch (Exception ex) when (ex is COMException || ex is IOException || ex is UnauthorizedAccessException ||
                                   ex is InvalidCastException || ex is ArgumentException)
        {
            Log.Warn("Could not read the Start menu shortcut.", ex);
            return null;
        }
        finally
        {
            if (link != null) Marshal.ReleaseComObject(link);
        }
    }

    public static bool Remove(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            Log.Info("Start menu shortcut removed.");
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Log.Error("Could not remove the Start menu shortcut.", ex);
            return false;
        }
    }

    /// <summary>Creates or removes the shortcut at <see cref="DefaultPath"/> for this exe.</summary>
    public static bool Set(bool enabled) =>
        enabled ? Create(DefaultPath, Paths.ExePath, AppInfo.AppUserModelId) : Remove(DefaultPath);

    /// <summary>Rewrites the shortcut when the exe has moved (or it lost its ID); leaves a missing
    /// shortcut missing.</summary>
    public static void RepairIfNeeded()
    {
        if (!PackageInfo.Edition.OffersStartMenuShortcut) return; // Windows provides the Start entry
        string path = DefaultPath;
        if (!Exists(path) || IsCurrent(path)) return;
        Log.Info("The Start menu shortcut points elsewhere; updating it to this copy.");
        Create(path, Paths.ExePath, AppInfo.AppUserModelId);
    }

    private const int MaxPath = 260;
    private const int StgmRead = 0;
    private const uint SlgpRawPath = 0x4;
    private static readonly Guid ShellLinkClsid = new Guid("00021401-0000-0000-C000-000000000046");

    // PKEY_AppUserModel_ID = {9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3}, 5 (propkey.h).
    private static PropertyKey AppUserModelIdKey => new PropertyKey(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    private static object CreateLink()
    {
        var type = Type.GetTypeFromCLSID(ShellLinkClsid, true)!;
        return Activator.CreateInstance(type)!;
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException(what + " failed", hr);
    }

    // shobjidl_core.h; vtable order matters, every method is listed.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        [PreserveSig] int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);
        [PreserveSig] int GetIDList(out IntPtr ppidl);
        [PreserveSig] int SetIDList(IntPtr pidl);
        [PreserveSig] int GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        [PreserveSig] int GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        [PreserveSig] int GetHotkey(out ushort pwHotkey);
        [PreserveSig] int SetHotkey(ushort wHotkey);
        [PreserveSig] int GetShowCmd(out int piShowCmd);
        [PreserveSig] int SetShowCmd(int iShowCmd);
        [PreserveSig] int GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        [PreserveSig] int Resolve(IntPtr hwnd, uint fFlags);
        [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    // propsys.h
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint cProps);
        [PreserveSig] int GetAt(uint iProp, out PropertyKey pkey);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant pv);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant propvar);
        [PreserveSig] int Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;

        public PropertyKey(Guid formatId, uint propertyId)
        {
            FormatId = formatId;
            PropertyId = propertyId;
        }
    }

    /// <summary>A PROPVARIANT holding a string (VT_LPWSTR). The native struct is 16 bytes on
    /// x86 and 24 on x64 with the value at offset 8; declaring 24 is safe for both.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        private const ushort VtLpwstr = 31;

        [FieldOffset(0)] private ushort _vt;
        [FieldOffset(8)] private IntPtr _pointer;

        public static PropVariant FromString(string value) =>
            new PropVariant { _vt = VtLpwstr, _pointer = Marshal.StringToCoTaskMemUni(value) };

        public string? AsString() => _vt == VtLpwstr && _pointer != IntPtr.Zero ? Marshal.PtrToStringUni(_pointer) : null;

        /// <summary>Frees the string (PropVariantClear uses CoTaskMemFree for VT_LPWSTR).</summary>
        public void Clear()
        {
            if (_vt != 0) PropVariantClear(ref this);
            _vt = 0;
            _pointer = IntPtr.Zero;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PropVariant pvar);
    }
}
