using System;

namespace CrispShot.Shell;

public static class ActionGroups
{
    public const string Capture = "Capture";
    public const string Tools = "Tools";
    public const string App = "App";
}

/// <summary>A user command: shown in the tray menu, bindable to a hotkey, listed in settings.</summary>
public sealed class AppAction
{
    public AppAction(string id, string title, string glyph, string group, int order, Action execute)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        Title = title ?? throw new ArgumentNullException(nameof(title));
        Glyph = glyph ?? "";
        Group = group ?? ActionGroups.Tools;
        Order = order;
        Execute = execute ?? throw new ArgumentNullException(nameof(execute));
    }

    public string Id { get; }
    /// <summary>Sentence case, for example "Capture region".</summary>
    public string Title { get; }
    /// <summary>Icon-font code point from Themes.Glyphs.</summary>
    public string Glyph { get; }
    /// <summary>One of <see cref="ActionGroups"/>.</summary>
    public string Group { get; }
    public int Order { get; }
    public Action Execute { get; }
    /// <summary>Canonical gesture text, for example "Ctrl+PrintScreen"; "" = no default hotkey.</summary>
    public string DefaultHotkey { get; set; } = "";
    public bool ShowInTray { get; set; } = true;
    /// <summary>False for actions that make no sense as a global hotkey (Exit).</summary>
    public bool AllowHotkey { get; set; } = true;
}
