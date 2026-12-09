using System;

namespace CrispShot.Core.Settings;

/// <summary>How the settings window presents a property. <see cref="Auto"/> picks from the type:
/// bool = toggle, enum = choice, number with Min and Max = slider, other number = number box,
/// string = text box.</summary>
public enum SettingKind
{
    Auto,
    Toggle,
    Choice,
    Slider,
    Number,
    Text,
    /// <summary>Several lines of free text (a list, one item per line).</summary>
    MultilineText,
    FolderPath,
    /// <summary>A colour as "#RRGGBB" text, shown as the editor's swatches plus a hex box; empty
    /// means "not set".</summary>
    Color,
    /// <summary>An editor style preset (<see cref="EditorStylePreset"/>): tool, colour and size.</summary>
    Preset,
    /// <summary>Stored but not shown (internal state such as FirstRunDone).</summary>
    Hidden,
}

/// <summary>Marks a settings section class. <paramref name="glyph"/> is an icon-font code point
/// (see Themes/Glyphs.cs; Core cannot reference it, so pass the literal).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SettingsSectionAttribute : Attribute
{
    public SettingsSectionAttribute(string title, string glyph, int order)
    {
        Title = title;
        Glyph = glyph;
        Order = order;
    }

    public string Title { get; }
    public string Glyph { get; }
    public int Order { get; }
}

/// <summary>Describes one setting for the generated settings page. Min and Max also clamp the
/// value whenever settings are loaded.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class SettingAttribute : Attribute
{
    public SettingAttribute(string title, string description = "")
    {
        Title = title;
        Description = description;
    }

    public string Title { get; }
    public string Description { get; }
    public int Order { get; set; }
    public double Min { get; set; } = double.NaN;
    public double Max { get; set; } = double.NaN;
    public double Step { get; set; } = double.NaN;
    /// <summary>Unit shown after a slider or number value, for example "s", "px" or "%".</summary>
    public string Unit { get; set; } = "";
    public SettingKind Kind { get; set; } = SettingKind.Auto;

    public bool HasRange => !double.IsNaN(Min) && !double.IsNaN(Max);
}
