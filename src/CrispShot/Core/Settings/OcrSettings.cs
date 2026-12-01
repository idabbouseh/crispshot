namespace CrispShot.Core.Settings;

[SettingsSection("Text", "\uE8C1", 7)]
public sealed class OcrSettings
{
    [Setting("Language", "Leave empty to use your Windows display language.", Order = 0)]
    public string Language { get; set; } = "";

    [Setting("Copy text automatically", Order = 1)]
    public bool AutoCopy { get; set; } = true;

    [Setting("Enlarge small text", "Improves recognition of small text.", Order = 2)]
    public bool Upscale { get; set; } = true;
}
