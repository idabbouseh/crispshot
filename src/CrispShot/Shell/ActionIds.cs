namespace CrispShot.Shell;

/// <summary>Ids of the built-in actions. Settings store hotkeys by these ids, so never rename one.</summary>
public static class ActionIds
{
    public const string CaptureRegion = "capture.region";
    public const string CaptureRegionEdit = "capture.region.edit";
    public const string CaptureWindow = "capture.window";
    public const string CaptureFullScreen = "capture.fullscreen";
    public const string CaptureScroll = "capture.scroll";
    public const string Record = "tools.record";
    public const string GrabText = "tools.ocr";
    public const string GuideStart = "guide.start";
    public const string GuideStep = "guide.step";
    public const string GuideOpen = "guide.open";
    public const string PinClipboard = "tools.pin-clipboard";
    public const string EditClipboard = "tools.edit-clipboard";
    public const string OpenImage = "tools.open-image";
    public const string OpenMainWindow = "app.open";
    public const string OpenCapturesFolder = "app.open-folder";
    public const string Settings = "app.settings";
    public const string Exit = "app.exit";
}
