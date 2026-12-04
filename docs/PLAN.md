# CrispShot: build plan and spec (v1)

CrispShot (working name) is a fast, offline screenshot, annotation and screen-recording tool for
Windows that lives in the system tray. It exists because ShareX is blocked on the team's managed
laptops and Snipping Tool is too limited for documentation work.

This file is the single source of truth for everyone building the app. Read sections 1 to 4 and 9
before writing code, then the section for your work package.

## 1. Goals and hard rules

**Users.** Consultants on managed Windows 11 laptops (x64, some ARM64; Windows 10 22H2 should still
work). No admin rights. Laptop plus external monitors with different scaling (125 to 200%) is the
normal setup. Typical use: capture a web app or SAP GUI screen, mark it up with arrows and numbered
steps, redact customer data, paste into Word, PowerPoint, Teams or a ticket.

**Product targets.**

- Ships as ONE portable `CrispShot.exe`. No installer, no runtime to install, no extra DLL or
  config file next to it. Target size under 3 MB.
- Tray-ready in under 1 s. Hotkey to overlay in under 150 ms once warm. 0% CPU when idle.
- Looks like a Windows 11 app: Fluent styling, follows light/dark mode and the accent colour.

**Hard rules (enterprise safety). These are not negotiable and CI enforces the first two.**

1. No network code of any kind: no upload, no update check, no telemetry, no HTTP, no sockets.
2. No third-party runtime dependencies. Only .NET Framework 4.8 in-box assemblies and Win32/WinRT
   APIs. Test-only NuGet packages are fine.
3. No keyboard or mouse hooks (`SetWindowsHookEx`). Global hotkeys use `RegisterHotKey`. Only
   while a guide is being recorded with automatic capture switched on, mouse button events come
   through Raw Input (`RegisterRawInputDevices`, mouse only); never keyboard input. The guard
   tests enforce no `SetWindowsHookEx`, and a unit test checks that the Raw Input registration
   requests the mouse only.
4. No elevation, drivers, services, code injection, or reading other processes' memory. Standard
   capture APIs only; never try to defeat capture-protected windows.
