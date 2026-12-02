using System;
using System.IO;
using System.Text;
using CrispShot.Native;

namespace CrispShot.Platform;

/// <summary>
/// Whether this process runs from an MSIX package (installed from the Microsoft Store) or as the
/// portable exe. A packaged copy gets its Start menu entry, taskbar identity and sign-in start
/// from the package manifest (packaging/AppxManifest.xml), and keeps its data in the package's own
/// folders, which Windows removes on uninstall.
/// </summary>
public static class PackageInfo
{
    private static readonly Lazy<string?> FamilyNameValue = new Lazy<string?>(() => Read(Kernel32.GetCurrentPackageFamilyName));
    private static readonly Lazy<string?> AppUserModelIdValue = new Lazy<string?>(() => Read(Kernel32.GetCurrentApplicationUserModelId));

    /// <summary>True when the process has package identity.</summary>
    public static bool IsPackaged => FamilyName != null;

    /// <summary>The package family name, for example <c>A4Labs.CrispShot_8wekyb3d8bbwe</c>, or null.</summary>
    public static string? FamilyName => FamilyNameValue.Value;

    /// <summary>The AppUserModelID Windows gives the packaged app (<c>&lt;family&gt;!App</c>), or null.</summary>
    public static string? AppUserModelId => AppUserModelIdValue.Value;

    /// <summary>%LOCALAPPDATA%\Packages\&lt;family&gt;: the package's own data folder, real on disk
    /// (not virtualised), so Explorer shows the same files the app writes.</summary>
    public static string? DataRoot => FamilyName == null ? null : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", FamilyName);

    /// <summary>The app execution alias (declared in the manifest) that starts the packaged app with
    /// its identity, also from places that start an exe by path, such as jump list tasks.</summary>
    public static string ExecutionAliasPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "crispshot.exe");

    private delegate int Reader(ref uint length, StringBuilder? buffer);

    private static string? Read(Reader read)
    {
        try
        {
            uint length = 0;
            int rc = read(ref length, null);
            if (rc != Kernel32.ERROR_INSUFFICIENT_BUFFER || length == 0) return null;
            var buffer = new StringBuilder((int)length);
            rc = read(ref length, buffer);
            return rc == 0 && buffer.Length > 0 ? buffer.ToString() : null;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
        {
            // Before Windows 8 there is no package identity at all.
            return null;
        }
    }
}
