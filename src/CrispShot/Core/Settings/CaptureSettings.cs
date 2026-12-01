namespace CrispShot.Core.Settings;

public enum ImageFormat { Png, Jpg }

[SettingsSection("Capture", "\uE7A8", 1)]
public sealed class CaptureSettings
{
    public const string DefaultFileNamePattern = Naming.FileNameTemplate.DefaultScreenshotPattern;

    [Setting("Copy to clipboard", "Copy every capture so you can paste it right away.", Order = 0)]
    public bool CopyToClipboard { get; set; } = true;

    [Setting("Save to file", "Save every capture in the captures folder.", Order = 1)]
    public bool SaveToFile { get; set; } = true;

    [Setting("Show preview", "Show a small preview with actions after each capture.", Order = 2)]
    public bool ShowToast { get; set; } = true;

    [Setting("Open the editor", "Open every capture in the editor.", Order = 3)]
    public bool OpenEditor { get; set; }

    [Setting("Include the mouse pointer", Order = 4)]
    public bool IncludeCursor { get; set; }

    [Setting("Captures folder", "Leave empty to use Pictures\\" + AppInfo.Name + ".", Order = 5, Kind = SettingKind.FolderPath)]
    public string SaveFolder { get; set; } = "";

    [Setting("Monthly subfolders", "Save into a subfolder per month, for example 2026-05.", Order = 6)]
    public bool MonthlySubfolders { get; set; } = true;

    [Setting("File name", "Tokens: {yyyy} {MM} {dd} {HH} {mm} {ss} {w} {h} {n} {title} {process}.", Order = 7)]
    public string FileNamePattern { get; set; } = DefaultFileNamePattern;

    [Setting("File format", Order = 8)]
    public ImageFormat ImageFormat { get; set; } = ImageFormat.Png;

    [Setting("JPG quality", Order = 9, Min = 50, Max = 100, Step = 1, Unit = "%")]
    public int JpegQuality { get; set; } = 90;

    [Setting("Show magnifier", "Show a zoomed view of the pixels under the pointer while selecting.", Order = 10)]
    public bool ShowMagnifier { get; set; } = true;

    [Setting("Detect windows", "Highlight the window under the pointer so a click captures it.", Order = 11)]
    public bool DetectWindows { get; set; } = true;

    [Setting("Adjust before capture", "Keep the selection editable until you press Enter.", Order = 12)]
    public bool AdjustBeforeCapture { get; set; }

    [Setting("Delay", "Wait before the screen is frozen, to open menus first.", Order = 13, Min = 0, Max = 10, Step = 1, Unit = "s")]
    public int DelaySeconds { get; set; }
}
