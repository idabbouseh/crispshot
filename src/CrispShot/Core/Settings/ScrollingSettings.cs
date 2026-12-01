namespace CrispShot.Core.Settings;

public enum ScrollMethod { MouseWheel, PageDown, DownArrow }

[SettingsSection("Scrolling capture", "\uEC8F", 6)]
public sealed class ScrollingSettings
{
    [Setting("Scroll with", "Try Page Down if a page does not react to the mouse wheel.", Order = 0)]
    public ScrollMethod Method { get; set; } = ScrollMethod.MouseWheel;

    [Setting("Wheel notches to start with", "How far the first scroll moves; later scrolls adjust themselves. Lower it if a page jumps too far on the first scroll.", Order = 1, Min = 1, Max = 10, Step = 1)]
    public int WheelNotches { get; set; } = 3;

    [Setting("Settle time", "Longest wait for the page to stop moving after each scroll.", Order = 2, Min = 100, Max = 3000, Step = 50, Unit = "ms")]
    public int SettleTimeoutMs { get; set; } = 700;

    [Setting("Maximum height", "The capture stops when the image reaches this height. Raise it for very long pages; the image file gets larger.", Order = 3, Min = 2000, Max = 60000, Step = 1000, Unit = "px")]
    public int MaxHeightPx { get; set; } = 30000;

    [Setting("Maximum frames", "The capture stops after this many scrolls. Raise it if long pages stop early; lower it to stop sooner.", Order = 4, Min = 10, Max = 500, Step = 10)]
    public int MaxFrames { get; set; } = 200;
}
