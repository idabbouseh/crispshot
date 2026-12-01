# Building a feature

Read PLAN.md sections 1 to 4 and 9 first. Edit only your owned paths (PLAN section 8); the project
globs pick up new files. `Shell/FeatureCatalog.cs` already lists your `Features/<Name>/<Name>Module.cs`:
rewrite that class. `Initialize` runs once on the UI thread, before hotkeys and the tray exist.

```csharp
public sealed class RecordingModule : IFeatureModule
{
    private AppServices _services = null!;
    public string Name => "Recording";
    public void Initialize(AppServices services) => _services = services; // e.g. services.Editor = new EditorService(services);
    public IEnumerable<ISelectionHandler> SelectionHandlers => new[] { new RecordHandler(this) }; // Mode = SelectionMode.Record
    public IEnumerable<AppAction> Actions => new[]
    {
        // Same id as a built-in action (Shell/ActionIds.cs) replaces it; a new id adds one.
        new AppAction(ActionIds.Record, "Record screen", Glyphs.Record, ActionGroups.Tools, 0, ToggleRecording),
    };
}
```

- Replaceable services on `AppServices`: `RegionSelector`, `Toasts`, `Editor`, `Pins`, `SettingsUi`.
- A handler makes its mode appear in `services.Capture.AvailableModes`; the overlay offers only those.
- The shell registers every action's hotkey; `Actions`, `GetHotkey`, `SetHotkey`, `GetHotkeyStatus` serve settings.
- Hold `services.Capture.EnterBusy("recording")` (an IDisposable) during long flows; `services.Tray.SetRecording(true, Stop)`.
- Finished images go through `services.Capture.Complete(new CaptureResult(image, kind, rect))`.
- Wrap user-triggered work in `services.Guard("Saving", () => ...)`; return from threads with `services.RunOnUi`.

## Platform helpers

| Need | Call |
|---|---|
| Product name in any string, folder or value | `AppInfo.Name`, `AppInfo.Version` |
| Place a WPF window in physical pixels / get its DPI scale | `WindowUtil.SetBoundsPhysical`, `WindowUtil.GetScale` |
| Toast-like window that never takes focus | `WindowUtil.MakeNoActivate(window)` |
| Keep a transient window out of captures | `WindowUtil.ExcludeFromCapture(window)` |
| Screen pixels (honours IncludeCursor, hides fallback windows) | `services.Capture.CaptureScreen(rect)` |
| Save path (capture or recording), temp file | `Paths.ResolveSavePath(s.Capture, ctx, ".mp4", FileNameTemplate.DefaultRecordingPattern)`, `Paths.NewTempFile(".gif")` |
| Images and clipboard | `ImageCodec.Load/Save/ToBitmapSource`, `ClipboardService.SetImage/SetFiles/GetImage` |
| Log (never titles, clipboard text or image content) | `Log.Info/Warn/Error` |
| Tray title that changes at runtime ("Stop recording"), re-read each time the menu opens | `action.TitleProvider = () => recording ? "Stop recording" : null` |
| Pause all global hotkeys (reference-counted: one `Resume` per `Suspend`) | `services.Hotkeys.Suspend()` / `Resume()` |
| A hotkey only while a flow runs (Esc during scrolling); the settings sync leaves it alone | `using var esc = services.Hotkeys.RegisterTemporary("scrolling.stop", gesture, Stop)` |
| Screen pixels with the cursor forced on or off | `services.Capture.CaptureScreen(rect, includeCursor: false)` |
| Window list including CrispShot's own pins and editors (not toasts or bars excluded from capture) | `WindowFinder.TopLevelWindows(includeOwnWindows: true)` |
| Move a `SizeToContent` window in physical pixels without resizing it | `WindowUtil.MovePhysical(window, point)` |
| A window that must reach the screen (automatic for `FluentWindow`, `ThemeManager.ApplyWindowChrome` and every `WindowUtil` helper; call it yourself only for other windows) | `FirstFrameGuard.Attach(window)` before or after `Show` |
| Start with Windows failing | handled by the shell: the setting reverts, `Store.Changed` fires, a warning toast explains |

**net48 timing trap.** On .NET Framework `TimeSpan.FromMilliseconds`, `FromSeconds` and friends
round to whole milliseconds; modern .NET keeps the fraction. Unit tests run on both, so build
precise durations with `TimeSpan.FromTicks` (or compare in whole milliseconds), as a GIF timing
test that failed only on net48 showed.

## Adding a setting

Add a property with a default to your section class. The settings window builds itself from the
attribute; loading clamps to `Min`/`Max`; old files without it get the default.

```csharp
[Setting("Show countdown", "Count down before recording starts.", Order = 7)]
public bool ShowCountdown { get; set; } = true;
[Setting("Bitrate", Order = 8, Min = 1, Max = 20, Step = 1, Unit = "Mbit/s")]
public int BitrateMbps { get; set; } = 6;
```

Read `services.Settings.Recording.BitrateMbps`; change it, then `services.Store.Save()` (raises
`Store.Changed`). `Kind = SettingKind.Hidden` stores state without UI.

## Writing a self-test

Any class implementing `ISelfTest` (in your feature folder) is discovered and run on the UI thread
by `CrispShot.exe --selftest <dir> [--filter Recording]`, with the app fully started.

```csharp
[SelfTestTimeout(180)]
internal sealed class GifRecordingSelfTest : ISelfTest
{
    public string Name => "Recording.Gif";
    public void Run(SelfTestContext ctx)
    {
        if (!ctx.Services.Capture.AvailableModes.Contains(SelectionMode.Record)) ctx.Skip("No record handler.");
        var file = Path.Combine(ctx.WorkDir, "test.gif");  // record a test window, then ctx.WaitUntil(...)
        ctx.Check(File.Exists(file), "the GIF was written");      // records a failure, continues
        ctx.Require(new FileInfo(file).Length > 0, "non-empty");   // records a failure, stops
        ctx.SaveSnapshot("recording-first-frame", ImageCodec.Load(file)); // Visual, BitmapSource or PixelBuffer
    }
}
```

`ctx.DoEvents()` lets a shown window render; `ctx.PumpFor` waits with the dispatcher running.
Settings, logs and captures go to the output folder, never the user's.
