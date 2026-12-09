using System;
using System.ComponentModel;
using CrispShot.Core.Annotations;

namespace CrispShot.Core.Settings;

/// <summary>The tool the editor opens on. Names match the editor's tool keys (lower-cased), so
/// <see cref="EditorStartup.ToolKey"/> can map them without the WPF editor types.</summary>
public enum EditorStartTool
{
    Arrow,
    Select,
    Line,
    Rectangle,
    Ellipse,
    Text,
    [Description("Step number")] Step,
    [Description("Highlighter")] Highlight,
    [Description("Pen (freehand)")] Pen,
    [Description("Blur or redact")] Redact,
    [Description("The last tool I used")] LastUsed,
}

/// <summary>The size step the editor opens with.</summary>
public enum EditorStartSize
{
    [Description("The tool's last size")] LastUsed,
    [Description("S")] Small,
    [Description("M")] Medium,
    [Description("L")] Large,
    [Description("XL")] ExtraLarge,
}

/// <summary>The tools a style preset can use (no Select or Crop: they draw nothing).</summary>
public enum EditorPresetTool
{
    Arrow,
    Line,
    Rectangle,
    Ellipse,
    Text,
    [Description("Step number")] Step,
    [Description("Highlighter")] Highlight,
    [Description("Pen (freehand)")] Pen,
    [Description("Blur or redact")] Redact,
}

/// <summary>A saved tool + colour + size, shown as a button in the editor toolbar (Shift+1..3).
/// Treated as a value: the settings page replaces the whole object on every change.</summary>
public sealed class EditorStylePreset
{
    public EditorPresetTool Tool { get; set; } = EditorPresetTool.Arrow;

    /// <summary>"#RRGGBB", or "" to keep the tool's last colour.</summary>
    public string Color { get; set; } = "";

    public EditorStartSize Size { get; set; } = EditorStartSize.LastUsed;

    public EditorStylePreset Copy() => (EditorStylePreset)MemberwiseClone();

    public static EditorStylePreset Of(EditorPresetTool tool, string color, EditorStartSize size) =>
        new EditorStylePreset { Tool = tool, Color = color, Size = size };
}

/// <summary>What the editor opens with: a tool key, and an optional colour and size that replace
/// the tool's remembered style for that editor (null keeps the remembered one).</summary>
public sealed class EditorStartChoice
{
    public EditorStartChoice(string toolKey, uint? color, int? size)
    {
        ToolKey = toolKey;
        Color = color;
        Size = size;
    }

    /// <summary>Lower-case tool key, for example "arrow" or "highlight".</summary>
    public string ToolKey { get; }

    /// <summary>0xFFRRGGBB, or null to keep the tool's remembered colour.</summary>
    public uint? Color { get; }

    /// <summary>Size step 0..3 (S..XL), or null to keep the tool's remembered size.</summary>
    public int? Size { get; }
}

/// <summary>Works out how the editor opens from <see cref="EditorSettings"/>. Pure, so the rules
/// are unit-tested without the editor.</summary>
public static class EditorStartup
{
    public const string DefaultToolKey = "arrow";

    /// <summary>Tool keys the editor may open on. Crop is left out on purpose: opening on crop
    /// would hide the markup tools and is never what someone wants for the next screenshot.</summary>
    private static readonly string[] StartableKeys =
    {
        "select", "arrow", "line", "rectangle", "ellipse", "text", "step", "highlight", "pen", "redact",
    };

    public static EditorStartChoice Resolve(EditorSettings? settings)
    {
        if (settings == null) return new EditorStartChoice(DefaultToolKey, null, null);
        string key = settings.StartTool == EditorStartTool.LastUsed
            ? (IsStartable(settings.LastTool) ? settings.LastTool!.Trim().ToLowerInvariant() : DefaultToolKey)
            : ToolKey(settings.StartTool);
        uint? color = TryParseStartColor(settings.StartColor, out uint c) ? c : null;
        int? size = SizeStep(settings.StartSize);
        return new EditorStartChoice(key, color, size);
    }

    /// <summary>How many style presets the editor offers.</summary>
    public const int PresetCount = 3;

    /// <summary>The tool and style a preset switches to (an unknown tool falls back to the arrow).</summary>
    public static EditorStartChoice ResolvePreset(EditorStylePreset? preset)
    {
        if (preset == null) return new EditorStartChoice(DefaultToolKey, null, null);
        string key = Enum.IsDefined(typeof(EditorPresetTool), preset.Tool) ? preset.Tool.ToString().ToLowerInvariant() : DefaultToolKey;
        uint? color = TryParseStartColor(preset.Color, out uint c) ? c : null;
        return new EditorStartChoice(key, color, SizeStep(preset.Size));
    }

    /// <summary>Preset 1..<see cref="PresetCount"/> from the settings (null for another number).</summary>
    public static EditorStylePreset? Preset(EditorSettings? settings, int number) => settings == null ? null : number switch
    {
        1 => settings.Preset1,
        2 => settings.Preset2,
        3 => settings.Preset3,
        _ => null,
    };

    /// <summary>The colour swatch a number key picks: keys 1..8 are the palette in display order;
    /// returns false for any other number.</summary>
    public static bool TrySwatchForNumber(int number, out uint argb)
    {
        argb = 0;
        if (number < 1 || number > AnnotationMetrics.Palette.Length) return false;
        argb = AnnotationMetrics.Palette[number - 1];
        return true;
    }

    /// <summary>The strip's size step (0 = S .. 3 = XL) for a start size, or null for "the tool's
    /// last size" and for a value that is not defined (a hand-edited file).</summary>
    public static int? SizeStep(EditorStartSize size) =>
        size == EditorStartSize.LastUsed || !Enum.IsDefined(typeof(EditorStartSize), size) ? null : (int)size - 1;

    /// <summary>The editor tool key for a fixed start tool ("arrow" for <see cref="EditorStartTool.LastUsed"/>).</summary>
    public static string ToolKey(EditorStartTool tool) =>
        tool == EditorStartTool.LastUsed || !Enum.IsDefined(typeof(EditorStartTool), tool)
            ? DefaultToolKey
            : tool.ToString().ToLowerInvariant();

    /// <summary>True for a key the editor may open on (see <see cref="StartableKeys"/>).</summary>
    public static bool IsStartable(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        string k = key!.Trim();
        foreach (var s in StartableKeys)
            if (string.Equals(s, k, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>An empty start colour means "keep the tool's last colour". Anything else must be a
    /// colour (#RRGGBB or #RGB); it is used fully opaque.</summary>
    public static bool TryParseStartColor(string? text, out uint argb)
    {
        argb = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text!.Trim();
        if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
        if (s.Length != 6 && s.Length != 3) return false;
        if (!AnnotationMetrics.TryParseHex(s, out uint v)) return false;
        argb = v | 0xFF000000u;
        return true;
    }

    /// <summary>The stored form of a start colour: "" (keep the tool's colour) or "#RRGGBB".
    /// Returns false for text that is neither.</summary>
    public static bool TryNormalizeStartColor(string? text, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TryParseStartColor(text, out uint argb)) return false;
        normalized = AnnotationMetrics.ToHex(argb);
        return true;
    }
}
