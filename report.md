# CrispShot self-test

Version 0.5.0, Microsoft Windows NT 10.0.26100.0, 64-bit, 1 monitor(s): 1920x1080 @96 dpi.

**60 passed, 0 failed, 0 timed out, 1 skipped** in 154.9 s.

| Test | Result | Time | Details |
|---|---|---|---|
| Editor.Annotations | pass | 7627 ms |  |
| Editor.FileAndPlacement | pass | 533 ms |  |
| Editor.HideSensitive | pass | 1555 ms |  |
| Editor.LargeImage | pass | 3664 ms |  |
| Editor.Presets | pass | 850 ms |  |
| Editor.StartTool | pass | 4638 ms |  |
| Foundation.CapturePipeline | pass | 47 ms |  |
| Foundation.Clipboard | pass | 406 ms |  |
| Foundation.Hotkeys | pass | 32 ms |  |
| Foundation.ImageCodec | pass | 16 ms |  |
| Foundation.Paths | pass | 2 ms |  |
| Foundation.ScreenCapture | pass | 438 ms |  |
| Foundation.Settings | pass | 7 ms |  |
| Foundation.ThemeGallery | pass | 1357 ms |  |
| Foundation.TrayMenu | pass | 1195 ms |  |
| Foundation.WindowChrome | pass | 2830 ms |  |
| Foundation.WindowFinder | pass | 371 ms |  |
| Foundation.WindowFirstFrame | pass | 51179 ms |  |
| Guide.Clicks | pass | 9974 ms |  |
| Guide.Session | pass | 1086 ms |  |
| Guide.Snapshots | pass | 1810 ms |  |
| Guides.Autosave | pass | 2748 ms |  |
| Guides.Export | pass | 681 ms |  |
| Guides.SensitiveData | pass | 2089 ms |  |
| Guides.View | pass | 2932 ms |  |
| Home.AfterCapture | pass | 513 ms |  |
| Home.CaptureMenu | pass | 342 ms |  |
| Home.Handover | pass | 427 ms |  |
| Home.Keys | pass | 421 ms |  |
| Home.Launch | pass | 293 ms |  |
| Home.OutsideFileRule | pass | 233 ms |  |
| Home.RecentScroll | pass | 2198 ms |  |
| Home.Sessions | pass | 486 ms |  |
| Home.Taskbar | pass | 26 ms |  |
| Home.TileHidesFirst | pass | 802 ms |  |
| Home.WhatsNew | pass | 979 ms |  |
| Home.Window | pass | 3160 ms |  |
| Ocr.Recognize | pass | 195 ms |  |
| Ocr.ResultWindowSnapshots | pass | 1285 ms |  |
| Overlay.Live | pass | 3306 ms |  |
| Overlay.Snapshots | pass | 365 ms |  |
| Overlay.WarmUp | pass | 18 ms |  |
| Pin.Window | pass | 2026 ms |  |
| Recording.ControlBar | pass | 33 ms |  |
| Recording.EndToEnd | pass | 6599 ms |  |
| Recording.GifSynthetic | pass | 12 ms |  |
| Recording.Layout | pass | 12 ms |  |
| Recording.Mp4Synthetic | pass | 136 ms |  |
| Recording.OverlayOnScreen | pass | 2554 ms |  |
| Scrolling.Capture | pass | 7352 ms |  |
| Scrolling.HudSnapshots | pass | 1101 ms |  |
| Settings.FolderPicker | pass | 1429 ms |  |
| Settings.GeneratedControls | pass | 277 ms |  |
| Settings.HotkeyBox | pass | 624 ms |  |
| Settings.Pages | pass | 1625 ms |  |
| Settings.Screen | pass | 3470 ms |  |
| Settings.StartColor | pass | 215 ms |  |
| Settings.Welcome | pass | 183 ms |  |
| Store.Packaged | skip | 2 ms | Not running from the Store package (this is the portable exe). |
| Store.Screenshots | pass | 5075 ms |  |
| Toast.Windows | pass | 8958 ms |  |

