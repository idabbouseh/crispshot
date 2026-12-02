using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CrispShot.Native;

internal static class Kernel32
{
    private const string Dll = "kernel32.dll";

    [DllImport(Dll, SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [DllImport(Dll, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport(Dll, CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageName(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    /// <summary>Returned by the package identity functions when the process has no package.</summary>
    public const int APPMODEL_ERROR_NO_PACKAGE = 15700;
    public const int APPMODEL_ERROR_NO_APPLICATION = 15703;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;

    [DllImport(Dll, CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int GetCurrentPackageFamilyName(ref uint packageFamilyNameLength, StringBuilder? packageFamilyName);

    [DllImport(Dll, CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern int GetCurrentApplicationUserModelId(ref uint applicationUserModelIdLength, StringBuilder? applicationUserModelId);
}
