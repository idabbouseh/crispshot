using System;

namespace CrispShot.Core.CommandLine;

/// <summary>The command line stored in the Start with Windows (HKCU Run) value.</summary>
public static class AutostartCommand
{
    /// <summary>The quoted exe path followed by <see cref="CommandLineParser.AutostartFlag"/>.</summary>
    public static string Build(string exePath) => "\"" + exePath + "\" " + CommandLineParser.AutostartFlag;

    /// <summary>The program path of a stored command: the quoted part, or the whole text when it
    /// has no quotes (v0.1 wrote a quoted path only). Null for an empty command.</summary>
    public static string? GetPath(string? command)
    {
        string text = (command ?? "").Trim();
        if (text.Length == 0) return null;
        if (text[0] != '"') return text;
        int end = text.IndexOf('"', 1);
        return end < 0 ? text.Substring(1) : text.Substring(1, end - 1);
    }

    /// <summary>True when the stored command passes the sign-in flag after the program path.</summary>
    public static bool HasAutostartFlag(string? command)
    {
        string text = (command ?? "").Trim();
        if (text.Length == 0 || text[0] != '"') return false;
        int end = text.IndexOf('"', 1);
        if (end < 0) return false;
        foreach (var arg in text.Substring(end + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(arg, CommandLineParser.AutostartFlag, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>True when the stored command starts <paramref name="exePath"/>.</summary>
    public static bool PointsTo(string? command, string exePath) =>
        string.Equals(GetPath(command), exePath, StringComparison.OrdinalIgnoreCase);
}