5. Writes only to: the captures folder, `%APPDATA%\CrispShot` (settings),
   `%LOCALAPPDATA%\CrispShot` (logs, temp, the open guide's working copy), the HKCU `Run` value, only when the user turns on
   "Start with Windows", and the Start menu shortcut
   `%APPDATA%\Microsoft\Windows\Start Menu\Programs\CrispShot.lnk`, only when the user turns on
   "Show in Start menu". (Windows itself stores the app's taskbar jump list.)
6. Never changes Windows settings on the user's behalf (for example the PrtScn / Snipping Tool
   toggle). Explain, do not modify.

**Non-goals for v1.** Uploads or sharing services, audio or webcam recording, auto-update, an
installer, macOS or Linux.

## 2. Stack (decided and verified)

- C# (`LangVersion latest`), .NET Framework 4.8 (`net48`), AnyCPU, `WinExe`. The framework is
  in-box on Windows 10 1903+ and Windows 11, which is what makes the single small exe possible.
- UI: WPF for normal windows (editor, settings, toast, flyouts, pin). WinForms + GDI for the
  capture overlay (a physical-pixel surface that appears instantly) and for `NotifyIcon`.
- Build: .NET SDK 10. Verified in the Linux build container: the `net48` WPF + WinForms project
  compiles with `EnableWindowsTargeting`, and the manifest and icon are embedded. CI builds on
  `windows-latest`.
- Tests: xunit. Everything under `src/CrispShot/Core` is platform-neutral and is compiled into both
  the exe (net48) and the test project (net10.0 on Linux; net10.0 and net48 on Windows CI).

**Runtime limits to respect (net48, no polyfill packages because they add DLLs):** no `Span`,
`Memory`, `Index`/`Range`, `IAsyncEnumerable`, `ValueTask`, `System.Text.Json`, `HashCode`,
`MathF`. Use arrays plus `unsafe` pointers for pixel loops. `Core/Polyfills.cs` supplies
`IsExternalInit` and the nullable attributes. Implicit usings are off on purpose (WPF and WinForms
type names collide); alias explicitly, for example `using WinForms = System.Windows.Forms;`.

## 3. Repo layout and ownership

```
CrispShot.sln  global.json  Directory.Build.props  build.sh
.github/workflows/build.yml
docs/      PLAN.md (this file), USER-GUIDE.md, SECURITY.md
tools/     setup-linux-dotnet.sh, make-icon.py
src/CrispShot/
  CrispShot.csproj  app.manifest  Program.cs  App.xaml(.cs)  Assets/app.ico
  Core/        platform-neutral logic. Must NOT reference System.Windows*, System.Drawing,
               Microsoft.Win32 or use DllImport. Compiled into the tests too.
  Native/      shared P/Invoke declarations (User32, Gdi32, Dwmapi, Shcore, Kernel32, Shell32)
  Platform/    Windows services (capture, monitors, windows, clipboard, codecs, hotkeys, log, paths)
  Shell/       app composition (services, feature catalog, actions, capture coordinator, tray, CLI)
  Themes/      design system (resource dictionaries, ThemeManager, FluentWindow, Glyphs, gallery)
  Features/    Overlay/ Toast/ Pin/ Editor/ Recording/ Scrolling/ Ocr/ Settings/ Home/ Guides/
  SelfTest/    on-Windows self-test harness (feature self-tests live in their feature folder)
tests/CrispShot.Core.Tests/    one folder per Core area
```

Every work package owns a set of paths (section 8). **Only edit files you own.** The project files
glob `**/*.cs` and `**/*.xaml`, so adding files never requires touching a `.csproj`. If a feature
needs extra P/Invoke, put it in the feature's own folder rather than editing `Native/`.

## 4. Architecture and contracts

One UI thread (STA) runs the WPF `Application` with `ShutdownMode=OnExplicitShutdown`. The capture
overlay is a modal WinForms dialog on that thread. Recording, OCR, GIF encoding and the scrolling
capture loop run on background threads and marshal results back with the dispatcher.

**Coordinates.** The process is Per-Monitor-V2 DPI aware (manifest). Every screen coordinate in the
app is in physical pixels (`RectI`). WPF works in DIPs, so position WPF windows in physical pixels
with `SetWindowPos` on the HWND instead of `Window.Left/Top`, and size content using the scale of
the monitor the window is on. An image pixel is always shown as one device pixel at 100% zoom.

**Startup.** `Program.Main` (STA): set the process AppUserModelID (`AppInfo.AppUserModelId`, before
any window, so all windows share one taskbar button that can be pinned); parse the command line;
`--selftest` runs the harness and exits;
otherwise take the single-instance mutex (a second instance forwards its arguments to the first
with `WM_COPYDATA` and exits; since 0.3 a newer version first takes over from an older running
copy, see 5.1 and `Shell/Takeover.cs`); then run `App`. `App.OnStartup`: load settings,
`ThemeManager.Initialize`, build `AppServices`, initialise feature modules, register hotkeys, show
the tray icon, first-run welcome. Then `Core/CommandLine/LaunchPolicy` decides what the command
line shows: no arguments open the main window (also when forwarded to a running instance),
`--autostart` (the Start with Windows entry) stays in the tray, verbs run their action. On exit: unregister hotkeys, dispose the tray icon, flush settings.

**Errors.** Every user-triggered action runs inside a guard that turns an exception into a log
entry plus a toast. Unhandled exceptions are logged and never show the .NET crash dialog. GDI
handles are released in `finally`.

The sketches below are the contracts. WP0 implements them with these names and shapes; later
packages read the real source. Small additions are fine; renames and removals are not.

```csharp
// Core/Geometry
readonly struct PointI { int X, Y; }
readonly struct SizeI  { int Width, Height; }
readonly struct RectI  { int X, Y, Width, Height;  Left, Top, Right, Bottom, IsEmpty;
                         static FromLTRB, FromPoints(a, b) /*normalised*/;
                         Intersect, Union, Contains, Offset, Inflate; }

// Core/Imaging: BGRA 8-bit, top-down, Stride = Width * 4, alpha 255 for screen content
sealed class PixelBuffer { int Width, Height; byte[] Data;
                           PixelBuffer(int w, int h); PixelBuffer(int w, int h, byte[] data);
                           Crop(RectI), Clone(), CopyTo(dst, PointI at), GetPixel/SetPixel, Fill; }
static class ImageOps    { Dim(src, factor) -> copy; ScaleNearest; ScaleBilinear; RowsEqual; ... }

// Core/Hotkeys, Core/Naming, Core/Json, Core/Settings
sealed class HotkeyGesture   { Modifiers (Ctrl|Alt|Shift|Win), int VirtualKey;
                               static TryParse("Ctrl+Shift+PrintScreen"), ToString(), ToDisplayString(); }
static class FileNameTemplate { Format(pattern, context); Sanitize; MakeUnique(path, exists); }
sealed class AppSettings      { General, Capture, Hotkeys, Toast, Editor, Recording, Scrolling, Ocr }
[SettingsSection(title, glyph, order)]  [Setting(title, description, Order, Min, Max, Step, Kind)]
static class SettingsSerializer { string ToJson(AppSettings); AppSettings FromJson(string); }
        // hand-rolled minimal JSON + reflection mapper; missing or unknown fields never throw

// Platform
sealed class MonitorInfo { IntPtr Handle; RectI Bounds, WorkArea; double Scale; bool IsPrimary; }
static class Monitors       { All(); FromPoint(p); FromRect(r); RectI VirtualScreen; }
static class ScreenCapturer { PixelBuffer Capture(RectI screenRect, bool includeCursor = false);
                              PixelBuffer CaptureVirtualScreen(bool includeCursor = false); }
sealed class WindowInfo  { IntPtr Handle; string Title, ProcessName; RectI Bounds; }
static class WindowFinder   { TopLevelWindows() /*z-order, visible, not cloaked, not minimised,
                              DWM extended frame bounds*/; Foreground(); }
static class ClipboardService { SetImage(PixelBuffer); SetText(string); SetFiles(paths); GetImage(); }
static class ImageCodec     { SavePng, SaveJpeg, EncodePng, Load, ToBitmapSource, FromBitmapSource,
                              ToBitmap /*System.Drawing*/; }
sealed class HotkeyManager  { Register(actionId, gesture, callback) -> bool; Unregister(actionId);
                              GetStatus(actionId) /*Registered|Conflict|Unassigned*/; Suspend(); Resume(); }
static class Autostart      { bool IsEnabled; Set(bool); }           // HKCU Run value "CrispShot"
static class Log            { Info, Warn, Error }                    // rolling file, 1 MB x 3
static class Paths          { SettingsFile, LogDir, TempDir, DefaultCaptureDir, IsPortable }
sealed class SettingsStore  { AppSettings Current; Save() /*debounced, atomic*/; event Changed; }

// Shell
enum CaptureKind   { Region, Window, FullScreen, Scrolling }
sealed class CaptureResult { PixelBuffer Image; CaptureKind Kind; RectI SourceRect;
                             string? WindowTitle; DateTime Timestamp; string? SavedPath; }
enum SelectionMode { Capture, CaptureAndEdit, Ocr, Record, Scroll }
sealed class SelectionRequest { SelectionMode Mode; bool AllowModeSwitch = true; }
sealed class SelectionResult  { RectI Rect; SelectionMode Mode; PixelBuffer FrozenScreen;
                                RectI FrozenBounds; WindowInfo? Window; PixelBuffer CropImage(); }
interface IRegionSelector   { SelectionResult? Select(SelectionRequest request); }  // modal; null = cancelled
interface ISelectionHandler { SelectionMode Mode { get; } void Handle(SelectionResult selection); }
interface IFeatureModule    { string Name { get; } void Initialize(AppServices services);
                              IEnumerable<AppAction> Actions { get; }
                              IEnumerable<ISelectionHandler> SelectionHandlers { get; } }
sealed class AppAction      { string Id, Title, Glyph, Group /*Capture|Tools|App*/; int Order;
                              string DefaultHotkey /*"" = none*/; Action Execute; bool ShowInTray; }
interface IToastService  { ShowCapture(CaptureResult); ShowFile(path, PixelBuffer? thumb, title);
                           ShowMessage(title, message, ToastKind kind); }
interface IEditorService { Open(CaptureResult); OpenFile(string path); }   // 0.3: loads into the main window
interface IPinService    { Pin(PixelBuffer image, PointI? at = null); }
interface ISettingsUi    { Show(string? page = null); }
interface IMainWindowService { Show(); }   // fallback: a "running in the tray" message
sealed class AppServices { static Current; Settings; Store; Hotkeys; Capture; Tray; Actions;
                           RegionSelector; Toasts; Editor; Pins; SettingsUi; MainWindow;   // settable
                           RunOnUi(Action); Guard(string what, Action action); }
sealed class CaptureCoordinator {
    StartSelection(SelectionMode mode);  // freeze + select, then: Capture -> Complete(); other modes -> handler
    CaptureActiveWindow(); CaptureFullScreen() /*monitor under the cursor*/;
    Complete(CaptureResult result, bool openEditor = false, bool quick = false);   // the after-capture pipeline
    bool IsBusy; IReadOnlyCollection<SelectionMode> AvailableModes; }

// SelfTest
interface ISelfTest { string Name { get; } void Run(SelfTestContext ctx); }
sealed class SelfTestContext { string OutputDir; SaveSnapshot(name, Visual | BitmapSource | PixelBuffer);
                               Note(string); Skip(string reason); Check(bool condition, string what); }
```

**Feature plug-in model.** `Shell/FeatureCatalog.cs` lists every module once: Overlay, Toast, Pin,
Recording, Scrolling, Ocr, Settings, Guide (the Guide Builder, 0.4: recording and the Guide view;
it is the `IGuideWorkspace`), Home (the main window, added in 0.2; since 0.3 it also hosts
the editor and is the `IEditorService`, so there is no Editor module; `Features/Editor` holds the
editor view, controller and canvas). WP0 creates each `Features/<Name>/<Name>Module.cs` as a
compiling stub, plus working fallbacks so the app is usable before the features land: toasts fall
back to a tray balloon, the region selector falls back to "monitor under the cursor", the editor,
pin and settings fallbacks show a "not available yet" message. A module replaces a fallback in
`Initialize` (for example `services.RegionSelector = new OverlayRegionSelector(...)`). Wave 2
owners rewrite only their own module files, so no shared file is edited in parallel.

**Themes contract.** `src/CrispShot/Themes/{ThemeManager,Glyphs,FluentWindow,ThemeGallery}.cs`
already exist as stubs with the final public signatures. WP1 fills them in. Everyone else calls
them as declared and never edits `Themes/`.

## 5. Feature specs

### 5.1 Tray, actions and hotkeys (WP0)

- Tray icon via `NotifyIcon`, icon taken from the embedded `.ico` at the right size for the tray
  DPI. Left-click runs the action chosen in settings (default: capture region). Right-click opens a
  WPF `ContextMenu` built from the `AppAction` list: `Header` = title, `InputGestureText` = hotkey
  display text, `Icon` = the glyph string (the Fluent `MenuItem` template renders it in the icon
  font). Call `SetForegroundWindow` on the helper window before opening so the menu closes on an
  outside click. While recording, the icon shows a red dot and a click stops the recording.
- Menu: "Open CrispShot" first (opens the main window), then the groups: Capture (region, window,
  full screen, scrolling, quick capture), Tools (record, grab text, pin clipboard image, paste
  clipboard image, open image), App (open captures folder, settings, exit).
- Default hotkeys. Everything is rebindable; anything not listed is unassigned by default.

  | Action | Id | Default |
  |---|---|---|
  | Capture region | `capture.region` | Ctrl+PrtScn |
  | Quick capture (0.2: "Capture region and edit") | `capture.region.edit` | Ctrl+Shift+PrtScn |
  | Capture window | `capture.window` | Alt+PrtScn |
  | Capture full screen | `capture.fullscreen` | Shift+PrtScn |

  PrtScn combinations are used because they do not collide with Office, browsers, or AltGr
  characters on European keyboards. Bare PrtScn is not bound by default (Windows 11 may route it to
  Snipping Tool). Record, scrolling capture and text grab are reachable from the overlay mode keys
  and the tray menu.
- `RegisterHotKey` with `MOD_NOREPEAT` on a message-only window. A failed registration is recorded
  as `Conflict` and surfaced in Settings, never as a popup at startup.
- Single instance: named mutex. Command line (also forwarded to a running instance):
  `capture region|window|fullscreen|scroll`, `record`, `ocr`, `edit <file>`, `settings`,
  `--autostart` (sign-in start: tray only), `--selftest <dir> [--filter <text>]`. No arguments
  opens the main window.
- Takeover (0.3): when the mutex is held, a starting copy reads the running copy's exe path and
  file version (`QueryFullProcessImageName` with limited-information access, never
  `Process.MainModule`). `Core/Instances/TakeoverPolicy` decides: a strictly older copy is asked to
  exit with a handover message on the single-instance channel (refused while recording); a copy
  older than 0.3 that ignores it is ended after about 2 s only when its file name matches and its
  version is lower. The new copy then starts normally and points existing Start with Windows and
  Start menu entries at itself. Same or newer running: forward as before.

### 5.2 Region overlay (WP2)

The overlay decides how the product feels. It must appear instantly and never flicker.

- On trigger: enumerate windows, capture the whole virtual screen (`FrozenScreen`), then show one
  borderless top-most WinForms form covering the virtual screen. `AutoScaleMode.None`; bounds set
  in physical pixels with `SetWindowPos`. Shown with `ShowDialog` so keyboard input is reliable.
- Painting: keep the frozen image and a pre-dimmed copy (about 45% black) as GDI bitmaps in memory
  DCs. Paint = `BitBlt` the dimmed copy for the invalid rectangle, then `BitBlt` the bright
  original for the selection, then draw decorations with GDI+. Double-buffered. Invalidate only
  what changed (old and new selection, labels, magnifier) so dragging stays smooth on two 4K screens.
- Rendering must be a pure function of an `OverlayState` object that can also draw into an
  off-screen bitmap. The self-test uses this to produce snapshots.
- Hover: the top-level window under the cursor (from the pre-enumerated list, plus each monitor and
  the taskbar as fallbacks) is shown bright with an accent outline. Click selects it. Drag selects a
  free rectangle. A drag under 4 px counts as a click.
- While dragging: Space moves the rectangle, arrow keys nudge the cursor by 1 px (Shift: 10 px).
  A size label ("1280 × 720") sits above the selection and flips inside when there is no room.
- Magnifier (setting, default on): 8x zoom of the pixels under the cursor from the frozen image,
  with a pixel grid, the centre pixel marked, and coordinates plus `#RRGGBB` underneath. It flips
  sides near screen edges. `C` copies the colour under the cursor as `#RRGGBB` and keeps the overlay open.
- Default: the capture completes on mouse-up. With `Capture.AdjustBeforeCapture` on, the selection
  stays editable (handles, move, arrow nudge) until Enter or double-click.
- Esc or right-click cancels (right-click during a drag only resets the drag). Enter with no
  selection captures the monitor under the cursor.
- Mode keys when `AllowModeSwitch`: `E` edit after capture, `T` grab text, `R` record, `S` scrolling
  capture; Tab cycles; pressing the active mode's key returns to plain capture. A hint bar (pill,
  bottom centre of the monitor under the cursor) lists the keys and highlights the active mode. Only
  offer modes in `CaptureCoordinator.AvailableModes`.
