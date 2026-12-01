using System;
using System.IO;
using System.Runtime.InteropServices;
using CrispShot.Platform;
using WinForms = System.Windows.Forms;

namespace CrispShot.Features.Settings;

/// <summary>The modern Windows folder picker (IFileOpenDialog with FOS_PICKFOLDERS), falling back
/// to the WinForms FolderBrowserDialog when the COM dialog cannot be created or used.</summary>
internal static class FolderPicker
{
    /// <summary>Shows the picker modally. Returns the chosen file-system folder, or null when cancelled.</summary>
    public static string? Pick(IntPtr owner, string? initialFolder, string title)
    {
        try
        {
            return PickModern(owner, initialFolder, title);
        }
        catch (Exception ex)
        {
            Log.Warn("The modern folder picker failed; using the classic one.", ex);
            return PickClassic(owner, initialFolder, title);
        }
    }

    /// <summary>Creates and configures the dialog; returns null when the user cancels and throws
    /// on any other failure.</summary>
    internal static string? PickModern(IntPtr owner, string? initialFolder, string title, Action<ShellInterop.IFileOpenDialog>? whileOpen = null)
    {
        var dialog = ShellInterop.CreateFileOpenDialog();
        try
        {
            Configure(dialog, initialFolder, title);
            whileOpen?.Invoke(dialog);
            int hr = dialog.Show(owner);
            if (hr == ShellInterop.HRESULT_CANCELLED) return null;
            ShellInterop.Check(hr, "IFileDialog.Show");
            ShellInterop.Check(dialog.GetResult(out var item), "IFileDialog.GetResult");
            try
            {
                return ShellInterop.GetFileSystemPath(item);
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    internal static void Configure(ShellInterop.IFileOpenDialog dialog, string? initialFolder, string title)
    {
        ShellInterop.Check(dialog.GetOptions(out uint options), "IFileDialog.GetOptions");
        options |= ShellInterop.FOS_PICKFOLDERS | ShellInterop.FOS_FORCEFILESYSTEM | ShellInterop.FOS_PATHMUSTEXIST | ShellInterop.FOS_NOCHANGEDIR;
        ShellInterop.Check(dialog.SetOptions(options), "IFileDialog.SetOptions");
        ShellInterop.Check(dialog.SetTitle(title), "IFileDialog.SetTitle");
        string? start = ExistingFolder(initialFolder);
        if (start == null) return;
        var folder = ShellInterop.TryCreateItem(start);
        if (folder == null) return;
        try
        {
            // SetFolder, not SetDefaultFolder: the folder already in the setting should win over
            // the dialog's memory of the last folder.
            int hr = dialog.SetFolder(folder);
            if (hr < 0) Log.Warn("IFileDialog.SetFolder failed with 0x" + hr.ToString("X8"));
        }
        finally
        {
            Marshal.ReleaseComObject(folder);
        }
    }

    private static string? ExistingFolder(string? path)
    {
        try
        {
            string? p = string.IsNullOrWhiteSpace(path) ? null : Environment.ExpandEnvironmentVariables(path!.Trim());
            while (!string.IsNullOrEmpty(p) && !Directory.Exists(p)) p = Path.GetDirectoryName(p);
            return string.IsNullOrEmpty(p) ? null : p;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? PickClassic(IntPtr owner, string? initialFolder, string title)
    {
        try
        {
            using var dialog = new WinForms.FolderBrowserDialog
            {
                Description = title,
                ShowNewFolderButton = true,
                SelectedPath = ExistingFolder(initialFolder) ?? "",
            };
            var result = owner != IntPtr.Zero ? dialog.ShowDialog(new OwnerWindow(owner)) : dialog.ShowDialog();
            return result == WinForms.DialogResult.OK && dialog.SelectedPath.Length > 0 ? dialog.SelectedPath : null;
        }
        catch (Exception ex)
        {
            Log.Error("The classic folder picker failed too.", ex);
            return null;
        }
    }

    private sealed class OwnerWindow : WinForms.IWin32Window
    {
        public OwnerWindow(IntPtr handle) => Handle = handle;

        public IntPtr Handle { get; }
    }
}

/// <summary>Hand-declared shell COM interop for the folder picker. Method order follows
/// shobjidl_core.h exactly: IModalWindow, then IFileDialog, then IFileOpenDialog (COM interop
/// does not inherit vtables, so every slot is re-declared). Unused slots keep their real
/// signature shape with IntPtr arguments so the vtable offsets stay right.</summary>
internal static class ShellInterop
{
    public const uint FOS_NOCHANGEDIR = 0x8;
    public const uint FOS_PICKFOLDERS = 0x20;
    public const uint FOS_FORCEFILESYSTEM = 0x40;
    public const uint FOS_PATHMUSTEXIST = 0x800;
    public const uint SIGDN_FILESYSPATH = 0x80058000;
    /// <summary>HRESULT_FROM_WIN32(ERROR_CANCELLED).</summary>
    public const int HRESULT_CANCELLED = unchecked((int)0x800704C7);

    public static readonly Guid CLSID_FileOpenDialog = new Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    public static readonly Guid IID_IShellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOpenDialog
    {
        // IModalWindow
        [PreserveSig] int Show(IntPtr hwndOwner);

        // IFileDialog
        [PreserveSig] int SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        [PreserveSig] int SetFileTypeIndex(uint iFileType);
        [PreserveSig] int GetFileTypeIndex(out uint piFileType);
        [PreserveSig] int Advise(IntPtr pfde, out uint pdwCookie);
        [PreserveSig] int Unadvise(uint dwCookie);
        [PreserveSig] int SetOptions(uint fos);
        [PreserveSig] int GetOptions(out uint pfos);
        [PreserveSig] int SetDefaultFolder(IShellItem psi);
        [PreserveSig] int SetFolder(IShellItem psi);
        [PreserveSig] int GetFolder(out IShellItem ppsi);
        [PreserveSig] int GetCurrentSelection(out IShellItem ppsi);
        [PreserveSig] int SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        [PreserveSig] int GetFileName(out IntPtr pszName);
        [PreserveSig] int SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
        [PreserveSig] int SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
        [PreserveSig] int SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
        [PreserveSig] int GetResult(out IShellItem ppsi);
        [PreserveSig] int AddPlace(IShellItem psi, int fdap);
        [PreserveSig] int SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
        [PreserveSig] int Close(int hr);
        [PreserveSig] int SetClientGuid(ref Guid guid);
        [PreserveSig] int ClearClientData();
        [PreserveSig] int SetFilter(IntPtr pFilter);

        // IFileOpenDialog
        [PreserveSig] int GetResults(out IntPtr ppenum);
        [PreserveSig] int GetSelectedItems(out IntPtr ppsai);
    }

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

    public static IFileOpenDialog CreateFileOpenDialog()
    {
        var type = Type.GetTypeFromCLSID(CLSID_FileOpenDialog, throwOnError: true)!;
        object instance = Activator.CreateInstance(type)!;
        if (instance is IFileOpenDialog dialog) return dialog;
        Marshal.ReleaseComObject(instance);
        throw new InvalidCastException("FileOpenDialog does not implement IFileOpenDialog.");
    }

    public static IShellItem? TryCreateItem(string path)
    {
        var iid = IID_IShellItem;
        int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
        if (hr >= 0 && item != null) return item;
        Log.Warn("SHCreateItemFromParsingName failed with 0x" + hr.ToString("X8"));
        return null;
    }

    public static string GetFileSystemPath(IShellItem item)
    {
        Check(item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr name), "IShellItem.GetDisplayName");
        try
        {
            return Marshal.PtrToStringUni(name) ?? throw new InvalidOperationException("The folder has no file-system path.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(name);
        }
    }

    public static void Check(int hr, string what)
    {
        if (hr < 0) throw new COMException(what + " failed with 0x" + hr.ToString("X8"), hr);
    }
}
