using System;
using System.Runtime.InteropServices;

namespace CrispShot.Native;

internal static class Shell32
{
    private const string Dll = "shell32.dll";

    [DllImport(Dll, CharSet = CharSet.Unicode)]
    public static extern IntPtr ILCreateFromPath(string pszPath);

    [DllImport(Dll)]
    public static extern void ILFree(IntPtr pidl);

    [DllImport(Dll)]
    public static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr[]? apidl, uint dwFlags);
}
