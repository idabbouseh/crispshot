using System.Collections.Generic;

namespace CrispShot.Core.Settings;

public enum RedactMode { Pixelate, Blur, Solid }

/// <summary>The last colour and size used with one editor tool.</summary>
public sealed class EditorToolMemory
{
    /// <summary>"#RRGGBB".</summary>
    public string Color { get; set; } = "#E5484D";

    /// <summary>Size step chosen in the properties strip (0 = S, 1 = M, 2 = L, 3 = XL).</summary>
    public int Size { get; set; } = 1;

    /// <summary>Text tool only: font size in image pixels.</summary>
    public int FontSize { get; set; } = 20;

    /// <summary>Filled instead of outlined (rectangle, ellipse, text label).</summary>
    public bool Filled { get; set; }
}

[SettingsSection("Editor", "\uE70F", 4)]
public sealed class EditorSettings
{
    [Setting("Minimise after copy", "Enter copies the image and minimises the window, so you can paste it straight away.", Order = 0)]
    public bool CloseAfterCopy { get; set; } = true;

    [Setting("Redaction style", "How the redact tool hides content. Solid fill is the safest choice for sensitive data; pixelate and blur keep the layout recognisable.", Order = 1)]
    public RedactMode RedactMode { get; set; } = RedactMode.Pixelate;

    [Setting("Shadow", "Draw a soft shadow under shapes and arrows. The Shadow box in the editor changes this too.", Order = 2)]
    public bool Shadow { get; set; } = true;

    [Setting("Start with tool", "The tool the editor is on when it opens. Choose “The last tool I used” to carry on where you left off.", Order = 3)]
    public EditorStartTool StartTool { get; set; } = EditorStartTool.Arrow;

    [Setting("Start colour", "The colour the start tool begins with: pick a swatch or type a hex code such as #E5484D. Leave it empty to keep the tool's last colour.", Order = 4, Kind = SettingKind.Color)]
    public string StartColor { get; set; } = "";

    [Setting("Start size", "The size the start tool begins with. “The tool's last size” keeps whatever you used last.", Order = 5)]
    public EditorStartSize StartSize { get; set; } = EditorStartSize.LastUsed;

    [Setting("Preset 1", "A favourite tool, colour and size. Presets are buttons at the end of the editor's tool row; Shift+1, Shift+2 and Shift+3 pick them too.", Order = 6, Kind = SettingKind.Preset)]
    public EditorStylePreset Preset1 { get; set; } = EditorStylePreset.Of(EditorPresetTool.Arrow, "#E5484D", EditorStartSize.Medium);

    [Setting("Preset 2", "Click a preset in the editor, or press Shift+2.", Order = 7, Kind = SettingKind.Preset)]
    public EditorStylePreset Preset2 { get; set; } = EditorStylePreset.Of(EditorPresetTool.Rectangle, "#E5484D", EditorStartSize.Medium);

    [Setting("Preset 3", "Click a preset in the editor, or press Shift+3.", Order = 8, Kind = SettingKind.Preset)]
    public EditorStylePreset Preset3 { get; set; } = EditorStylePreset.Of(EditorPresetTool.Highlight, "#FFC53D", EditorStartSize.LastUsed);

    /// <summary>The tool used last (a lower-case tool key), for "The last tool I used".</summary>
    [Setting("Last tool", Kind = SettingKind.Hidden)]
    public string LastTool { get; set; } = EditorStartup.DefaultToolKey;

    [Setting("Tool memory", Kind = SettingKind.Hidden)]
    public Dictionary<string, EditorToolMemory> Tools { get; set; } = new Dictionary<string, EditorToolMemory>();
}
