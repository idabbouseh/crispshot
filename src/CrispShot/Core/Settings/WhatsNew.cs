using System;
using System.Collections.Generic;

namespace CrispShot.Core.Settings;

/// <summary>One version's "What's new" note for the main window.</summary>
public sealed class WhatsNewRelease
{
    public WhatsNewRelease(string version, IReadOnlyList<string> items)
    {
        Version = version;
        Items = items;
    }

    /// <summary>"major.minor.patch", the app version the note belongs to.</summary>
    public string Version { get; }

    public IReadOnlyList<string> Items { get; }

    /// <summary>The items as one bulleted text, one line each.</summary>
    public string Text => "• " + string.Join("\n• ", Items);
}

/// <summary>Decides whether the main window shows the "What's new" note: once, after an update to a
/// version that has a note, never on a fresh install (the welcome covers that). The app is
/// offline, so this note is how people who got the update from the Store learn what changed. Pure.</summary>
public static class WhatsNew
{
    /// <summary>Notes per version, newest first. A version without an entry shows no note.</summary>
    public static readonly IReadOnlyList<WhatsNewRelease> Releases = new[]
    {
        new WhatsNewRelease("0.5.0", new[]
        {
            "Choose the tool, colour and size the editor starts with in Settings > Editor, or start with the last tool you used.",
            "Three style presets at the end of the editor's tool row. Shift+1, 2 and 3 pick them.",
            "Press 1 to 8 to pick a colour while you annotate.",
            "Hide sensitive text: one click covers email addresses, phone numbers and long numbers. One Undo removes them.",
        }),
    };

    /// <summary>The note to show, or null: the newest note for a version after
    /// <paramref name="seenVersion"/> and up to <paramref name="currentVersion"/>, so a Store update
    /// that skips a version with a note still shows it. <paramref name="seenVersion"/> is the version
    /// whose note was last closed (empty before the first one); <paramref name="firstRunDone"/> is
    /// false on a fresh install, which records the version instead.</summary>
    public static WhatsNewRelease? ToShow(string currentVersion, string? seenVersion, bool firstRunDone)
    {
        if (!firstRunDone || !TryParse(currentVersion, out var current)) return null;
        bool hasSeen = TryParse(seenVersion, out var seen);
        foreach (var release in Releases)
        {
            if (!TryParse(release.Version, out var version) || version > current) continue;
            // Releases are newest first: the first one at or below the current version decides.
            return hasSeen && version <= seen ? null : release;
        }
        return null;
    }

    /// <summary>Reads "major.minor.patch" (a fourth part or a "-suffix" is ignored).</summary>
    public static bool TryParse(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        string core = text!.Trim();
        int dash = core.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) core = core.Substring(0, dash);
        if (!System.Version.TryParse(core, out var parsed) || parsed.Build < 0) return false;
        version = new Version(parsed.Major, parsed.Minor, parsed.Build);
        return true;
    }
}
