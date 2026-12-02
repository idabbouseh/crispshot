namespace CrispShot.Core.Settings;

/// <summary>The complete settings document. Each section lives in its own file so the work
/// package that owns a feature can add properties without touching the others.</summary>
public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new GeneralSettings();
    public CaptureSettings Capture { get; set; } = new CaptureSettings();
    public HotkeySettings Hotkeys { get; set; } = new HotkeySettings();
    public ToastSettings Toast { get; set; } = new ToastSettings();
    public EditorSettings Editor { get; set; } = new EditorSettings();
    public RecordingSettings Recording { get; set; } = new RecordingSettings();
    public ScrollingSettings Scrolling { get; set; } = new ScrollingSettings();
    public OcrSettings Ocr { get; set; } = new OcrSettings();
    public GuideSettings Guides { get; set; } = new GuideSettings();

    public AppSettings Clone() => SettingsSerializer.FromJson(SettingsSerializer.ToJson(this));
}