## Editor.Annotations
- editor-screen-dark: window on screen after 23 ms
- editor-screen-light: window on screen after 45 ms
- export of 960 x 600 with 13 annotations: 23 ms
- text ink while editing: 598,480 45x9; after commit: 599,480 44x8 (window pixels)
- snapshot: `snapshots/editor-window-dark.png`
- snapshot: `snapshots/editor-screen-dark.png`
- snapshot: `snapshots/editor-window-light.png`
- snapshot: `snapshots/editor-screen-light.png`
- snapshot: `snapshots/editor-export-all-types.png`
- snapshot: `snapshots/editor-export-closeup-arrow-steps.png`
- snapshot: `snapshots/editor-export-closeup-text-redaction.png`
- snapshot: `snapshots/editor-export-cropped.png`
- snapshot: `snapshots/editor-window-cropped.png`
- snapshot: `snapshots/editor-window-100pct.png`
- snapshot: `snapshots/editor-window-text-editing.png`
- snapshot: `snapshots/editor-window-text-committed.png`
- snapshot: `snapshots/editor-window-reopened.png`

## Editor.FileAndPlacement
- main window bounds: 410,156 1100x720 on a monitor at 96 dpi
- snapshot: `snapshots/editor-saved-file.png`

## Editor.HideSensitive
- snapshot: `snapshots/editor-hide-sensitive.png`

## Editor.LargeImage
- opening a 2000 x 30000 image: 805 ms
- export of 2000 x 30000: 1763 ms
- snapshot: `snapshots/editor-large-window.png`
- snapshot: `snapshots/editor-large-export-preview.png`
- snapshot: `snapshots/editor-large-export-bottom.png`

## Editor.Presets
- snapshot: `snapshots/editor-presets.png`

## Editor.StartTool
- snapshot: `snapshots/editor-start-default.png`
- snapshot: `snapshots/editor-start-rectangle.png`
- snapshot: `snapshots/editor-start-highlighter.png`

## Foundation.CapturePipeline
- Saved as Screenshot 2026-12-09 181923.png
- Available modes: Capture, CaptureAndEdit, Record, Scroll, Ocr

## Foundation.Clipboard
- SetImage for 1920x1080 took 50 ms (target: under 100 ms on a typical laptop): DIB built in 4 ms, PNG (38 KB, encoded in parallel) ready at 43 ms, clipboard call 6 ms, total 49 ms.
- Alone: DIB 4 ms, PNG encode 47 ms, GDI+ bitmap conversion (the previous path) 2 ms.
- Second SetImage (warm): DIB built in 4 ms, PNG (38 KB, encoded in parallel) ready at 43 ms, clipboard call 8 ms, total 51 ms.

## Foundation.Hotkeys
- capture.region: Ctrl+PrtScn -> Registered
- capture.region.edit: Ctrl+Shift+PrtScn -> Registered
- capture.window: Alt+PrtScn -> Registered
- capture.fullscreen: Shift+PrtScn -> Registered
- capture.scroll: unassigned -> Unassigned
- tools.record: unassigned -> Unassigned
- tools.ocr: unassigned -> Unassigned
- tools.pin-clipboard: unassigned -> Unassigned
- tools.edit-clipboard: unassigned -> Unassigned
- tools.open-image: unassigned -> Unassigned
- app.open-folder: unassigned -> Unassigned
- app.settings: unassigned -> Unassigned
- guide.start: unassigned -> Unassigned
- guide.step: Ctrl+Alt+PrtScn -> Registered
- guide.open: unassigned -> Unassigned
- app.open: unassigned -> Unassigned

## Foundation.ImageCodec
- JPEG: 0 of 5917 pixels differ in brightness by more than 12; worst mean channel shift 0.03.

## Foundation.Paths
- Exe: D:\a\crispshot\crispshot\.artifacts\bin\CrispShot\release\CrispShot.exe
- Settings file: D:\a\_temp\selftest\appdata\settings.json
- Default captures folder: C:\Users\runneradmin\Pictures\CrispShot
- Start with Windows is off (registry not modified by the self-test).

## Foundation.ScreenCapture
- 1 monitor(s); virtual screen 0,0 1920x1080.
- Monitor \\.\DISPLAY1 0,0 1920x1080 @96dpi primary
- Virtual screen captured in 40 ms.
- Requested window bounds 809,414 301x203, actual 809,414 301x203, scale 1.
- Test-window colour fills 100.0% of the captured rectangle.
- No monitor at negative coordinates; that path was not exercised.
- snapshot: `snapshots/foundation-capture-window.png`

