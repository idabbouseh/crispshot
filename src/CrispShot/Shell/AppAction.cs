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
    /// <summary>One sentence on what the action does, for tool tips and the hotkeys page; "" = none.</summary>
    public string Description { get; set; } = "";
    public bool ShowInTray { get; set; } = true;
    /// <summary>False for actions that make no sense as a global hotkey (Exit).</summary>
    public bool AllowHotkey { get; set; } = true;
    /// <summary>Optional title that can change at runtime (for example "Stop recording" while
    /// recording). Read each time the tray menu opens; null or an empty result falls back to <see cref="Title"/>.</summary>
    public Func<string?>? TitleProvider { get; set; }

    /// <summary>The title to show now: <see cref="TitleProvider"/> when it gives one, else <see cref="Title"/>.</summary>
    public string CurrentTitle
    {
        get
        {
            try
            {
                string? dynamic = TitleProvider?.Invoke();
                return string.IsNullOrEmpty(dynamic) ? Title : dynamic!;
            }
            catch (Exception)
            {
                return Title;
            }
        }
    }
}
