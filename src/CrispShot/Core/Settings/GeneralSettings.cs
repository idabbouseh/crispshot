using System.ComponentModel;

namespace CrispShot.Core.Settings;

public enum ThemePreference
{
    [Description("Use Windows setting")] System,
    Light,
    Dark,
}

/// <summary>What a left-click on the tray icon does. The shell maps each value to an action id.</summary>
public enum TrayClickAction
{
    CaptureRegion,
    /// <summary>Stored name kept from 0.2, where this was "Capture region and edit".</summary>
    [Description("Quick capture")] CaptureRegionAndEdit,
    [Description("Capture active window")] CaptureWindow,
    CaptureFullScreen,
    [Description("Scrolling capture")] CaptureScrolling,
    [Description("Record screen")] Record,
    GrabText,
    OpenCapturesFolder,
    OpenSettings,
    [Description("Open main window")] OpenMainWindow,
}

[SettingsSection("General", "\uE713", 0)]
public sealed class GeneralSettings
{
    [Setting("Start with Windows", "Start " + AppInfo.Name + " in the notification area when you sign in.", Order = 0)]
    public bool StartWithWindows { get; set; }

    [Setting("Show in Start menu", "Add " + AppInfo.Name + " to the Start menu so you can find it like other apps.", Order = 1)]
    public bool ShowInStartMenu { get; set; }

    [Setting("App theme", "Follow Windows or always use light or dark.", Order = 2)]
    public ThemePreference Theme { get; set; } = ThemePreference.System;

    [Setting("Tray icon click", "What a left-click on the tray icon does.", Order = 3)]
    public TrayClickAction TrayLeftClick { get; set; } = TrayClickAction.CaptureRegion;

    [Setting("First run done", Kind = SettingKind.Hidden)]
    public bool FirstRunDone { get; set; }

    /// <summary>The "still running in the tray" message after closing the main window was shown.</summary>
    [Setting("Close hint shown", Kind = SettingKind.Hidden)]
    public bool CloseToTrayHintShown { get; set; }

    /// <summary>The main window's "Add to Start menu" offer was answered or dismissed.</summary>
    [Setting("Start menu offer done", Kind = SettingKind.Hidden)]
    public bool StartMenuOfferDone { get; set; }

    /// <summary>The main window's last place, "x,y,w,h" in physical pixels.</summary>
    [Setting("Main window bounds", Kind = SettingKind.Hidden)]
    public string MainWindowBounds { get; set; } = "";

    /// <summary>The version whose "What's new" note was closed, or recorded on a fresh install
    /// (see <see cref="WhatsNew"/>). Empty in settings from before 0.5.0.</summary>
    [Setting("What's new seen", Kind = SettingKind.Hidden)]
    public string WhatsNewSeenVersion { get; set; } = "";

    [Setting("Main window maximised", Kind = SettingKind.Hidden)]
    public bool MainWindowMaximized { get; set; }
}
