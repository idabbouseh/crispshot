using System.Collections.Generic;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Shell;

/// <summary>The actions of PLAN 5.1. Modules can replace one by returning an action with the same id.</summary>
internal static class BuiltInActions
{
    public static IEnumerable<AppAction> Create(AppServices s)
    {
        yield return new AppAction(ActionIds.CaptureRegion, "Capture region", Glyphs.Region, ActionGroups.Capture, 0,
            () => s.Capture.StartSelection(SelectionMode.Capture)) { DefaultHotkey = "Ctrl+PrintScreen" };
        // The id is kept from 0.2 ("Capture region and edit") so saved shortcuts still apply.
        yield return new AppAction(ActionIds.CaptureRegionEdit, "Quick capture", Glyphs.Camera, ActionGroups.Capture, 50,
            () => s.Capture.StartSelection(new SelectionRequest(SelectionMode.Capture) { Quick = true }))
        {
            DefaultHotkey = "Ctrl+Shift+PrintScreen",
            Description = "Capture a region to the clipboard and the captures folder without opening " + AppInfo.Name + ".",
        };
        yield return new AppAction(ActionIds.CaptureWindow, "Capture window", Glyphs.Window, ActionGroups.Capture, 20,
            s.Capture.CaptureActiveWindow) { DefaultHotkey = "Alt+PrintScreen" };
        yield return new AppAction(ActionIds.CaptureFullScreen, "Capture full screen", Glyphs.FullScreen, ActionGroups.Capture, 30,
            s.Capture.CaptureFullScreen) { DefaultHotkey = "Shift+PrintScreen" };
        yield return new AppAction(ActionIds.CaptureScroll, "Scrolling capture", Glyphs.Scroll, ActionGroups.Capture, 40,
            () => s.Capture.StartSelection(SelectionMode.Scroll));

        yield return new AppAction(ActionIds.Record, "Record screen", Glyphs.Record, ActionGroups.Tools, 0,
            () => s.Capture.StartSelection(SelectionMode.Record));
        yield return new AppAction(ActionIds.GrabText, "Grab text", Glyphs.Text, ActionGroups.Tools, 10,
            () => s.Capture.StartSelection(SelectionMode.Ocr));
        yield return new AppAction(ActionIds.PinClipboard, "Pin clipboard image", Glyphs.Pin, ActionGroups.Tools, 20,
            () => WithClipboardImage(s, image => s.Pins.Pin(image)));
        yield return new AppAction(ActionIds.EditClipboard, "Paste clipboard image", Glyphs.Paste, ActionGroups.Tools, 30,
            () => WithClipboardImage(s, image => s.Editor.Open(new CaptureResult(image, CaptureKind.Region, Core.Geometry.RectI.Empty))));
        yield return new AppAction(ActionIds.OpenImage, "Open image", Glyphs.OpenFile, ActionGroups.Tools, 40,
            () => OpenImage(s));

        yield return new AppAction(ActionIds.OpenCapturesFolder, "Open captures folder", Glyphs.Folder, ActionGroups.App, 0,
            () => Paths.RevealInExplorer(Paths.ResolveCaptureFolder(s.Settings.Capture)));
        yield return new AppAction(ActionIds.Settings, "Settings", Glyphs.Settings, ActionGroups.App, 10,
            () => s.SettingsUi.Show());
        yield return new AppAction(ActionIds.Exit, "Exit", Glyphs.Exit, ActionGroups.App, 20,
            () => System.Windows.Application.Current?.Shutdown()) { AllowHotkey = false };
    }

    public static string ForTrayClick(TrayClickAction click) => click switch
    {
        TrayClickAction.CaptureRegionAndEdit => ActionIds.CaptureRegionEdit,
        TrayClickAction.CaptureWindow => ActionIds.CaptureWindow,
        TrayClickAction.CaptureFullScreen => ActionIds.CaptureFullScreen,
        TrayClickAction.CaptureScrolling => ActionIds.CaptureScroll,
        TrayClickAction.Record => ActionIds.Record,
        TrayClickAction.GrabText => ActionIds.GrabText,
        TrayClickAction.OpenCapturesFolder => ActionIds.OpenCapturesFolder,
        TrayClickAction.OpenSettings => ActionIds.Settings,
        TrayClickAction.OpenMainWindow => ActionIds.OpenMainWindow,
        _ => ActionIds.CaptureRegion,
    };

    private static void WithClipboardImage(AppServices s, System.Action<Core.Imaging.PixelBuffer> use)
    {
        var image = ClipboardService.GetImage();
        if (image == null)
        {
            s.Toasts.ShowMessage("No image on the clipboard", "Copy an image first, then try again.", ToastKind.Info);
            return;
        }
        use(image);
    }

    private static void OpenImage(AppServices s)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open image",
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
            CheckFileExists = true,
            Multiselect = true,
        };
        try
        {
            string folder = Paths.ResolveCaptureFolder(s.Settings.Capture);
            if (System.IO.Directory.Exists(folder)) dialog.InitialDirectory = folder;
        }
        catch (System.ArgumentException)
        {
        }
        if (dialog.ShowDialog() != true) return;
        // Each file becomes an item; the last one is shown.
        foreach (var file in dialog.FileNames) s.Editor.OpenFile(file);
    }
}
