using System;
using System.Reflection;

namespace CrispShot;

/// <summary>The single source of the product name and version. Every user-visible string,
/// folder name, mutex name and registry value is derived from these, so a rename is one edit.</summary>
public static class AppInfo
{
    public const string Name = "CrispShot";

    /// <summary>Informational version of the executing app, for example "0.1.0".</summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var assembly = typeof(AppInfo).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(info))
        {
            // The SDK appends "+<commit>" when source control info is available.
            int plus = info!.IndexOf('+');
            return plus > 0 ? info.Substring(0, plus) : info;
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