- Look: 2 px accent border with a 1 px dark outer hairline so it reads on any background; labels are
  dark translucent pills with white text; fonts scale with the monitor being drawn on.

### 5.3 After-capture pipeline (WP0) and toast (WP2)

- `CaptureCoordinator.Complete`: copy the image to the clipboard (must finish within 100 ms of the
  selection), save the file on a background thread and set `SavedPath`, then either open the
  capture in the main window or show the toast, as `Capture.AfterCapture` says (`OpenInApp`, the
  default, or `ShowPreview`). Each step follows its setting. `CaptureAndEdit` (the overlay's edit
  mode) always opens the window; a quick capture (`SelectionRequest.Quick`, `capture.region.edit`)
  never does. A finished recording follows `AfterCapture` too.
- Clipboard: one `DataObject` holding a 32bppRgb `Bitmap` (no alpha, so nothing pastes with a black
  background) and a `"PNG"` stream; `SetDataObject(copy: true)` with retries.
- Files: PNG by default, JPG optional. Default folder `Pictures\CrispShot\{yyyy}-{MM}`. Default name
  `Screenshot {yyyy}-{MM}-{dd} {HH}{mm}{ss}`. Tokens: date and time parts, `{title}`, `{process}`,
  `{w}`, `{h}`, `{n}`. Window titles are not in the default name because they can contain customer
  names. Collisions get " (2)".
