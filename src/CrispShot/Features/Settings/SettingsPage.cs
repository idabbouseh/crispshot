using System.Collections.Generic;
using System.Linq;
using System.Windows;
using CrispShot.Core.Settings;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>One entry of the settings navigation. Content is built on first use.</summary>
internal abstract class SettingsPage
{
    private FrameworkElement? _content;

    protected SettingsPage(string key, string title, string glyph)
    {
        Key = key;
        Title = title;
        Glyph = glyph;
    }

    /// <summary>Section property name ("General", "Capture", "Hotkeys", ...) or "About".</summary>
    public string Key { get; }
    public string Title { get; }
    public string Glyph { get; }
    public FrameworkElement Content => _content ??= Build();
    public bool IsBuilt => _content != null;

    /// <summary>What "Reset to defaults" resets, in a phrase, or null when the page has no reset.</summary>
    public virtual string? ResetSubject => null;

    public virtual void Reset() { }

    /// <summary>Re-reads every control from the live settings (after any settings change).</summary>
    public virtual void Refresh() { }

    /// <summary>Releases event subscriptions when the window closes.</summary>
    public virtual void Detach() { }

    protected abstract FrameworkElement Build();

    public bool Matches(string name) =>
        string.Equals(Key, name, System.StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Title, name, System.StringComparison.OrdinalIgnoreCase);
}

internal static class PageCatalog
{
    public const string AboutKey = "About";

    /// <summary>Every section in schema order, then About. The Hotkeys section gets its own page;
    /// a section whose settings are all hidden has nothing to show and is left out.</summary>
    public static List<SettingsPage> Create(AppServices services)
    {
        var pages = new List<SettingsPage>();
        foreach (var section in SettingsSchema.Sections)
        {
            if (section.SectionType == typeof(HotkeySettings)) pages.Add(new HotkeysPage(services, section));
            else if (section.Settings.Any(s => s.Kind != SettingKind.Hidden)) pages.Add(new SectionPage(services, section));
        }
        pages.Add(new AboutPage(services));
        return pages;
    }

    public static string AboutGlyph => Glyphs.Info;
}
