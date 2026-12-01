namespace CrispShot.Core.Settings;

[SettingsSection("Text", "\uE8C1", 7)]
public sealed class OcrSettings
{
    // Chosen with the picker in the text grab window; "" uses the Windows display language.
    [Setting("Language", Order = 0, Kind = SettingKind.Hidden)]
    public string Language { get; set; } = "";

    [Setting("Copy text automatically", "Puts the grabbed text on the clipboard right away, ready to paste. Turn it off to review the text before copying.", Order = 1)]
    public bool AutoCopy { get; set; } = true;

    [Setting("Enlarge small text", "Improves recognition of small text.", Order = 2)]
    public bool Upscale { get; set; } = true;
}