## Foundation.Settings
- App settings file: D:\a\_temp\selftest\appdata\settings.json

## Foundation.ThemeGallery
- snapshot: `snapshots/theme-gallery-dark.png`
- snapshot: `snapshots/theme-window-dark.png`
- snapshot: `snapshots/theme-combo-dark.png`
- snapshot: `snapshots/theme-menu-dark.png`
- snapshot: `snapshots/theme-tooltip-dark.png`
- snapshot: `snapshots/theme-gallery-light.png`
- snapshot: `snapshots/theme-window-light.png`
- snapshot: `snapshots/theme-combo-light.png`
- snapshot: `snapshots/theme-menu-light.png`
- snapshot: `snapshots/theme-tooltip-light.png`

## Foundation.TrayMenu
- Capture region shows hotkey text "Ctrl+PrtScn".
- Tray icon size in use: 16 px.
- snapshot: `snapshots/tray-menu-dark.png`
- snapshot: `snapshots/tray-menu-dark-screen.png`
- snapshot: `snapshots/tray-menu-light.png`
- snapshot: `snapshots/tray-menu-light-screen.png`

## Foundation.WindowChrome
- dark: first frame on screen after 22 ms.
- dark: window bounds 500,276 520x280, active True; top-left corner pixel #8B9BA7 (backdrop #9AB4C8 means rounded corners).
- dark: flyout bounds 1080,296 314x142; background pixel #3C3C3C, top-left corner pixel #3C3C3C.
- light: first frame on screen after 16 ms.
- light: window bounds 500,276 520x280, active True; top-left corner pixel #8B9BA7 (backdrop #9AB4C8 means rounded corners).
- light: flyout bounds 1080,296 314x142; background pixel #EDEDED, top-left corner pixel #EDEDED.
- Maximised: content 0,0 1920x1032, work area 0,0 1920x1032, monitor 0,0 1920x1080.
- snapshot: `snapshots/window-screen-dark.png`
- snapshot: `snapshots/flyout-screen-dark.png`
- snapshot: `snapshots/window-screen-light.png`
- snapshot: `snapshots/flyout-screen-light.png`
- snapshot: `snapshots/window-maximised-caption.png`

## Foundation.WindowFinder
- 1 top-level windows of other apps enumerated in 0 ms.
- Foreground window of another app: none

## Foundation.WindowFirstFrame
- FluentWindows shown right after a close: 0/24 unpainted at the end; 9 repaired by the guard, 0 resizes; Show to correct pixels: median 45 ms, worst 174 ms, 9 over 120 ms.
- Flyouts shown right after a close: 0/24 unpainted at the end; 9 repaired by the guard, 0 resizes; Show to correct: median 47 ms, worst 189 ms.
- Thin and tiny windows shown right after a close: 0/48 unpainted; 28 blind redraws; worst 149 ms from Show until all of a group were correct.
- Control group (500 ms after a close): 12 windows, guard found 0 unpainted, 0 repairs, 0 resizes.
- Editor opened normally: 1 window(s), 0 resizes by the guard.
- Guard totals: 181 windows guarded, 169 checks, 23 found unpainted, 18 repaired (23 RedrawWindow, 0 background toggles, 0 resizes), 0 gave up, 0 could not be read back, 0 blind redraws for windows excluded from capture, 28 for windows too small to judge; slowest repair 200 ms after the window became visible.

## Guide.Clicks
- Registered raw input devices: 1/2.
- Save draft: Click **Save draft**.
- Remember me: Select the **Remember me** check box.
- Privacy policy: Click the **Privacy policy** link.
- Email address: Click the **Email address** field.
- Save draft: Right-click **Save draft**.
- Double-click title: Double-click **Save draft**.

## Guide.Session
- snapshot: `snapshots/guide-step-1.png`

