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

    [Setting("Shadow", "Draw a soft shadow under shapes and arrows.", Order = 2)]
    public bool Shadow { get; set; } = true;

    [Setting("Tool memory", Kind = SettingKind.Hidden)]
    public Dictionary<string, EditorToolMemory> Tools { get; set; } = new Dictionary<string, EditorToolMemory>();
}