- Toast: a small card at the bottom-right of the work area on the monitor where the capture
  happened; never takes focus (`WS_EX_NOACTIVATE`, tool window); stacks up to three. Thumbnail up to
  260 × 160. Hover reveals actions: Copy, Edit, Pin, Save as, Open folder, Close. Click opens the
  capture in the main window. Dragging the thumbnail out starts a file drag, so it can be dropped into Teams, Outlook or
  Explorer. Auto-closes after `Toast.DurationSeconds` (paused while hovered). 150 ms fade/slide in.
- CrispShot's own transient windows (toasts, recording border and bar, scrolling HUD) set
  `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)` so they never appear in captures; on systems
  where that fails, hide them before a capture.

### 5.4 Pin window (WP2)

Borderless, always-on-top window showing an image at 1:1. Drag to move, wheel to zoom, Ctrl+C
copies, Esc or double-click closes, right-click menu (Copy, Save as, Edit, Close). Opened from the
toast, the main window, or "Pin clipboard image".

### 5.5 Annotation editor (WP3) and the main window (0.3)

- The main window (`Features/Home`): a left sidebar of large action buttons (Capture region in
  accent, Capture window, Capture full screen, Scrolling capture, Record screen, Grab text) with
  their shortcuts, a compact list (Open image, Paste clipboard image, Pin clipboard image, Quick
  capture) and Change shortcuts, Settings, Open captures folder at the bottom; the editor view on
  the right; Recent along the bottom (this run's items first, then the newest captures and
  recordings in the captures folder). Default 1100 × 720 DIPs, minimum 860 × 560, size and place
  remembered (hidden settings `General.MainWindowBounds`, `MainWindowMaximized`; off-screen falls
  back to the primary monitor, `Core/Workspace/WindowPlacement`).
- Workspace: each capture or opened image is an item holding its base image, annotation document
  and undo history in memory (`EditorSession`). Switching items keeps them editable. For
  CrispShot's own captures (files in the captures folder) the flattened image is written to the
  item's file when the user switches away, copies, minimises or exits (encoded on a background
  thread). An image opened from outside the captures folder is never overwritten automatically
  (0.4): only Save or Save as write it, and when it is evicted or the app exits with unsaved
  markup, a marked-up copy is saved as a new file in the captures folder. Base images and
  annotation documents are never written to disk (guides excepted, see 5.11). At most 12 items or
  300 MB stay editable (`Core/Workspace/SessionBudget`); an evicted item is flattened to its file
  and becomes a plain image.
