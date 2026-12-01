namespace CrispShot.Core.Settings;

[SettingsSection("Preview", "\uE8A3", 3)]
public sealed class ToastSettings
{
    [Setting("Preview duration", "How long the preview stays in the corner of the screen after a screenshot.", Order = 0, Min = 1, Max = 30, Step = 1, Unit = "s")]
    public int DurationSeconds { get; set; } = 5;
}
