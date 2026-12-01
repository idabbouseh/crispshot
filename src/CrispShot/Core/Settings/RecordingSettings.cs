namespace CrispShot.Core.Settings;

public enum RecordingFormat { Mp4, Gif }

public enum RecordingQuality { Low, Normal, High }

[SettingsSection("Recording", "\uE7C8", 5)]
public sealed class RecordingSettings
{
    [Setting("Format", "MP4 is small and smooth; GIF plays anywhere.", Order = 0)]
    public RecordingFormat Format { get; set; } = RecordingFormat.Mp4;

    [Setting("MP4 frame rate", "Frames per second in MP4 videos. Higher looks smoother but makes larger files.", Order = 1, Min = 10, Max = 60, Step = 5, Unit = "fps")]
    public int Mp4Fps { get; set; } = 30;

    [Setting("GIF frame rate", "Frames per second in GIFs. Higher looks smoother but makes much larger files.", Order = 2, Min = 5, Max = 30, Step = 1, Unit = "fps")]
    public int GifFps { get; set; } = 15;

    [Setting("Record the mouse pointer", "Show the pointer in recordings, so viewers can follow where you click.", Order = 3)]
    public bool CaptureCursor { get; set; } = true;

    [Setting("Countdown", "Seconds to wait before recording starts.", Order = 4, Min = 0, Max = 10, Step = 1, Unit = "s")]
    public int CountdownSeconds { get; set; }

    [Setting("Quality", "Picture sharpness of MP4 videos. Higher is crisper but makes larger files.", Order = 5)]
    public RecordingQuality Quality { get; set; } = RecordingQuality.Normal;

    [Setting("Maximum length", "Recording stops by itself after this time.", Order = 6, Min = 1, Max = 120, Step = 1, Unit = "min")]
    public int MaxDurationMinutes { get; set; } = 30;
}