- The editor view (`EditorView`, a `UserControl`): tool strip with Copy (accent), Save, Save as,
  Pin at the right, properties strip (colour swatches, thickness S/M/L/XL, text size, fill or
  outline, shadow on/off), canvas, status line (zoom %, image size). Tool keys work only while
  focus is inside the view and never while typing.
- Tools and keys: Select `V`, Arrow `A`, Line `L`, Rectangle `R`, Ellipse `O`, Text `T`, Step number
  `N`, Highlighter `H`, Pen `P`, Blur/redact `B`, Crop `C`. Tooltips show the key.
- Objects stay editable: select, move, resize by handles, Delete, arrow-key nudge, Ctrl+D duplicate,
  double-click to edit text. Step numbers renumber automatically when one is deleted. Unlimited
  undo/redo (Ctrl+Z, Ctrl+Y).
- Model in `Core/Annotations` (objects in image-pixel coordinates, command stack, hit-testing,
  arrowhead geometry, serialisable state), fully unit-tested. Rendering in WPF: one custom element
  hosting `DrawingVisual`s (base image, one per annotation, selection adorner). Export renders the
  same visuals without the adorner into a `RenderTargetBitmap` at image resolution, so the output is
  exactly what the user sees.
- Pixel effects are computed in Core from the base image and shown as bitmap patches: Pixelate
  (default redaction), Blur (strong, multi-pass), Solid fill, and Highlight as a true multiply blend
  so highlighted text stays crisp. Recompute is throttled while dragging.
- Crop is a command (undoable); the base image is kept and export honours the crop rectangle.
- Canvas: Ctrl+wheel zoom, Ctrl+0 fit, Ctrl+1 100%, Space-drag or middle-drag pans. At 100% one
  image pixel is one device pixel on any DPI (compensate for the monitor scale). Nearest-neighbour
  scaling at 100% and above, high quality below.
- Colours: Red `#E5484D` (default), Orange `#F76B15`, Yellow `#FFC53D`, Green `#30A46C`, Blue
  `#0090FF`, Purple `#8E4EC6`, Black `#1B1B1B`, White `#FFFFFF`, plus a hex field. The last-used
  colour and size are remembered per tool.