## Guide.Snapshots
- snapshot: `snapshots/guide-hud-dark-screen.png`
- snapshot: `snapshots/guide-hud-dark.png`
- snapshot: `snapshots/guide-hud-paused-dark.png`
- snapshot: `snapshots/guide-start-panel-dark-screen.png`
- snapshot: `snapshots/guide-start-panel-dark.png`
- snapshot: `snapshots/guide-hud-light-screen.png`
- snapshot: `snapshots/guide-hud-light.png`
- snapshot: `snapshots/guide-hud-paused-light.png`
- snapshot: `snapshots/guide-start-panel-light-screen.png`
- snapshot: `snapshots/guide-start-panel-light.png`
- snapshot: `snapshots/guide-click-marker-white.png`
- snapshot: `snapshots/guide-click-marker-black.png`

## Guides.Autosave
- snapshot: `snapshots/guide-recover-offer.png`

## Guides.SensitiveData
- Found: Email in step 1, Phone in step 1, LongNumber in step 2, Term in step 2
- snapshot: `snapshots/guide-sensitive-panel-dark.png`
- snapshot: `snapshots/guide-sensitive-panel-light.png`

## Guides.View
- snapshot: `snapshots/guide-screen-howto-dark.png`
- snapshot: `snapshots/guide-rendered-howto-dark.png`
- snapshot: `snapshots/guide-screen-howto-light.png`
- snapshot: `snapshots/guide-rendered-howto-light.png`
- snapshot: `snapshots/guide-screen-evidence-dark.png`
- snapshot: `snapshots/guide-rendered-evidence-dark.png`
- snapshot: `snapshots/guide-screen-evidence-light.png`
- snapshot: `snapshots/guide-rendered-evidence-light.png`
- snapshot: `snapshots/guide-view-evidence-filled.png`

## Home.RecentScroll
- snapshot: `snapshots/home-recent-scroll-minimum.png`

## Home.Taskbar
- Real Start menu shortcut present: False (not modified by the self-test).

## Home.WhatsNew
- snapshot: `snapshots/home-whats-new-dark.png`
- snapshot: `snapshots/home-whats-new-light.png`

## Home.Window
- snapshot: `snapshots/home-screen-empty-dark.png`
- snapshot: `snapshots/home-rendered-empty-dark.png`
- snapshot: `snapshots/home-screen-empty-light.png`
- snapshot: `snapshots/home-rendered-empty-light.png`
- snapshot: `snapshots/home-screen-loaded-dark.png`
- snapshot: `snapshots/home-rendered-loaded-dark.png`
- snapshot: `snapshots/home-screen-loaded-light.png`
- snapshot: `snapshots/home-rendered-loaded-light.png`
- snapshot: `snapshots/home-minimum-size.png`
- snapshot: `snapshots/home-minimum-size-empty.png`

## Ocr.Recognize
- OCR languages: en-US; max image dimension 10000.
- Upscaled: 3 lines, similarity 1.000, language en-US; text saved to ocr-recognised-upscaled.txt.
- Original size: 3 lines, similarity 1.000, language en-US; text saved to ocr-recognised.txt.
- Automatic language picked en-US.
- snapshot: `snapshots/ocr-input.png`

## Ocr.ResultWindowSnapshots
- snapshot: `snapshots/ocr-result-dark-screen.png`
- snapshot: `snapshots/ocr-result-dark.png`
- snapshot: `snapshots/ocr-result-light-screen.png`
- snapshot: `snapshots/ocr-result-light.png`

## Overlay.Live
- Overlay visible 96 ms after the trigger (includes window enumeration and the screen freeze).
- Breakdown: enumerate 2 windows 4 ms, freeze 36 ms, create window 7 ms (dim pass alongside), wait for dim pass 0 ms, first paint and show 46 ms [ShowDialog until Shown 21 ms with 0 full paints, first paint 25 ms, uncloak 0 ms; activation afterwards 0 ms], total 96 ms.
- snapshot: `snapshots/overlay-live-drag.png`
- snapshot: `snapshots/overlay-live-result.png`

