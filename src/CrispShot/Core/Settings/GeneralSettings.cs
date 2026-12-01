namespace CrispShot.Core.Settings;

public enum ThemePreference { System, Light, Dark }

/// <summary>What a left-click on the tray icon does. The shell maps each value to an action id.</summary>
public enum TrayClickAction
{
    CaptureRegion,
    CaptureRegionAndEdit,
    CaptureWindow,
    CaptureFullScreen,
    CaptureScrolling,
    Record,
    GrabText,
    OpenCapturesFolder,
    OpenSettings,
}

[SettingsSection("General", "\uE713", 0)]
public sealed class GeneralSettings
{
    [Setting("Start with Windows", "Start in the tray when you sign in.", Order = 0)]
    public bool StartWithWindows { get; set; }

    [Setting("Theme", "Follow Windows or always use light or dark.", Order = 1)]
    public ThemePreference Theme { get; set; } = ThemePreference.System;

    [Setting("Tray icon click", "What a left-click on the tray icon does.", Order = 2)]
    public TrayClickAction TrayLeftClick { get; set; } = TrayClickAction.CaptureRegion;

    [Setting("First run done", Kind = SettingKind.Hidden)]
    public bool FirstRunDone { get; set; }
}