- Copy: Ctrl+C (when not editing text). Enter copies and, when `Editor.CloseAfterCopy` ("Minimise
  after copy") is on, minimises the window. Save overwrites the item's file if it has one,
  otherwise Save as. Ctrl+Shift+S is Save as. Esc minimises the window; nothing is lost.
- Loads from: every capture (by default), the toast, "Paste clipboard image", "Open image", Ctrl+V
  in the window, a file dropped on the window, `CrispShot.exe edit <file>`. There is no separate
  editor window.

### 5.6 Screen recording (WP4)

- Flow: select a region (overlay in Record mode), optional countdown, then record. A thin accent
  border sits just outside the region and a small control bar (timer, pause/resume, stop, discard)
  sits outside it; both are excluded from capture. Stop also via the tray icon and the `tools.record`
  hotkey if assigned.
- Formats: MP4 (H.264 via Media Foundation Sink Writer, default 30 fps) or GIF (own encoder,
  default 15 fps). Video only; no audio in v1.
- Frames: GDI `BitBlt` of the region on a dedicated background thread, cursor drawn in when enabled
  (`GetCursorInfo` + `DrawIconEx`). Stopwatch pacing with true timestamps; when late, drop frames
  rather than drift. Pause excludes paused time.
- MP4 specifics: hand-declared COM interop (use `_VtblGapN_M` placeholders for unused slots).
  `MFStartup(0x00020070)`. Output type H264, progressive, frame size, frame rate, 1:1 pixel aspect,
  bitrate from quality. Input type RGB32 with `MF_MT_DEFAULT_STRIDE` set for top-down rows; verify
  orientation and channel order in the self-test. Width and height must be even. Try hardware
  transforms first, then software. If the sink writer cannot be created, fall back to GIF and say so.
- GIF specifics, in `Core/Gif`: LZW, a palette built from the first frames plus a small colour cube,
  frame differencing (only the changed bounding box, transparent for unchanged pixels), delays in
  centiseconds, loop forever. Must encode in real time with bounded memory. Unit-test by decoding
  the output with an independent decoder in the test project.
- Limits: stop at `Recording.MaxDurationMinutes` or when free disk space drops below 200 MB. Regions
  larger than the encoder limit are scaled down, with a note in the toast.
- Result: saved as `Recording {date} {time}.mp4|gif` in the captures folder, then a file toast
  (Open, Open folder, Copy file, Delete). "Copy file" puts the file on the clipboard as a file drop.

### 5.7 Scrolling capture (WP5)

- Flow: select the scrollable area (overlay in Scroll mode; clicking a window selects it). A small
  HUD outside the region shows progress ("Capturing… 6 frames · Esc to stop").
- Loop on a background thread: capture, scroll, wait until two successive captures are identical
  (or `SettleTimeoutMs`), capture, align with the previous frame, append the new rows. Stop when a
  scroll produces no movement, on Esc, at `MaxFrames` or `MaxHeightPx`, or when alignment fails
  (keep what was stitched and say it stopped early).
- Scrolling: park the cursor at the centre of the region and send mouse-wheel input with
  `SendInput`. Alternative methods in settings: Page Down or Down keys (restore focus to the
  previously active window first).
- `Core/Stitching` (pure, unit-tested): row hashes that ignore a strip at the right edge
  (scrollbar); detect static bands at the top and bottom (sticky headers and footers) and keep them
  once; find the vertical offset with the best row-match ratio, preferring offsets close to the
  previous step when content repeats; tolerate a few mismatching rows (hover highlight under the
  cursor). Tests build a tall synthetic page and simulate scrolling with varying steps, sticky
  bands, repeated rows and noise, then compare the stitched result with the original.
- The result goes through the normal after-capture pipeline as `CaptureKind.Scrolling`.
- Best effort by nature. Pages that lazy-load, animate, or change while scrolling can stitch
  imperfectly; the user guide says so.

### 5.8 Text grab / OCR (WP5)

- Flow: select a region (overlay in Text mode). Recognise, copy the text to the clipboard when
  `Ocr.AutoCopy` is on, and show a small result window near the selection: editable text, Copy,
  language picker when more than one OCR language is installed.
- Engine: Windows' built-in offline OCR (`Windows.Media.Ocr`). Use it late-bound through reflection
  so there is no compile-time WinRT reference, no extra DLL, and the project still builds on Linux:
  `Type.GetType("Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType=WindowsRuntime")`;
  `SoftwareBitmap.CreateCopyFromBuffer` with an `IBuffer` from `WindowsRuntimeBufferExtensions.AsBuffer`
  (in-box `System.Runtime.WindowsRuntime`); await through `WindowsRuntimeSystemExtensions.AsTask`.
  Run on a background thread, never block the UI thread on it.
- Upscale small text 2x before recognition (setting, default on); respect `MaxImageDimension`.
- `Core/Ocr`: turn recognised lines and word boxes into text with sensible line breaks; unit-tested.
- No OCR language installed: a clear message that says where to add one in Windows Settings.

### 5.9 Settings, welcome, about (WP6)

- A `FluentWindow` with a left navigation list (General, Capture, Hotkeys, Editor, Recording,
  Scrolling, Text, Guides, About) and pages made of cards, like Windows 11 Settings.
- Pages are generated from the `[SettingsSection]` and `[Setting]` metadata: bool gives a toggle,
  enum a combo box, a ranged number a slider with a value, a folder path a path box with a modern
  folder picker (`IFileOpenDialog`), free text a text box. A property added to a settings class
  shows up without any UI work. Changes apply immediately and are saved. Each page has "Reset to
  defaults".
- Hotkeys page: every `AppAction` with a hotkey box and a status chip (OK, in use by another app,
  unassigned). The hotkey box records the next key combination from normal key events while focused
  (no hooks) and suspends the global hotkeys while recording. PrtScn only produces a key-up event, so
  handle it on key-up. Backspace or Delete clears. If bare PrtScn is assigned and does not register,
  explain the Windows setting that controls it.
- General: Start with Windows (off by default; shows the real registry state; the Run value passes
  `--autostart`), Show in Start menu (off by default; shows whether the shortcut exists), theme
  (System, Light, Dark), tray left-click action (including "Open main window").
- First run: a small welcome flyout near the tray with the four default shortcuts, a tip to drag the
  icon out of the tray overflow, and the Start with Windows toggle.
- About: version and build, "Works fully offline. No network access by design.", open log folder.

### 5.10 Settings schema (WP0 creates; owners may add properties to their own section)

| Section | Properties (default) |
|---|---|
| General | StartWithWindows (false), ShowInStartMenu (false), Theme (System), TrayLeftClick (CaptureRegion), FirstRunDone (false), CloseToTrayHintShown (false), StartMenuOfferDone (false) |
| Capture | CopyToClipboard (true), SaveToFile (true), AfterCapture (OpenInApp; 0.2's OpenEditor is ignored), ShowToast (true), IncludeCursor (false), SaveFolder (Pictures\CrispShot), MonthlySubfolders (true), FileNamePattern, ImageFormat (Png), JpegQuality (90), ShowMagnifier (true), DetectWindows (true), AdjustBeforeCapture (false), DelaySeconds (0) |
| Hotkeys | map of action id to gesture text |
| Toast | DurationSeconds (5) |
| Editor | CloseAfterCopy (true), RedactMode (Pixelate), Shadow (true), per-tool last colour and size |
| Recording | Format (Mp4), Mp4Fps (30), GifFps (15), CaptureCursor (true), CountdownSeconds (0), Quality (Normal), MaxDurationMinutes (30) |
| Scrolling | Method (MouseWheel), WheelNotches (3), SettleTimeoutMs (700), MaxHeightPx (30000), MaxFrames (200) |
| Ocr | Language ("" = automatic), AutoCopy (true), Upscale (true) |
| Guides | DefaultScope (ActiveWindow), ClickMarker (true), DefaultMode (HowTo), TesterName (""), AlwaysHide ("", one term per line, a multi-line text setting), OpenAfterExport (true) |

Settings live in `%APPDATA%\CrispShot\settings.json`. If a `settings.json` sits next to the exe, that
file is used instead (portable mode, handy for handing teammates a pre-configured folder).

### 5.11 Guide Builder (0.4)

Specified in [GUIDE-BUILDER.md](GUIDE-BUILDER.md). Core model, `.crispguide` package, step text,
sensitive-text matcher and exporters in `Core/Guides`; recording (session, HUD, start panel,
shortcut and Raw Input click capture, UI Automation step titles) and the Guide view (steps,
editor, test evidence fields, sensitive data check, export, save and open, autosave to
`%LOCALAPPDATA%\CrispShot\guides` with recovery at the next start) in `Features/Guides`. A saved
guide and its working copy hold each step's screenshot with redactions burned in plus its other
markup as editable annotations.

## 6. Design system (WP1)

Windows 11 Fluent look built from scratch in `Themes/` with no dependencies.

- Tokens, as `DynamicResource` brushes so themes switch live:

  | Token | Dark | Light |
  |---|---|---|
  | Window background | `#202020` | `#F3F3F3` |
  | Surface (cards, flyouts) | `#2B2B2B` | `#FFFFFF` |
  | Surface alt | `#323232` | `#F9F9F9` |
  | Hover / pressed overlay | white 6% / 4% | black 4% / 2% |
  | Stroke / strong stroke | white 8% / 14% | black 6% / 12% |
  | Text primary / secondary / tertiary | `#FFFFFF` / `#C5C5C5` / `#9A9A9A` | `#1B1B1B` / `#5D5D5D` / `#6E6E6E` |
  | Accent fallback / text on accent | `#60CDFF` / `#000000` | `#005FB8` / `#FFFFFF` |
  | Danger / success / warning | `#FF6B6B` / `#6CCB5F` / `#FCE100` | `#C42B1C` / `#0F7B0F` / `#9D5D00` |

  The accent follows the Windows accent colour when available, picking a shade that keeps 4.5:1
  contrast against the surface.
- Type: `Segoe UI Variable Text, Segoe UI`. Caption 12, body 14, body strong 14 semibold, subtitle
  20 semibold, title 28 semibold. Icons: `Segoe Fluent Icons, Segoe MDL2 Assets` at 16 px; only use
  code points present in both fonts.
- Metrics: controls 32 px high with 4 px radius; cards and flyouts 8 px radius with a 1 px stroke;
  page padding 24, card padding 16, gaps 8 and 12. Focus visuals must be visible for keyboard users.
- Styles (implicit where sensible, keyed variants listed in `Themes/README.md`): Button (standard,
  accent, subtle), icon button, toggle button, radio "segmented" group, CheckBox, toggle switch,
  TextBox, ComboBox, Slider, ScrollBar (thin overlay style), ToolTip, ContextMenu / MenuItem /
  Separator (MenuItem renders a string `Icon` as a glyph and shows `InputGestureText` right-aligned
  in the secondary colour), ListBox for navigation, card container, info bar, key-cap chip.
- `FluentWindow`: `WindowChrome` with a custom title bar (app icon, title, minimise / maximise /
  close), `TitleBarContent` slot, correct maximised bounds, and DWM polish through
  `ThemeManager.ApplyWindowChrome` (immersive dark mode, rounded corners, backdrop for flyouts),
  all best-effort so Windows 10 still works.
- `ThemeManager`: reads `AppsUseLightTheme` and the accent colour, follows changes through
  `SystemEvents.UserPreferenceChanged`, swaps the colour dictionary, raises `Changed`.
- Motion: 120 to 160 ms fades and small slides for flyouts and toasts. Nothing animated in the overlay.
- `ThemeGallery.SaveSnapshots` renders every style in both themes to PNG for review from CI.
- `Themes/README.md` documents every resource key and style for the feature builders.

## 7. Verification

Nothing here can be run on Windows by the builders directly, so the app is built to verify itself.

- **Linux, every change:** `./build.sh` builds the exe and runs the Core unit tests. Zero errors
  and no new warnings.
- **Unit tests (Core):** geometry, pixel ops, JSON and settings round-trips, hotkey parsing, file
  naming, annotation model and undo, GIF encode/decode round-trip, stitching, OCR text assembly.
- **Guards (tests, run in CI against the built exe via `CRISPSHOT_EXE`):** the exe references no
  type in `System.Net*`, `System.Web*`, `Windows.Networking*`, `Windows.Web*` and imports nothing
  from `ws2_32`, `winhttp`, `wininet`, `urlmon`; no `SetWindowsHookEx` import; the build output
  folder contains only `CrispShot.exe`.
- **Self-test (Windows):** `CrispShot.exe --selftest <dir>` discovers every `ISelfTest`, runs them
  on the UI thread with a timeout, and writes `report.md`, `report.json` and `snapshots/*.png`.
  Exit code 0 only if nothing failed; skips carry a reason. Required coverage: screen capture,
  clipboard round-trip, hotkey registration, settings on disk, theme gallery (both themes), tray
  menu, overlay states, toast, pin, editor with every annotation type and its exported image,
  settings pages, GIF and MP4 recording of a moving test pattern, scrolling capture of a generated
  tall test window compared with the known content, OCR of rendered text.
- **CI (`.github/workflows/build.yml`, `windows-latest`):** set the display to 1920 × 1080, try to
  enable Media Foundation and the en-US OCR capability (ignore failures), build, run tests on
  net10.0 and net48, run the guards, run the self-test, add `report.md` to the job summary, upload
  the exe and the self-test folder as artifacts. A `v*` tag publishes a GitHub Release with the exe.
- **Visual review:** the integration package downloads the snapshots, looks at them, and fixes what
  looks wrong, repeating until the UI is clean in both themes.
- **Real hardware:** mixed-DPI multi-monitor behaviour, the PrtScn key on real keyboards and
  endpoint-protection reactions can only be confirmed on the owner's laptop.

## 8. Work packages

| Wave | Package | Owns |
|---|---|---|
| 1 | WP0 Foundation | everything not listed below, including `Core/{Geometry,Imaging,Json,Settings,Hotkeys,Naming}`, `Native/`, `Platform/`, `Shell/`, `SelfTest/`, `Program.cs`, `App.xaml*`, project files, `build.sh`, CI, icon, feature module stubs |
| 1 | WP1 Design system | `src/CrispShot/Themes/**` |
| 2 | WP2 Capture UX | `Features/{Overlay,Toast,Pin}/**`, `Core/Selection/**`, `Core/Settings/{Capture,Toast}Settings.cs` |
| 2 | WP3 Editor | `Features/Editor/**`, `Core/Annotations/**`, `Core/Settings/EditorSettings.cs` |
| 2 | WP4 Recording | `Features/Recording/**`, `Core/Gif/**`, `Core/Settings/RecordingSettings.cs` |
| 2 | WP5 Scrolling + OCR | `Features/{Scrolling,Ocr}/**`, `Core/{Stitching,Ocr}/**`, `Core/Settings/{Scrolling,Ocr}Settings.cs` |
| 2 | WP6 Settings UI | `Features/Settings/**`, `Core/Settings/GeneralSettings.cs` |
| 3 | WP7 Integration | whole repo: merge fallout, self-test coverage, CI to green, visual review, docs, release |

Each package also owns the matching folder under `tests/CrispShot.Core.Tests/`. Waves run in
order; packages inside a wave run in parallel, each in its own git worktree and branch.

**Done means:** `./build.sh` passes; Core logic has unit tests; every Windows-only path has a
self-test; the final report lists what was verified and what could not be.

## 9. Rules for builders

1. Stay inside your owned paths. If a contract seems wrong or missing, do not change it; work
   around it and list it under "Contract requests" in your report.
2. Work only inside your own worktree. Commit there when done, on your branch. Never push, switch
   branches, rebase, or touch other worktrees.
3. No new NuGet packages in the app project. No network code. No hooks. See section 1.
4. Windows-only code cannot be run here, so write it defensively: check every Win32 return value,
   log failures with context, degrade gracefully, release handles in `finally`. Double-check struct
   layouts, `SetLastError`, string marshalling and COM vtable order against the documented
   definitions; this is where blind builds fail.
5. Keep the UI thread free: nothing over 50 ms except the screen capture itself.
6. Code style: file-scoped namespaces, nullable enabled, small focused classes, no dead code or
   leftover stubs. Comments explain why (interop quirks, DPI traps), not what. User-facing text is
   plain English in sentence case.
7. Make rendering testable off-screen (a pure function of state) so the self-test can snapshot it.
8. Final report: files added, what you ran and its result, Windows-only risks you could not verify
   (most likely first), contract requests.

## 10. Known limits and risks

- Unsigned exe: SmartScreen may warn on first run after download ("More info", "Run anyway", or
  Properties, Unblock).
- HDR displays can produce washed-out GDI captures.
- MP4 depends on the H.264 encoder that ships with Windows client editions; GIF is the fallback.
- Scrolling capture is best effort (section 5.7).
- Elevated (admin) windows ignore synthetic scroll input from a non-elevated app.

## 11. Phase 2 (after v1 ships): licensing and the Microsoft Store

Goal: keep the app free for individuals and make income possible without breaking section 1. No
network code is added by either part.

### 11.1 Decisions the owner makes before any of this is built

1. Which features are Pro. Recommendation: everything in v1 stays free, including the Guide
   Builder (0.4); Pro is business extras (deployable installer, policy-locked settings, a branded
   guide template).
2. Licence terms: one-time or yearly, per user or per seat.
3. The final product name. The Store identity and the licence format both carry it.
4. Where Pro is sold. Recommendation: keys sold on the owner's own checkout page, so one key works
   in the Store build and the direct download, and the app never talks to a store service.

### 11.2 Phase 2a: offline licence key

- A licence is a compact signed token: a small JSON payload (product, licence id, licensee,
  edition, seats, issued date, optional expiry, feature list) plus an ECDSA P-256 signature, as
  one line of base64url text. The user pastes it into a new Licence page in Settings, or drops a
  `.lic` file next to the exe.
- Verification is local, with in-box cryptography (`ECDsa.Create(ECParameters)` and `VerifyData`,
  available on both net48 and the test runtime), against a public key compiled into the app. The
  no-network guard tests stay as they are.
- `Core/Licensing`: parse, verify, `LicenseState` (edition, licensee, features, expiry) and
  `IsEnabled(feature)`. Unit-tested with a test key pair, including tampered, expired, wrong
  product and malformed tokens.
- UI: Licence page (paste, status, licensee, remove), "Licensed to …" in About, a small Pro badge
  and a plain explanation where a locked feature is invoked. No nagging in the free edition.
- A separate issuer tool (`tools/license-issuer`, its own project, never shipped in the app) signs
  licences. The private key is generated and kept by the owner, outside the repository and outside
  CI. The repository only ever holds the public key.
- Honest limits, to state in the docs: there is no activation server, so a key can be copied, and
  a .NET app can be patched. This protects against casual use, not determined piracy. Revocation
  is only possible by shipping a revoked-id list in a later version.

### 11.3 Phase 2b: Microsoft Store packaging

Status: built (`packaging/`, `tools/make-msix.ps1`, `Core/Packaging`, `Platform/PackagedStartup.cs`,
self-test `Store.Packaged`), with the Partner Center identity in `packaging/identity.json` (Store
name "CrispShot Pro"; the app still calls itself CrispShot). The listing screenshots come from the
self-test `Store.Screenshots` (published to the `ci-results` branch), the listing art from
`tools/make-icon.py --listing`. See `docs/STORE-SUBMISSION.md`.

- The same exe wrapped as a full-trust MSIX package, built in CI. Store packages are signed by
  Microsoft, which removes the SmartScreen warning, and the Store client handles updates, so the
  app still contains no update code.
- CI: build the package with the Windows SDK tools, install a test-signed copy on the runner and
  run the self-test from the installed package, so packaged behaviour is verified, not assumed.
- Behaviour that changes when packaged (detect with `GetCurrentPackageFullName`):
  - Start with Windows uses the manifest's startup task and the `StartupTask` API instead of the
    HKCU Run value.
  - Portable mode is off (the install folder is read-only).
  - `%APPDATA%` and `%LOCALAPPDATA%` writes are redirected by Windows to the package's own
    storage; captures still go to the real Pictures folder.
- Assets: the Store icon set generated by `tools/make-icon.py`, listing text, screenshots, and a
  privacy policy stating that nothing is collected or sent.
- Owner actions: a Microsoft Partner Center developer account (identity verification can take
  days), reserving the name, pasting the identity values into the manifest, and submitting.
- The portable exe stays available from GitHub Releases for people who cannot use the Store. It
  remains unsigned unless a code-signing certificate is bought.

### 11.4 Order and checks

2a first (it is independent of packaging), then 2b. Each is one work package on the same model
as v1: build on Opus, verify through the Windows self-test, visual review from snapshots. Legal
texts (licence terms, privacy policy) are drafted for review by someone qualified, not final.
