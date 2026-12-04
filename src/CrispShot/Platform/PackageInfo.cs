using System;
using System.Runtime.InteropServices;
using System.Text;
using CrispShot.Core.Packaging;

namespace CrispShot.Platform;

/// <summary>Whether this process runs from the Microsoft Store (MSIX) package (PLAN 11.3).</summary>
public static class PackageInfo
{
    private static readonly Lazy<string?> FullNameValue = new Lazy<string?>(ReadFullName);

    /// <summary>The package full name, or null for the portable exe.</summary>
    public static string? FullName => FullNameValue.Value;

    public static bool IsPackaged => FullName != null;

    public static EditionBehavior Edition => EditionBehavior.For(IsPackaged);

    private static string? ReadFullName()
    {
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            if (!PackageDetection.IsPackaged(result)) return null;
            var name = new StringBuilder(Math.Max(length, 1));
            result = GetCurrentPackageFullName(ref length, name);
            string value = result == PackageDetection.ErrorSuccess ? name.ToString() : "";
            // Packaged even when the second call failed; the name is only for the log.
            return value.Length > 0 ? value : "(unknown package)";
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException || ex is DllNotFoundException)
        {
            return null; // Windows 7/8: no packages
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);
}