## Overlay.Snapshots
- Full two-monitor render (2880x1000) took 23 ms.
- snapshot: `snapshots/overlay-hover-window.png`
- snapshot: `snapshots/overlay-drag-label-magnifier.png`
- snapshot: `snapshots/overlay-drag-edges.png`
- snapshot: `snapshots/overlay-hints-capture.png`
- snapshot: `snapshots/overlay-hints-edit.png`
- snapshot: `snapshots/overlay-hints-text.png`
- snapshot: `snapshots/overlay-hints-record.png`
- snapshot: `snapshots/overlay-hints-scroll.png`
- snapshot: `snapshots/overlay-hints-fixed-record.png`
- snapshot: `snapshots/overlay-adjust-handles.png`
- snapshot: `snapshots/overlay-two-monitors-mixed-dpi.png`
- snapshot: `snapshots/overlay-two-monitors-hover-left.png`

## Overlay.WarmUp
- Warm-up took 17 ms.

## Pin.Window
- pin-screen-dark: card background #3C3C3C after 43 ms.
- pin-screen-dark: bounds 115,115 330x210, top-left corner pixel #3C3C3C (backdrop #5B7FA6 there means rounded corners).
- pin-screen-light: card background #EDEDED after 35 ms.
- pin-screen-light: bounds 115,115 330x210, top-left corner pixel #EDEDED (backdrop #5B7FA6 there means rounded corners).
- snapshot: `snapshots/pin-screen-dark.png`
- snapshot: `snapshots/pin-dark.png`
- snapshot: `snapshots/pin-menu-dark.png`
- snapshot: `snapshots/pin-zoom-chip-dark.png`
- snapshot: `snapshots/pin-screen-light.png`
- snapshot: `snapshots/pin-light.png`
- snapshot: `snapshots/pin-menu-light.png`
- snapshot: `snapshots/pin-zoom-chip-light.png`

## Recording.ControlBar
- snapshot: `snapshots/recording-bar-light.png`
- snapshot: `snapshots/recording-bar-paused-light.png`
- snapshot: `snapshots/recording-bar-countdown-light.png`
- snapshot: `snapshots/recording-bar-dark.png`
- snapshot: `snapshots/recording-bar-paused-dark.png`
- snapshot: `snapshots/recording-bar-countdown-dark.png`

## Recording.EndToEnd
- Test window requested at 720,320 480x272, actual 720,320 480x272.
- mp4: bar placed at 834,602 252x43, actual 834,602 252x43.
- mp4: H.264 480x272 at 30 fps, 500 kbit/s, hardware encoder allowed; 64 frames captured, 64 written, 0 dropped, 0 slots missed, duration 2125 ms.
- Wrote recording-test.mp4 (9 KB).
- mp4: decoded 64 frames 480x272, last at 2100 ms.
- mp4: 64 frames in the file; expected 64 = 64 written + 0 dropped (encoder behind, at no time) + 0 missed slots (late grabs, at no time), the last two repeated by the constant-rate encoder.
- gif: bar placed at 834,602 252x43, actual 834,602 252x43.
- gif: GIF 480x272; 32 frames captured, 32 written, 0 dropped, 0 slots missed, duration 2127 ms.
- Wrote recording-test.gif (7 KB).
- snapshot: `snapshots/recording-bar-live-paused.png`
- snapshot: `snapshots/recording-bar-live.png`
- snapshot: `snapshots/recording-test-mp4-frame0.png`
- snapshot: `snapshots/recording-test-gif-frame0.png`

## Recording.GifSynthetic
- Wrote recording-synthetic.gif (6 KB).
- snapshot: `snapshots/recording-synthetic-gif-frame0.png`

## Recording.Layout
- snapshot: `snapshots/recording-test-pattern.png`

## Recording.Mp4Synthetic
- Writer: H.264 320x240 at 30 fps, 500 kbit/s, hardware encoder allowed, 60 samples.
- Wrote recording-synthetic.mp4 (6 KB).
- Decoded 60 frames, 320x240, last at 1966.6666 ms, stride 1280.
- snapshot: `snapshots/recording-synthetic-mp4-frame0.png`

## Recording.OverlayOnScreen
- snapshot: `snapshots/recording-overlay-screen-light.png`
- snapshot: `snapshots/recording-bar-screen-light.png`
- snapshot: `snapshots/recording-bar-screen-countdown-light.png`
- snapshot: `snapshots/recording-overlay-screen-dark.png`
- snapshot: `snapshots/recording-bar-screen-dark.png`
- snapshot: `snapshots/recording-bar-screen-countdown-dark.png`
- snapshot: `snapshots/recording-overlay-excluded.png`

