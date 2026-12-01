namespace CrispShot.Core.Settings;

public enum ImageFormat { Png, Jpg }

/// <summary>What happens after a capture (quick captures never open the window).</summary>
public enum AfterCapture
{
    [System.ComponentModel.Description("Open in " + AppInfo.Name)] OpenInApp,
    [System.ComponentModel.Description("Show a preview")] ShowPreview,
}

[SettingsSection("Capture", "\uE7A8", 1)]
public sealed class CaptureSettings
{
    public const string DefaultFileNamePattern = Naming.FileNameTemplate.DefaultScreenshotPattern;

    [Setting("Copy to clipboard", "Copy every screenshot so you can paste it straight into another app.", Order = 0)]
    public bool CopyToClipboard { get; set; } = true;

    [Setting("Save to file", "Save every screenshot as a file in the captures folder.", Order = 1)]
    public bool SaveToFile { get; set; } = true;

    [Setting("After a capture", "Open the screenshot in " + AppInfo.Name + " ready to mark up and copy, or show a small preview in the corner of the screen. It is copied and saved either way.", Order = 2)]
    public AfterCapture AfterCapture { get; set; } = AfterCapture.OpenInApp;

    [Setting("Show preview", "Show a small preview in the corner of the screen when a screenshot does not open in " + AppInfo.Name + ": after a quick capture, and after every capture when it is set to show a preview.", Order = 3)]
    public bool ShowToast { get; set; } = true;

    [Setting("Include the mouse pointer", "Show the mouse pointer in screenshots, as it was when you took them.", Order = 4)]
    public bool IncludeCursor { get; set; }

    [Setting("Captures folder", "Where screenshots are saved; leave it empty to use Pictures\\" + AppInfo.Name + ".", Order = 5, Kind = SettingKind.FolderPath)]
    public string SaveFolder { get; set; } = "";

    [Setting("Monthly subfolders", "Put screenshots in one subfolder per month, for example 2026-05.", Order = 6)]
    public bool MonthlySubfolders { get; set; } = true;

    [Setting("File name", "How new screenshots are named, for example Screenshot 2026-05-14 093012. " +
        "Tokens: {yyyy} {MM} {dd} date, {HH} {mm} {ss} time, {w} {h} size, {n} counter, {title} window title, {process} app name.", Order = 7)]
    public string FileNamePattern { get; set; } = DefaultFileNamePattern;

    [Setting("File format", "PNG keeps every pixel sharp; JPG makes smaller files for photos.", Order = 8)]
    public ImageFormat ImageFormat { get; set; } = ImageFormat.Png;

    [Setting("JPG quality", "Higher quality looks better but makes larger files; only used for JPG.", Order = 9, Min = 50, Max = 100, Step = 1, Unit = "%")]
    public int JpegQuality { get; set; } = 90;

    [Setting("Show magnifier", "Show an enlarged view of the area under the pointer while you select, for precise edges.", Order = 10)]
    public bool ShowMagnifier { get; set; } = true;

    [Setting("Detect windows", "Highlight the window under the pointer so a single click captures it.", Order = 11)]
    public bool DetectWindows { get; set; } = true;

    [Setting("Adjust before capture", "Move and resize the selection before you press Enter to take the screenshot.", Order = 12)]
    public bool AdjustBeforeCapture { get; set; }

    [Setting("Delay", "Wait a few seconds before taking the screenshot, so you can open a menu first.", Order = 13, Min = 0, Max = 10, Step = 1, Unit = "s")]
    public int DelaySeconds { get; set; }
}
