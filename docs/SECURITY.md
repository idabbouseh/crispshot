# CrispShot security review notes

This document is for an IT or security reviewer deciding whether CrispShot may be used on managed
Windows laptops. It describes what the tool does and does not do, where data goes, every location
it writes to, every Windows API it calls and why, what it never does, how those claims are
enforced and how to check them independently, how the release is built, and the known limitations.
Every statement here was checked against the source code at the time of writing; file paths are
given so you can check them too. Where something has not been verified, this document says so.

## Contents

- [Summary](#summary)
- [What CrispShot does](#what-crispshot-does)
- [Data flows](#data-flows)
- [Where it writes](#where-it-writes)
- [What it reads from the system](#what-it-reads-from-the-system)
- [Windows APIs used](#windows-apis-used)
- [What it never does](#what-it-never-does)
- [How the claims are enforced](#how-the-claims-are-enforced)
- [How to verify independently](#how-to-verify-independently)
- [Microsoft Store edition](#microsoft-store-edition)
- [Build and release](#build-and-release)
- [Known limitations and caveats](#known-limitations-and-caveats)

## Summary

- One unsigned, portable `CrispShot.exe` (about 1 MB), a .NET Framework 4.8 WPF/WinForms app.
  No installer, no services, no drivers, no other files. It runs as the signed-in user with the
  manifest level `asInvoker`.
- No network code. No uploads, update checks or telemetry. A test fails the build if the exe
  references networking types, assemblies or DLLs.
- No keyboard or mouse hooks. Global shortcuts use `RegisterHotKey`. Only while a guide is being
  recorded with **Capture a step on every mouse click** switched on (off by default, chosen per
  guide), CrispShot registers for mouse button events through Raw Input; it never registers for
  keyboard input. See [Guide Builder](#guide-builder-raw-input-ui-automation-and-ocr). A test
  fails the build if the exe imports `SetWindowsHookEx`, and a unit test checks that the Raw Input
  registration asks for the mouse only.
- Writes only to: the captures folder (default `Pictures\CrispShot`), `%APPDATA%\CrispShot` (or a
  `settings.json` next to the exe), `%LOCALAPPDATA%\CrispShot`, one HKCU `Run` value that
  exists only while the user has turned on Start with Windows, and one Start menu shortcut that
  exists only while the user has turned on Show in Start menu. Windows itself also stores the
  taskbar jump list (four task links) for the app.
- Synthetic input (`SendInput`) is sent only during a scrolling capture the user started.
- Screenshots being marked up (the unmarked image, the drawings and the undo history) are held in
  memory only. Only the flattened image (what the user sees, redactions burned in) is written,
  to the capture's own file, and only for CrispShot's own captures: an image opened from outside
  the captures folder is written only by an explicit Save or Save as (unsaved markup goes into a
  new copy in the captures folder). No annotation sidecar, no unredacted copy, no temp copy.
  The exception is a guide (Guide Builder): its `.crispguide` file and its working copy keep each
  step's screenshot and its editable markup, with every redaction burned into the screenshot.
- Starting a newer version asks an older running copy to exit, over CrispShot's own message
  window. A copy older than 0.3, which does not understand the request, is ended with
  `TerminateProcess` after two seconds, but only when its exe has the same file name and a lower
  file version. See [Updating: taking over from an older copy](#updating-taking-over-from-an-older-copy).
- No third-party runtime libraries. Only .NET Framework 4.8 in-box assemblies and Windows APIs.
- A Microsoft Store edition wraps the same exe in a full-trust MSIX package whose only capability
  is `runFullTrust`. There it uses the package's startup task instead of the `Run` value and
  writes no Start menu shortcut. See [Microsoft Store edition](#microsoft-store-edition).
- Test status: built and unit-tested on Linux and on a GitHub-hosted Windows Server 2025 runner.
  On that runner the app's built-in self-test (52 checks) passes on a real desktop, including the Guide
  Builder, MP4 and GIF recording, scrolling capture, OCR, the selection overlay and the editor's exported
  image. Not yet confirmed on a physical laptop, on mixed-DPI multi-monitor setups, under
  corporate endpoint protection, on Windows 10, or on ARM64.

## What CrispShot does

CrispShot runs as a tray icon. On a global shortcut or a tray menu choice it can:

- take a screenshot of a region, a window or one monitor, using GDI `BitBlt` from the screen;
- copy it to the clipboard, save it to the captures folder, and show a preview window;
- open each capture (or an opened image) in its main window to mark it up, and write the flattened
  result as PNG or JPG back to the capture's file;
- record a screen region to MP4 (Windows Media Foundation H.264 encoder) or GIF (its own encoder),
  video only, no audio;
- capture a long page by scrolling the window under the selection and stitching the frames;
- recognise text in a region with the Windows built-in OCR engine (`Windows.Media.Ocr`) and copy
  it to the clipboard;
- show an image as an always-on-top "pinned" window;
- record a task as a guide (Guide Builder): one screenshot per step, taken on a shortcut or, when
  the user switches it on for that guide, on every mouse click; edit it; check it for sensitive
  text with the same OCR engine; save it as a `.crispguide` file; and export it as Word,
  PowerPoint, a web page, Markdown, or rich text on the clipboard.

Nothing is captured unless the user starts a capture with a shortcut, the tray icon or the command
line.

Command line (also forwarded to an already running instance): `capture region|window|fullscreen|scroll`,
`record`, `ocr`, `settings`, `edit <file>`, and `--selftest <dir> [--filter <text>]` (see
[Self-test mode](#self-test-mode)). Source: `src/CrispShot/Core/CommandLine/CommandLineParser.cs`.

## Data flows

Nothing leaves the machine through CrispShot. All processing (capture, annotation, encoding,
stitching, text recognition) happens in the process, on the local machine.

Captured content goes only where the user's action or settings send it:

| Destination | When | Notes |
|---|---|---|
| Clipboard | After each screenshot (setting **Copy to clipboard**, on by default); on Copy (or Enter) in the main window, preview or pin; after text grab (setting **Copy text automatically**, on by default); "Copy file" for recordings (as a file drop); the overlay's colour picker (a `#RRGGBB` string). | Standard clipboard. Images are placed as a 32-bit device-independent bitmap (`CF_DIB`, built directly from the pixels with opaque alpha) plus a `PNG` stream, copied into the clipboard so they survive CrispShot exiting. If the user has turned on Windows clipboard history or cloud clipboard, Windows handles that copy; CrispShot does not set the clipboard formats that opt out of clipboard history. |
| Captures folder | After each screenshot (setting **Save to file**, on by default); every finished recording. | Default `Pictures\CrispShot\<yyyy>-<MM>`. See the OneDrive caveat in [Known limitations](#known-limitations-and-caveats). |
| A file the user chooses | Save as in the main window, preview or pin window; Save for a guide (`.crispguide`); Export of a guide (`.docx`, `.pptx`, `.html`, or a folder with `guide.md` and `images/`). | Standard Save dialog. Exports are local files only: nothing is uploaded or shared by CrispShot. Every exported picture is flattened, so redactions are final. With **Open the file after export** (on by default) the file is opened in the app Windows associates with it. |
| Clipboard (guides) | "Copy for Word or Outlook" in the Guide view. | Rich text (`CF_RTF`, pictures embedded as PNG) plus plain text. |
| Another app | Only when the user drags the preview into it, or pastes. | The drag provides a PNG file path (the saved capture, or a copy in the temp folder). |
| Log file | Always, for events and errors. | Contains timings, sizes, counts, error messages and file paths. By design it does not contain window titles, clipboard contents, recognised text or image content (`src/CrispShot/Platform/Log.cs`). File paths include the Windows user name and, if the user put `{title}` in the file name pattern, a window title. |

Window titles and process names are read for two purposes only: to highlight and outline the
window under the pointer during selection, and to fill the `{title}` and `{process}` tokens of the
file name pattern. The default pattern uses neither.

Text recognition uses `Windows.Media.Ocr`, the on-device engine that ships with Windows, called
through reflection (see [Windows Runtime](#windows-runtime-ocr)). CrispShot passes it the selected
pixels and receives text; no other component is involved.

### Guide Builder: Raw Input, UI Automation and OCR

- **Raw Input (mouse buttons only).** What: `RegisterRawInputDevices` for usage page 1, usage 2
  (the mouse) with `RIDEV_INPUTSINK`, delivered to a hidden, zero-size window of CrispShot's
  own; `GetRawInputData` reads the report and only the button-down flags are used. Movement and
  the wheel are ignored; the keyboard is never registered. When: only while a guide is being
  recorded with **Capture a step on every mouse click** switched on (off by default, and off
  again for every new guide); the registration is removed (`RIDEV_REMOVE`) when the recording
  pauses or finishes. Why: so a step is captured at the moment of the click, before the clicked
  app reacts. Raw Input is a notification: it cannot block, change or inject input, and it is not
  a hook. Clicks on CrispShot's own windows are ignored. Source: `Features/Guides/GuideRawMouse.cs`
  (the whole mechanism, in one small file) and `Core/Guides/ClickCapture.cs`.
- **UI Automation.** When a guide step is captured, CrispShot asks UI Automation
  (`AutomationElement.FromPoint`, in-box `UIAutomationClient`) for the name and control type of the
  control under the pointer, off the UI thread with a 400 ms limit, to write a step title such as
  "Click **Save**." It reads nothing else from the other app, and the window title and process
  name it also notes are used only while recording and never saved. Source:
  `Features/Guides/StepTargetResolver.cs`.
- **OCR over step images.** When UI Automation gives no name, a small area of the step image
  around the click is recognised to find the nearest word. "Check for sensitive data" recognises
  the text of every step image, on a background thread, to find email addresses, phone numbers,
  long numbers and the user's always-hide words. Both use the same on-device engine as text grab.
- None of these names, titles or recognised texts are written to the log.

## Where it writes

These are all the locations CrispShot writes to in normal use. They come from
`src/CrispShot/Platform/Paths.cs`, `Platform/SettingsStore.cs`, `Platform/Log.cs`,
`Platform/ImageCodec.cs`, `Platform/Autostart.cs`, `Platform/StartMenuShortcut.cs`,
`Features/Home/AppJumpList.cs`, `Shell/CaptureCoordinator.cs`,
`Features/Recording/RecordingController.cs` and `Features/Toast/ToastService.cs`.

### Files and folders

| Location | Contents | Written when |
|---|---|---|
| Captures folder: setting `Capture.SaveFolder`; empty (default) means `Pictures\CrispShot`, following a redirected Pictures folder. Monthly subfolder `<yyyy>-<MM>` unless `Capture.MonthlySubfolders` is off. A relative path is resolved against the exe's folder; environment variables are expanded. | Screenshots (`Screenshot <date> <time>.png` or `.jpg` by default) and recordings (`Recording <date> <time>.mp4` or `.gif`). Images are written to a hidden `.<guid>.tmp` file in the same folder and then renamed. | Every screenshot when **Save to file** is on; every finished recording; the flattened, marked-up image written back over the item's file when the user switches to another item, copies, minimises the main window, exits, or presses Save. An image the user opened from outside the captures folder is never written automatically: only Save or Save as write it, and markup that was not saved when the image leaves the in-memory set or the app exits is saved here as a new file (the original is left unchanged). A pasted image that leaves the in-memory set (more than 12 items or about 300 MB) is saved here as a new screenshot when **Save to file** is on. |
| `<captures folder>\Guides\*.crispguide` (default for guides; the user can choose any folder) | A zip with `guide.json` (title, mode, step titles and descriptions, times, test evidence fields, the guide's always-hide words), `steps/NNN.png` (each step's screenshot with every redaction burned in) and `steps/NNN.annotations.json` (the other markup, still editable). No window titles or app names. | On Save in the Guide view. A finished recording opens in the Guide view unsaved; when another guide is opened while one has unsaved changes, the open one is saved here first so nothing is lost. |
| `%LOCALAPPDATA%\CrispShot\guides\<id>.crispguide` and `<id>.crispguide.origin` | The working copy of the guide that is open, in the same format as a saved guide (redactions burned in), and the path of the file it was opened from, if any. | About two seconds after each change while a guide is open, and at exit. Removed when the guide is closed, or after it is recovered or discarded at the next start. |
| `%APPDATA%\CrispShot\settings.json` | Preferences only: switches, numbers, hotkey bindings, the last colour and size per editor tool, the OCR language tag, the captures folder path. No captured content. | Shortly after a setting changes, and on exit. Written to `settings.json.<ticks>.tmp` and then swapped in (`File.Replace`). |
| `%APPDATA%\CrispShot\settings.json.bad` | A copy of a settings file that could not be parsed. | Only when the settings file is corrupt. |
| `settings.json` next to `CrispShot.exe` (portable mode) | Same as above. Used instead of `%APPDATA%` only if this file already exists; CrispShot never creates it. | Same as above. |
| `%LOCALAPPDATA%\CrispShot\logs\crispshot.log`, `crispshot.1.log`, `crispshot.2.log` | Text log, 1 MB per file, three files kept. | Continuously. Also in portable mode. |
| `%LOCALAPPDATA%\CrispShot\temp\` | Recordings while they are being encoded (moved into the captures folder when finished); a PNG when a capture is dragged out of the preview before it has been saved. | During recording and drag. Files older than one day are deleted at startup. |
| `%APPDATA%\Microsoft\Windows\Start Menu\Programs\CrispShot.lnk` | A shortcut to the exe (no arguments) carrying the app's AppUserModelID `CrispShot.CrispShot`, written with the shell's `ShellLink` object. | Created only when the user turns on **Show in Start menu** (off by default; the main window offers it once); deleted when they turn it off. At startup, if the shortcut exists but points to another path (the exe was moved), it is rewritten to point to the running exe. |
| The taskbar jump list, stored by Windows under the app's AppUserModelID (`%APPDATA%\Microsoft\Windows\Recent\CustomDestinations`) | Four tasks: Capture region, Capture full screen, Record screen, Grab text. Each starts the exe with a command verb. No file names or recent items. | At startup, through WPF's `System.Windows.Shell.JumpList`; Windows writes the file. |
| A path the user picks in a Save dialog | The image. | On Save as. |
| Recycle Bin | A recording the user deletes from its preview (`SHFileOperation` with undo). | On Delete in a recording preview. |

### Registry

| Key | Value | Data | Written when |
|---|---|---|---|
| `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` | `CrispShot` (REG_SZ) | The quoted full path of the exe followed by `--autostart`, for example `"C:\Users\<user>\Documents\Tools\CrispShot.exe" --autostart` (the argument keeps a sign-in start in the tray, without the main window) | Created only when the user turns on **Start with Windows** (off by default); deleted when they turn it off. At startup a value that points to this exe without `--autostart` (written by version 0.1) is rewritten with it. |

There are no other registry writes. No HKLM access of any kind. Source:
`src/CrispShot/Platform/Autostart.cs`; the only call sites are the settings change handler and
the startup repair in `Shell/AppHost.cs`, both skipped in self-test mode.

### Other system objects

| Object | Purpose |
|---|---|
| Named mutex `Local\CrispShot.SingleInstance` | One instance per user session. |
| Message-only windows `CrispShot.Ipc` and `CrispShot.Hotkeys`, and a hidden helper window `CrispShot.TrayHelper` | Receiving forwarded command lines and the handover request from a newer copy (`WM_COPYDATA`), hotkey messages and the tray menu. |
| Tray icon (`NotifyIcon`) and the main window | The user interface. |
| Process AppUserModelID `CrispShot.CrispShot` (`SetCurrentProcessExplicitAppUserModelID`) | Groups CrispShot's windows under one taskbar button, which the user can pin; ties the jump list and the Start menu shortcut to the app. Process-wide, not stored. |
| Global hotkeys (`RegisterHotKey`) | The configured shortcuts, released on exit. Esc is registered as a temporary hotkey only while a scrolling capture runs, and released when it ends. |

## What it reads from the system

| What | Why | Source |
|---|---|---|
| Screen pixels (`BitBlt` from the screen DC) | Screenshots, recording frames, scrolling capture frames; and, shortly after one of CrispShot's own windows opens, the screen area of that window (see [First-frame check](#first-frame-check)). | `Platform/ScreenCapturer.cs`, `Features/Recording/FrameGrabber.cs`, `Platform/FirstFrameGuard.cs` |
| Top-level window list, titles, class names, bounds, styles, cloaked state | Window detection in the overlay (which includes CrispShot's own pinned images and main window, but not its windows excluded from capture); active-window capture; `{title}` token. | `Platform/WindowFinder.cs` |
| Process image name of a window's process (`OpenProcess` with `PROCESS_QUERY_LIMITED_INFORMATION`, then `QueryFullProcessImageName`) | The `{process}` file name token. No memory of other processes is read. | `Platform/WindowFinder.cs` |
| The running CrispShot copy's process id (`GetWindowThreadProcessId` on its `CrispShot.Ipc` window), exe path (`OpenProcess` with `PROCESS_QUERY_LIMITED_INFORMATION` and `SYNCHRONIZE`, then `QueryFullProcessImageName`) and the file version of that exe file on disk (`FileVersionInfo`) | Deciding whether a newer copy takes over at start. `Process.MainModule` is not used (it reads the other process's memory). | `Shell/Takeover.cs` |
| Clipboard image | Only for "Pin clipboard image" and "Edit clipboard image". | `Platform/ClipboardService.cs` |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` | Follow light or dark mode. | `Themes/ThemeManager.cs` |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent\AccentPalette`, `HKCU\Software\Microsoft\Windows\DWM\AccentColor` | Follow the accent colour. | `Themes/AccentShades.cs` |
| `HKCU\...\CurrentVersion\Run\CrispShot` | Show the real Start with Windows state. | `Platform/Autostart.cs` |
| The Start menu shortcut `CrispShot.lnk` (exists, target, AppUserModelID) | Show the real Show in Start menu state; repair it when the exe has moved. | `Platform/StartMenuShortcut.cs` |
| The captures folder and its first level of subfolders (file names, dates, and small decoded thumbnails of the 8 newest images) | The main window's Recent captures row. Nothing is logged about the files. | `Features/Home/RecentCaptureLoader.cs` |
| Monitor layout and DPI; free disk space of the recording folders | Placement and scaling; stop recording below 200 MB free. | `Platform/Monitors.cs`, `Features/Recording/RecordingSession.cs` |
| Installed OCR languages | Text grab, guide step titles, the sensitive data check. | `Features/Ocr/WindowsOcr.cs` |
| Mouse button presses anywhere on the desktop (Raw Input), the name and control type of the control under the pointer (UI Automation), and the title and process name of the window under it | Only while a guide is being recorded: button presses only with **Capture a step on every mouse click** on; the control name for the step title. Never the keyboard, never typed text. Not logged. | `Features/Guides/GuideRawMouse.cs`, `Features/Guides/StepTargetResolver.cs`, `Features/Guides/GuideController.cs` |

## Windows APIs used

This list was generated from every `[DllImport]` and `[ComImport]` declaration in `src/` (106
`DllImport` declarations). To regenerate it: `grep -rn "DllImport\|ComImport" src`. All calls are
made from the CrispShot process on its own behalf; none targets another process except where noted.

### P/Invoke

| DLL | Functions | Used for |
|---|---|---|
| user32 | `RegisterHotKey`, `UnregisterHotKey` | Global shortcuts; Esc during a scrolling capture. |
| user32 | `EnumWindows`, `GetWindowText`, `GetWindowTextLength`, `GetClassName`, `GetWindowThreadProcessId`, `GetWindowLong`, `GetWindowRect`, `GetLayeredWindowAttributes`, `IsWindow`, `IsWindowVisible`, `IsIconic`, `GetAncestor`, `GetForegroundWindow`, `WindowFromPoint`, `GetWindow` | Finding and describing windows for window detection and active-window capture, and (`GetWindow` with `GW_HWNDPREV`) finding which windows lie above a CrispShot window during the first-frame check. Read-only. |
| user32 | `GetWindowDisplayAffinity`, `GetClientRect`, `ClientToScreen`, `RedrawWindow` | CrispShot's own windows only: whether a window is excluded from capture, its client area on screen, and forcing a repaint (first-frame check, `Platform/FirstFrameGuard.cs`; window detection skips CrispShot's own excluded windows). |
| user32 | `EnumDisplayMonitors`, `GetMonitorInfo`, `MonitorFromPoint`, `MonitorFromRect`, `MonitorFromWindow`, `GetDpiForWindow`, `GetSystemMetrics` | Monitor layout and DPI. |
| user32 | `GetDC`, `ReleaseDC`, `GetCursorInfo`, `GetCursorPos`, `GetIconInfo`, `DrawIconEx`, `DestroyIcon` | Screen device context for capture; drawing the pointer into a capture when enabled; tray icon handles. |
| user32 | `SetWindowPos`, `SetWindowLong`, `ShowWindow`, `SetWindowDisplayAffinity`, `PostMessage` | CrispShot's own windows only: placement in physical pixels, no-activate style, hiding, excluding its own transient windows from capture (`WDA_EXCLUDEFROMCAPTURE`), closing the tray menu. |
| user32 | `SetForegroundWindow` | Bringing the overlay and tray menu forward; giving focus back to the previously active window after the overlay closes; in the Page Down / Down arrow scrolling method, refocusing the window being captured. |
| user32 | `FindWindowEx`, `SendMessageTimeout`, `AllowSetForegroundWindow`, `GetWindowThreadProcessId` | A second instance forwarding its command line, or a handover request, to the first (`WM_COPYDATA` to CrispShot's own message window); finding the running copy's process. |
| user32 | `RegisterRawInputDevices`, `GetRegisteredRawInputDevices`, `GetRawInputData` (in `Features/Guides/GuideRawMouse.cs`); `GetDoubleClickTime` (in `Features/Guides/GuideController.cs`) | Guide Builder, only while a guide is recorded with automatic click capture on: mouse button-down events (usage page 1, usage 2; never the keyboard), and removing the registration when the recording pauses or finishes; the system double-click time, so a double-click is one step. See [Guide Builder](#guide-builder-raw-input-ui-automation-and-ocr). |
| user32 | `SendInput`, `SetCursorPos`, `MapVirtualKey` | Scrolling capture only: mouse-wheel or Page Down / Down arrow input, pointer parked in the capture area and restored afterwards. `Features/Scrolling/ScrollDrivers.cs`. |
| user32 | `EnumThreadWindows`, `GetClassName`, `PostMessage` (in `Features/Settings/SettingsSelfTestSupport.cs`) | Self-test only: closing a dialog of CrispShot's own UI thread if a test leaves one open. |
| gdi32 | `BitBlt`, `CreateCompatibleDC`, `CreateDIBSection`, `SelectObject`, `DeleteDC`, `DeleteObject`, `GdiFlush` | Screen capture and the overlay surface. |
| gdi32 | `StretchBlt`, `SetStretchBltMode`, `SetBrushOrgEx` | Scaling recording frames that exceed the encoder limits. |
| dwmapi | `DwmGetWindowAttribute` | Window frame bounds and cloaked state (read-only). |
| dwmapi | `DwmSetWindowAttribute`, `DwmExtendFrameIntoClientArea`, `DwmFlush` | Own windows only: dark title bar, rounded corners, backdrop, hiding the overlay and the main window without animation, waiting for the next frame. |
| user32 | `IsWindowVisible` (in `Features/Home/HomeNative.cs`) | Waiting until the main window is hidden before a tile's capture starts. |
| shcore | `GetDpiForMonitor` | Monitor scale. |
| shell32 | `ILCreateFromPath`, `ILFree`, `SHOpenFolderAndSelectItems` | "Open folder" with the file selected in Explorer. |
| shell32 | `SHCreateItemFromParsingName` | Initial folder of the folder picker. |
| shell32 | `SHFileOperationW` (`FO_DELETE` with `FOF_ALLOWUNDO`) | Moving a recording to the Recycle Bin from its preview. |
| shell32 | `SetCurrentProcessExplicitAppUserModelID`, `GetCurrentProcessExplicitAppUserModelID` | Setting the app's AppUserModelID at startup (`Platform/AppIdentity.cs`); reading it back in the self-test. |
| ole32 | `PropVariantClear` | Freeing the string value read from or written to the Start menu shortcut's property store. |
| kernel32 | `OpenProcess` (`PROCESS_QUERY_LIMITED_INFORMATION`, plus `SYNCHRONIZE` for the running CrispShot copy, and `PROCESS_TERMINATE` only as described under takeover), `QueryFullProcessImageName`, `CloseHandle`, `TerminateProcess`, `WaitForSingleObject` | The executable name of a window's process; taking over from an older CrispShot copy. |
| kernel32 | `GetDiskFreeSpaceEx` | Stopping a recording when the disk is nearly full. |
| kernel32 | `GetCurrentPackageFullName` | Whether the app runs from its Microsoft Store package (`Platform/PackageInfo.cs`); see [Microsoft Store edition](#microsoft-store-edition). |
| kernel32 | `GetCurrentThreadId` | Self-test only (see above). |
| winmm | `timeBeginPeriod(1)`, `timeEndPeriod(1)` | Accurate frame timing while a recording runs; released when it ends. |
| mfplat | `MFStartup` (with `MFSTARTUP_NOSOCKET`, which skips Media Foundation's network stack), `MFShutdown`, `MFCreateAttributes`, `MFCreateMediaType`, `MFCreateSample`, `MFCreateMemoryBuffer` | MP4 recording. |
| mfreadwrite | `MFCreateSinkWriterFromURL` | MP4 recording. The "URL" is a local file path in `%LOCALAPPDATA%\CrispShot\temp`. |
| mfreadwrite | `MFCreateSourceReaderFromURL` | Self-test only: reading back a test MP4 (`Features/Recording/MediaFoundation/Mp4Reader.cs`). |

### COM

| Interface | Used for | Source |
|---|---|---|
| `IFileOpenDialog`, `IShellItem` (created from CLSID `DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7`, the Windows File Open dialog) | The folder picker for the captures folder setting. | `Features/Settings/FolderPicker.cs` |
| `IMFAttributes`, `IMFMediaType`, `IMFSample`, `IMFMediaBuffer`, `IMFSinkWriter` | MP4 encoding with the Media Foundation Sink Writer. | `Features/Recording/MediaFoundation/MfInterop.cs` |
| `IMFSourceReader` | Self-test only (reading back a test MP4). | same |
| `IOleWindow` | Self-test only (finding the folder picker's window for a snapshot). | `Features/Settings/SettingsSelfTestSupport.cs` |
| `IShellLinkW`, `IPersistFile`, `IPropertyStore` (on the Windows `ShellLink` object, CLSID `00021401-0000-0000-C000-000000000046`) | Writing, reading and repairing the opt-in Start menu shortcut and its `PKEY_AppUserModel_ID`. The self-test does the same in its own temporary folder, never in the real Start menu. | `Platform/StartMenuShortcut.cs` |

### Windows Runtime (OCR)

Text grab loads these Windows Runtime types by name through reflection, so there is no
compile-time WinRT reference and no extra DLL: `Windows.Media.Ocr.OcrEngine`, `OcrResult`,
`OcrLine`, `OcrWord`, `Windows.Globalization.Language`, `Windows.Graphics.Imaging.SoftwareBitmap`,
`BitmapPixelFormat`, `BitmapAlphaMode`, plus the in-box .NET assembly `System.Runtime.WindowsRuntime`
for buffer and async helpers. Source: `src/CrispShot/Features/Ocr/WindowsOcr.cs`. Only when
running from the Store package, the same way: `Windows.ApplicationModel.StartupTask` and
`StartupTaskState` (Start with Windows), and `Windows.ApplicationModel.AppInstance` with
`Activation.IActivatedEventArgs` (to tell a sign-in start from a normal one). Source:
`src/CrispShot/Platform/PackagedStartup.cs`. These are the only types loaded by name; the other reflection uses are `Activator.CreateInstance` on CrispShot's
own settings classes, the self-test classes, and the File Open dialog and ShellLink CLSIDs above.

### .NET Framework services

Beyond the declarations above, CrispShot uses standard .NET Framework 4.8 classes that wrap Windows
features: `Microsoft.Win32.Registry` (the reads and the one write listed above), the WinForms
`Clipboard` and `NotifyIcon`, WPF and WinForms windows, `OpenFileDialog` and `SaveFileDialog`,
OLE drag and drop (dragging a file out of the preview, dropping a file onto the main window),
`SystemEvents.UserPreferenceChanged` (theme changes), WPF/WIC image encoders and decoders (also
for the main window's thumbnails), and WPF's `System.Windows.Shell.JumpList` (the taskbar tasks).

`Process.Start` (shell execute) is used in exactly three ways: to open a folder in Explorer, to open
a finished recording in its default app from the recording preview, and to open the local Windows
Settings page `ms-settings:easeofaccess-keyboard` when the user selects **Open keyboard settings**.
No other process is started.

## First-frame check

`src/CrispShot/Platform/FirstFrameGuard.cs` works around a WPF fault measured on the CI runner,
where a window shown soon after another one closes can stay a blank block on screen. It is attached
to CrispShot's own WPF windows: every window styled through `ThemeManager.ApplyWindowChrome` and
every window placed or configured through `WindowUtil` (main window, settings, welcome, previews, pins,
text result, recording bar and border, scrolling panel).

What it reads, and when:

- It starts when the window has rendered its first frame. It looks about 45 ms later, looks again
  about 25 ms later before acting on a blank result, about 30 ms after each repair step, and once
  more about 180 ms after a good result. If a look cannot decide (window hidden, minimised, too
  small), it retries every 150 ms, at most eight times. After that it does nothing more for that
  window.
- Each look copies the screen rectangle of the window's client area (clipped to the screen) with
  the same GDI `BitBlt` used for screenshots, without the mouse pointer. Windows lying above it in
  the z-order are found with `GetWindow`, and the grid cells they cover are ignored, but their
  pixels are part of the copied rectangle. The copy is reduced to a 14 × 14 grid of average colours
  (the outer ring is skipped, sampling at most 16 × 16 points per cell) and compared with WPF's own
  rendering of the window. Only "is the screen a flat block while the window is not" is decided.
- For a window excluded from capture (`WDA_EXCLUDEFROMCAPTURE`, such as previews and the recording
  bar), nothing is read; it just calls `RedrawWindow` on it.

The pixel copy lives in local variables and is discarded after the comparison. Nothing is saved,
copied to the clipboard or sent anywhere. The log records only the verdict, statistics such as
"screen variation 0.3 (range 2), rendered variation 14.1, 144 cells" and which repair was applied.
Repairs act only on that CrispShot window: `RedrawWindow`, then toggling its WPF composition
background colour, then (for windows that do not size to their content) a 1-pixel resize and back.

## Updating: taking over from an older copy

Updating is just running the new exe. At start, when another copy holds the single-instance
mutex `Local\CrispShot.SingleInstance`, the new copy:

1. finds the running copy's message-only window `CrispShot.Ipc` (`FindWindowEx` with
   `HWND_MESSAGE`), gets its process id (`GetWindowThreadProcessId`), opens that process with
   `PROCESS_QUERY_LIMITED_INFORMATION | SYNCHRONIZE`, reads its exe path
   (`QueryFullProcessImageName`) and the file version of that exe file (`FileVersionInfo`). The
   handle stays open until the start-up finishes, so the process id cannot be reused by another
   process meanwhile;
2. decides with `TakeoverPolicy.Decide` (pure, unit-tested): only a strictly lower version is
   taken over. The same or a newer version, or a copy that cannot be inspected, gets the command
   line forwarded as before and shows its window;
3. sends a handover request: `WM_COPYDATA` with the tag `CSH1` (`SendMessageTimeout`, 5 s). A copy
   from 0.3 on answers 1 and exits cleanly (it writes the marked-up images to their files, saves
   its settings, removes its tray icon and releases the mutex), or answers 2 and stays when it is
   recording (it shows a message saying so; the new copy then exits);
4. waits up to 10 s for the mutex;
5. a copy older than 0.3 does not know the tag (it answers 0). If it has not exited after 2 s, it
   is ended only when `TakeoverPolicy.MayEndOldCopy` holds: its exe file name equals ours (case
   ignored) and its file version is strictly lower. Then the process is opened a second time with
   `PROCESS_TERMINATE` only, while the first handle still pins the process id, and ended with
   `TerminateProcess`; the new copy waits for it to go (`WaitForSingleObject`, 5 s). In every other
   case it is left running and the new copy forwards its command line to it;
6. once it holds the mutex, the new copy starts normally and points an existing Start with Windows
   value and an existing Start menu shortcut at its own exe. It never creates either one.

No other process is ever opened for anything but the query above, and nothing reads another
process's memory.

## What it never does

| Claim | How it is achieved | Enforced by |
|---|---|---|
| No network access of any kind: no HTTP, sockets, uploads, update checks or telemetry. | No networking code is written; no networking assembly is referenced. Media Foundation starts with `MFSTARTUP_NOSOCKET`. | Guard tests on the built exe (below). |
| No keyboard or mouse hooks; never sees typing. | Global shortcuts use `RegisterHotKey`; the shortcut editor in Settings records keys from normal key events of its own focused window. The word "hook" in the source refers to WPF `HwndSource.AddHook`, which is a window procedure for CrispShot's own windows. Mouse button events through Raw Input are received only while a guide is recorded with automatic click capture switched on; the keyboard is never registered. | Guard test (no `SetWindowsHookEx` import); unit test of the Raw Input registration (mouse only). |
| No elevation. | Manifest `requestedExecutionLevel level="asInvoker" uiAccess="false"` (`src/CrispShot/app.manifest`). No `runas`. | Review. |
| No drivers, services, scheduled tasks, code injection, or reading other processes' memory. | None of the APIs that would do this are declared (no `WriteProcessMemory`, `CreateRemoteThread`, `ReadProcessMemory`, `LoadLibrary`, service or task APIs). `OpenProcess` asks for `PROCESS_QUERY_LIMITED_INFORMATION` (with `SYNCHRONIZE` for the running CrispShot copy), and for `PROCESS_TERMINATE` only to end an older CrispShot copy as described below. | Review of the API list above. |
| Never ends a process other than an older copy of itself. | `TerminateProcess` is called from one place, `Shell/Takeover.cs`, under the conditions in [Updating](#updating-taking-over-from-an-older-copy). | Review; unit tests of `Core/Instances/TakeoverPolicy.cs`. |
| No third-party runtime code. | The app project has one package reference, `Microsoft.NETFramework.ReferenceAssemblies`, which provides compile-time reference assemblies only (`PrivateAssets="all"`, nothing ships). | Guard test: the build output folder contains only `CrispShot.exe`. |
| Never changes Windows settings. | The only system-wide effects are the HKCU `Run` value and the Start menu shortcut the user opts into, the jump list Windows keeps for the app, and the temporary timer resolution during recording. For bare PrtScn the app explains the Windows setting and opens the Settings page; it does not change it. | Review. |
| Never tries to defeat capture protection. | Captures use plain GDI `BitBlt`. Windows that use display affinity or protected video appear black, as in any capture tool. `SetWindowDisplayAffinity` is called only on CrispShot's own windows, and `GetWindowDisplayAffinity` only reads it for CrispShot's own windows. | Review. |
| No input sent to other apps except during a scrolling capture the user started. | `SendInput` and `SetCursorPos` are declared only in `Features/Scrolling/ScrollNative.cs` and called only by the scroll drivers while a scrolling capture runs; it stops on Esc, at the end of the page or at the configured limits. | Review. |

## How the claims are enforced

The repository's test project `tests/CrispShot.Core.Tests` contains two guard classes:

- `Guards/ExeGuardTests.cs` reads the metadata of the built exe (path in the environment variable
  `CRISPSHOT_EXE`) with `System.Reflection.Metadata` and fails if:
  - any type reference is in the namespaces `System.Net`, `System.Web`, `Windows.Networking` or
    `Windows.Web` (or below them);
  - any referenced assembly has such a name;
  - any P/Invoke module is `ws2_32`, `winhttp`, `wininet` or `urlmon`;
  - any P/Invoke function name starts with `SetWindowsHookEx`;
  - the exe's folder contains any file other than the exe.
- `Guards/CoreSourceGuardTests.cs` scans `src/CrispShot/Core` (the platform-neutral code) and fails
  if it uses `System.Windows`, `System.Drawing`, `Microsoft.Win32`, `DllImport`, `System.Net` and a
  few runtime types unavailable on .NET Framework 4.8.

Run them:

```sh
# Linux (builds the exe first and sets CRISPSHOT_EXE)
./build.sh

# Windows (PowerShell)
dotnet build src/CrispShot/CrispShot.csproj -c Release --artifacts-path .artifacts
$env:CRISPSHOT_EXE = (Resolve-Path .artifacts/bin/CrispShot/release/CrispShot.exe).Path
dotnet test tests/CrispShot.Core.Tests/CrispShot.Core.Tests.csproj -c Release --artifacts-path .artifacts
```

CI runs the same tests on every pull request, every push to `main` and every release tag. A
release is published only if the build job, including these tests and the self-test, succeeds.

What the guards do not cover, so that a reviewer can weigh them correctly:

- When `CRISPSHOT_EXE` is not set, the exe guard tests fail if the environment variable
  `GITHUB_ACTIONS` or `CI` is set, so they cannot pass vacuously in CI. On a developer machine
  without those variables they return without checking anything and are reported as passed.
  `build.sh` and the CI workflow always set `CRISPSHOT_EXE`.
- They inspect static metadata. Code that loads types by name at run time would not be seen. The
  only such loading in the source is the OCR code listed under
  [Windows Runtime](#windows-runtime-ocr).
- They do not check file or registry writes, elevation, or `SendInput` usage. Those rely on the
  manifest and on source review, for which this document gives the file paths.

## How to verify independently

1. **Read the API surface.** `grep -rn "DllImport\|ComImport\|Process.Start\|Registry\." src`
   lists every native import, COM interface, process launch and registry access. The tables above
   should match.
2. **Run the guards against the released exe.** Put the downloaded `CrispShot.exe` alone in an
   empty folder, set `CRISPSHOT_EXE` to its path and run
   `dotnet test tests/CrispShot.Core.Tests/CrispShot.Core.Tests.csproj` from a checkout of the
   matching tag. This checks the binary you will deploy, not just the source.
3. **Inspect the binary with your own tools.** P/Invoke imports of a .NET exe are stored in its
   metadata (ImplMap and ModuleRef tables), not the native import table, so use a .NET disassembler
   such as `ildasm` from the Windows SDK or ILSpy to list them and the referenced assemblies. The
   exe has an embedded PDB, so decompiled code maps back to the source files.
4. **Observe it running.** Process Monitor (filter on `CrispShot.exe`) shows file and registry
   activity; a firewall rule or network monitor shows that the process opens no connections.
5. **Compare the release with CI.** The release job publishes exactly the exe produced and tested
   by the build job of the same workflow run (it downloads that run's artifact). The build job
   prints the exe's SHA-256 in its job summary, and the release carries the same value in
   `CrispShot.exe.sha256` and in its notes. Check a download with
   `Get-FileHash CrispShot.exe -Algorithm SHA256`. The build is configured as deterministic
   (`Deterministic=true`), but byte-for-byte reproduction of a local build has not been verified.

### Self-test mode

`CrispShot.exe --selftest <dir> [--filter <text>]` starts the app, runs the built-in checks on the
real desktop and exits with code 0 only if none failed. It writes `report.md`, `report.json` and
`snapshots\*.png` into `<dir>` and redirects settings, logs and captures into subfolders of `<dir>`,
so it does not touch the user's settings, captures folder or the `Run` value. It does, however,
show windows, register hotkeys, use the clipboard, send synthetic scroll input to its own test
window, and briefly lift the capture exclusion of its own toasts and flyouts to screenshot them for
the report, so run it on a test machine or when nobody is working on the machine.

## Microsoft Store edition

The Store edition is the same `CrispShot.exe`, byte for byte, wrapped in an MSIX package by
`tools/make-msix.ps1` from `packaging/AppxManifest.template.xml`. Microsoft signs the package
after Store certification, and the Store client installs updates; the app still contains no
update or network code. The manifest declares:

- A full-trust desktop app (`EntryPoint="Windows.FullTrustApplication"`) for Windows 10 1809
  (`10.0.17763.0`) and later. Its **only capability is `rescap:runFullTrust`**, which lets it run
  as an ordinary desktop process (needed for screen capture with GDI, global hotkeys with
  `RegisterHotKey`, the tray icon and Media Foundation). No `internetClient` or any other network,
  device or library capability. A unit test fails the build if another capability appears.
- A startup task (`desktop:StartupTask`, TaskId `CrispShotStartup`, `Enabled="false"`), off until
  the user turns on Start with Windows. The user can also switch it in Settings > Apps > Startup or
  Task Manager, and policy can lock it.
- An app execution alias `crispshot.exe`, so the app can be started from a command line with the
  same arguments as the portable exe.

What changes when the app detects its package (kernel32 `GetCurrentPackageFullName`, decision
logic in `src/CrispShot/Core/Packaging/PackageEdition.cs`, unit-tested):

| Portable exe | Store package |
|---|---|
| Start with Windows writes the HKCU `Run` value. | Start with Windows enables or disables the startup task through `StartupTask.RequestEnableAsync` and `Disable`. The `Run` value is never read, written or repaired. When the task is `DisabledByUser`, `DisabledByPolicy` or `EnabledByPolicy`, the switch is disabled with one line saying where it is controlled. |
| Optional Start menu shortcut `CrispShot.lnk`, offered once in the main window. | No shortcut, no option, no offer: Windows creates the Start entry for the package. |
| A newer copy takes over from an older running copy. | No takeover. |
| `settings.json` next to the exe (portable mode) is honoured; a relative captures folder is relative to the exe. | No portable mode (the install folder is read-only); a relative captures folder is relative to `Pictures`. |
| Sets the AppUserModelID `CrispShot.CrispShot`. | Keeps the package's own AppUserModelID. |

Windows redirects the package's writes to `%APPDATA%\CrispShot` and `%LOCALAPPDATA%\CrispShot` into
the package's private storage (`%LOCALAPPDATA%\Packages\<package family name>\LocalCache`), which
Windows deletes when the app is uninstalled. Captures still go to the real `Pictures\CrispShot`
(or the folder the user chose). About shows "Microsoft Store edition".

CI builds the package on every run, signs a copy with a throwaway self-signed certificate,
installs it, runs `crispshot.exe --selftest <dir> --filter Store.Packaged` through the alias (the
`Store.Packaged` test: package detected, startup task reachable and switchable, no `Run` value,
no Start menu offer or shortcut, a region capture saved to the captures folder), and removes the
package and the certificate. Only the unsigned package is uploaded, as the
`CrispShot-<version>-store` artifact; it is not attached to GitHub releases. The privacy policy
for the Store listing is `docs/PRIVACY.md`.

## Build and release

The workflow is `.github/workflows/build.yml`. It has read-only repository permissions by default
and three jobs.

**build** (runs on `windows-latest`, currently Windows Server 2025, for pull requests, pushes to
`main`, `v*` tags and manual runs):

1. `actions/checkout` (v7.0.1), then `actions/setup-dotnet` (v6.1.0) with the SDK version from
   `global.json` (10.0.100, rolling forward to the latest feature band).
2. Tries to set the display to 1920 × 1080 and to add Media Foundation and the en-US OCR language
   to the runner; failures are ignored.
3. `dotnet build` of `src/CrispShot/CrispShot.csproj` in Release, then prints the exe's SHA-256
   and size to the job summary.
4. A Python lint of the XAML resource keys (`tools/check-xaml-resources.py`).
5. `dotnet test` of the unit and guard tests on net10.0 and net48, with `CRISPSHOT_EXE` set.
6. The self-test, which runs whenever the build succeeded (also after a failed unit test, so both
   are reported); a non-zero exit code fails the job, and `report.md` goes to the job summary.
7. Builds the Store package (`tools/make-msix.ps1`: renders the manifest, generates the Store
   images with `tools/make-icon.py --store`, runs the Windows SDK's `makepri` and `makeappx`),
   installs a test-signed copy and runs the `Store.Packaged` self-test from it (see
   [Microsoft Store edition](#microsoft-store-edition)).
8. Uploads the exe, the unsigned Store package, the self-test output and the test results as
   artifacts (`actions/upload-artifact`, v7.0.2).

**publish-results** (on `ubuntu-latest`, with `contents: write` and `actions: read`) checks
whether the run produced a self-test artifact, downloads it (`actions/download-artifact`, v8.0.2)
and force-pushes it as a single commit to the `ci-results` branch of the repository, for review of
the self-test report and UI snapshots. It does not touch the exe.

**release** (on `ubuntu-latest`, only for `v*` tags, after a successful build job, with
`contents: write`) downloads the `CrispShot-exe` artifact and writes `CrispShot.exe.sha256`. No
automation creates tags or releases: the repository owner publishes a release with a new `v*` tag
in the GitHub web interface, and that tag starts the workflow. If the release exists, the job
uploads `CrispShot.exe` and `CrispShot.exe.sha256` to it and appends the SHA-256 and the
`Get-FileHash` command to its notes. If it does not (a tag pushed without a release), the job
creates the release with both files and generated notes, marked as a pre-release when the tag
contains a hyphen. GitHub adds its source archives to every release. No signature is published.

Every action is pinned to a full commit SHA, with the version in a comment.
Build-time NuGet packages: `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3 (app and tests), and
for tests only `Microsoft.NET.Test.Sdk` 18.12.0, `xunit` 2.9.3 and `xunit.runner.visualstudio`
3.1.5. None of them ships in the exe. The Linux helper `tools/setup-linux-dotnet.sh` downloads the
.NET SDK from `packages.microsoft.com` when `dotnet` is missing; it is not used by CI.

## Known limitations and caveats

- **The exe is not code-signed.** SmartScreen may warn on first run, and allow-listing must be by
  hash or path rather than publisher. Each release has a different hash.
- **It captures whatever is on screen**, like any screenshot tool, including other people's data
  in open windows, notifications and chat pop-ups. Users are responsible for what they capture and
  share. The user guide explains safe redaction (solid fill first) and that the unredacted original
  is already on the clipboard and on disk until it is replaced.
- **Captures may be synced.** The default captures folder is inside the user's Pictures folder and
  follows its redirection. If Pictures is redirected to OneDrive or a network share, captures are
  synced or stored there by Windows, not by CrispShot. Set **Captures folder** to a local path if
  that is not wanted, or pre-configure it with a portable `settings.json`.
- **Clipboard history.** If Windows clipboard history or cross-device clipboard is enabled by the
  user or by policy, copied screenshots and recognised text can be kept or synced by Windows.
- **Synthetic input.** During a scrolling capture the user started, CrispShot moves the pointer to
  the middle of the selected area and sends mouse-wheel input there, or sends Page Down / Down
  arrow key presses to the window that was active, after bringing it to the foreground. Windows
  running elevated ignore this input. Endpoint protection that watches for `SendInput` may notice
  it; this has not been tested.
- **Start with Windows** is an opt-in HKCU `Run` value holding the exe path. If the user deletes the
  exe without turning the option off, the value stays behind and points to a missing file.
- **Show in Start menu** is an opt-in shortcut in the user's own Start menu folder. Like the `Run`
  value, it stays behind if the exe is deleted while the option is on.
- **Window titles are read** (for window detection and the optional `{title}` file name token) but
  are not logged or stored by default.
- **Timer resolution.** While a recording runs, CrispShot requests a 1 ms system timer resolution
  (`timeBeginPeriod`) for accurate frame timing and releases it when the recording ends.
- **Single-instance messages.** Any process in the same user session can send CrispShot's message
  window a command line, as a second instance does. The accepted commands are limited to starting
  a capture, recording or text grab, opening Settings, opening an image file in the main window, and
  showing the main window; self-test mode cannot be triggered this way.
- **Guide exports have not been opened in Microsoft Word or PowerPoint by the test suite.** The
  `.docx` and `.pptx` files are written by CrispShot itself; CI opens every sample with
  `python-docx` and `python-pptx` and checks the package structure and the paragraph, image and
  slide counts, which is a strong but not complete substitute.
- **The sensitive data check is best effort.** It reads text with OCR and can miss text (small,
  rotated, low-contrast or stylised) or flag harmless text. The panel says so; the user must
  review every step before sharing.
- **Not yet tested on real hardware.** Verification so far is unit tests on Linux and Windows and
  the self-test (52 checks, all passing, including MP4 and GIF recording, scrolling capture, OCR,
  the overlay and the editor export) on a GitHub-hosted Windows Server 2025 runner. Behaviour on
  physical laptops, mixed-DPI multi-monitor setups, ARM64 devices, Windows 10, and under corporate
  endpoint protection or application control has not been confirmed.
- **Media Foundation.** MP4 recording needs the H.264 encoder that ships with Windows client
  editions. Where it is missing, CrispShot records GIF instead and says so.
- **HDR displays** can produce washed-out captures, because capture uses GDI.