## Scrolling.Capture
- INPUT size 40 bytes (64-bit process).
- plain page: scale 1, capture region 720,156 480x432.
- plain page: WheelScrollDriver ended with EndOfPage.
- plain page: 12 frame(s), units [3,4,4,4,4,4,4,4,4,4,4,5,6], steps [144,192,192,192,192,192,192,192,192,192,144] px, bands top 48, bottom 0, cropped 0 px, 480x2448, 3447 ms; 204 px and 287 ms per frame (first run of this page: 41 frames, 6.3 s).
- plain page: 0 columns cropped at the right edge, inside the 12 px overlay scroll bar; stitched width 480 of 480.
- plain page: pixels differing from the reference: 0.00%.
- sticky header and repeated rows: scale 1, capture region 720,156 480x432.
- sticky header and repeated rows: WheelScrollDriver ended with EndOfPage.
- sticky header and repeated rows: 12 frame(s), units [3,4,5,4,4,4,4,4,4,4,4,5,6], steps [144,144,240,192,192,192,192,192,192,192,144] px, bands top 48, bottom 0, cropped 0 px, 480x2448, 3472 ms; 204 px and 289 ms per frame (first run of this page: 41 frames, 6.3 s).
- sticky header and repeated rows: 0 columns cropped at the right edge, inside the 12 px overlay scroll bar; stitched width 480 of 480.
- sticky header and repeated rows: pixels differing from the reference: 0.00%.
- snapshot: `snapshots/scrolling-stitched.png`
- snapshot: `snapshots/scrolling-expected.png`
- snapshot: `snapshots/scrolling-sticky-stitched.png`
- snapshot: `snapshots/scrolling-sticky-expected.png`

## Scrolling.HudSnapshots
- snapshot: `snapshots/scrolling-hud-dark-screen.png`
- snapshot: `snapshots/scrolling-hud-dark.png`
- snapshot: `snapshots/scrolling-hud-light-screen.png`
- snapshot: `snapshots/scrolling-hud-light.png`

## Settings.FolderPicker
- Folder picker: shown and cancelled in 1401 ms; closed 86 ms after WM_CLOSE.
- snapshot: `snapshots/settings-folder-picker.png`

## Settings.HotkeyBox
- Ctrl+Alt+Shift+F9 status on this machine: Registered.
- snapshot: `snapshots/settings-hotkeybox-idle-dark.png`
- snapshot: `snapshots/settings-hotkeybox-recording-dark.png`
- snapshot: `snapshots/settings-hotkeybox-conflict-dark.png`
- snapshot: `snapshots/settings-hotkeybox-idle-light.png`
- snapshot: `snapshots/settings-hotkeybox-recording-light.png`
- snapshot: `snapshots/settings-hotkeybox-conflict-light.png`

## Settings.Pages
- snapshot: `snapshots/settings-general-dark.png`
- snapshot: `snapshots/settings-capture-dark.png`
- snapshot: `snapshots/settings-capture-dark-full.png`
- snapshot: `snapshots/settings-hotkeys-dark.png`
- snapshot: `snapshots/settings-hotkeys-dark-full.png`
- snapshot: `snapshots/settings-toast-dark.png`
- snapshot: `snapshots/settings-editor-dark.png`
- snapshot: `snapshots/settings-editor-dark-full.png`
- snapshot: `snapshots/settings-recording-dark.png`
- snapshot: `snapshots/settings-scrolling-dark.png`
- snapshot: `snapshots/settings-ocr-dark.png`
- snapshot: `snapshots/settings-guides-dark.png`
- snapshot: `snapshots/settings-about-dark.png`
- snapshot: `snapshots/settings-general-light.png`
- snapshot: `snapshots/settings-capture-light.png`
- snapshot: `snapshots/settings-capture-light-full.png`
- snapshot: `snapshots/settings-hotkeys-light.png`
- snapshot: `snapshots/settings-hotkeys-light-full.png`
- snapshot: `snapshots/settings-toast-light.png`
- snapshot: `snapshots/settings-editor-light.png`
- snapshot: `snapshots/settings-editor-light-full.png`
- snapshot: `snapshots/settings-recording-light.png`
- snapshot: `snapshots/settings-scrolling-light.png`
- snapshot: `snapshots/settings-ocr-light.png`
- snapshot: `snapshots/settings-guides-light.png`
- snapshot: `snapshots/settings-about-light.png`

## Settings.Screen
- dark: settings window 440,156 1040x720, first frame after 52 ms.
- dark: welcome flyout 1514,529 394x491.
- light: settings window 440,156 1040x720, first frame after 19 ms.
- light: welcome flyout 1514,529 394x491.
- snapshot: `snapshots/settings-screen-dark.png`
- snapshot: `snapshots/settings-welcome-screen-dark.png`
- snapshot: `snapshots/settings-screen-light.png`
- snapshot: `snapshots/settings-welcome-screen-light.png`

## Settings.StartColor
- snapshot: `snapshots/settings-editor-start-colour.png`

## Settings.Welcome
- Flyout 1514,529 394x491 in work area 0,0 1920x1032.
- snapshot: `snapshots/settings-welcome-dark.png`
- snapshot: `snapshots/settings-welcome-light.png`

## Store.Screenshots
- Released 1 image(s) earlier tests left in the main window.
- store-screenshots/01-editor.png: 301 KB, 1375 colours in the centre
- store-screenshots/02-capture-overlay.png: 193 KB, 448 colours in the centre
- store-screenshots/03-guide-builder.png: 242 KB, 804 colours in the centre
- store-screenshots/04-settings-shortcuts.png: 219 KB, 233 colours in the centre
- store-screenshots/05-grab-text.png: 227 KB, 661 colours in the centre

## Toast.Windows
- toast-screen-capture-dark: card background #3C3C3C after 41 ms.
- toast-screen-capture-dark: bounds 1630,812 278x208, top-left corner pixel #3C3C3C (backdrop #5B7FA6 there means rounded corners).
- toast-screen-capture-hover-dark: card background #3C3C3C after 60 ms.
- toast-screen-capture-hover-dark: bounds 1630,812 278x208, top-left corner pixel #3C3C3C (backdrop #5B7FA6 there means rounded corners).
- toast-screen-stack-dark: card background #3C3C3C after 45 ms.
- toast-screen-stack-dark: bounds 1630,536 278x208, top-left corner pixel #3C3C3C (backdrop #5B7FA6 there means rounded corners).
- toast-screen-capture-light: card background #EDEDED after 49 ms.
- toast-screen-capture-light: bounds 1630,812 278x208, top-left corner pixel #EDEDED (backdrop #5B7FA6 there means rounded corners).
- toast-screen-capture-hover-light: card background #EDEDED after 58 ms.
- toast-screen-capture-hover-light: bounds 1630,812 278x208, top-left corner pixel #EDEDED (backdrop #5B7FA6 there means rounded corners).
- toast-screen-stack-light: card background #EDEDED after 101 ms.
- toast-screen-stack-light: bounds 1630,536 278x208, top-left corner pixel #EDEDED (backdrop #5B7FA6 there means rounded corners).
- snapshot: `snapshots/toast-capture-dark.png`
- snapshot: `snapshots/toast-capture-hover-dark.png`
- snapshot: `snapshots/toast-file-hover-dark.png`
- snapshot: `snapshots/toast-message-success-dark.png`
- snapshot: `snapshots/toast-message-error-dark.png`
- snapshot: `snapshots/toast-screen-capture-dark.png`
- snapshot: `snapshots/toast-screen-capture-hover-dark.png`
- snapshot: `snapshots/toast-screen-stack-dark.png`
- snapshot: `snapshots/toast-capture-light.png`
- snapshot: `snapshots/toast-capture-hover-light.png`
- snapshot: `snapshots/toast-file-hover-light.png`
- snapshot: `snapshots/toast-message-success-light.png`
- snapshot: `snapshots/toast-message-error-light.png`
- snapshot: `snapshots/toast-screen-capture-light.png`
- snapshot: `snapshots/toast-screen-capture-hover-light.png`
- snapshot: `snapshots/toast-screen-stack-light.png`
