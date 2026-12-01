# Building a feature

Read PLAN.md sections 1 to 4 and 9 first. You edit only `Features/<Name>/**`, your `Core/<Area>/**`,
your `Core/Settings/<Section>Settings.cs` and your folder under `tests/`. New files are picked up
by the project globs; never touch a `.csproj`, `Shell/`, `Platform/` or `Themes/`.

## The module

`Shell/FeatureCatalog.cs` already lists your `Features/<Name>/<Name>Module.cs`. Rewrite that
class. `Initialize` runs once on the UI thread, before hotkeys and the tray exist.

```csharp
public sealed class RecordingModule : IFeatureModule
{
    private AppServices _services = null!;
    public string Name => "Recording";
    public void Initialize(AppServices services) => _services = services;   // or services.Editor = new EditorService(services);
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
- `services.Execute(id)`, `services.Actions`, `GetHotkey`, `SetHotkey`, `GetHotkeyStatus`
  serve the settings hotkey page. Hotkeys for every action are registered by the shell.
- Hold `using (services.Capture.EnterBusy("recording"))` for the whole of a long flow so hotkeys
  cannot start a second capture. `services.Tray.SetRecording(true, Stop)` shows the red dot.
- Finished images go through `services.Capture.Complete(new CaptureResult(image, kind, rect))`.
- Wrap user-triggered work in `services.Guard("Saving the recording", () => ...)`; background
  results come back with `services.RunOnUi(...)`.

## Platform helpers you should use

| Need | Call |
|---|---|
| Product name in any string, folder or value | `AppInfo.Name`, `AppInfo.Version` |
| Place a WPF window in physical pixels / get its DPI scale | `WindowUtil.SetBoundsPhysical`, `WindowUtil.GetScale` |
| Toast-like window that never takes focus | `WindowUtil.MakeNoActivate(window)` |
| Keep a transient window out of captures | `WindowUtil.ExcludeFromCapture(window)` |
| Screen pixels (honours IncludeCursor, hides fallback windows) | `services.Capture.CaptureScreen(rect)` |
| Monitors, cursor, windows | `Monitors.All/FromPoint/UnderCursor`, `WindowFinder.TopLevelWindows` |
| Save path for a capture or recording | `Paths.ResolveSavePath(settings.Capture, ctx, ".mp4", FileNameTemplate.DefaultRecordingPattern)` |
| Temp file | `Paths.NewTempFile(".gif")` |
| Images and clipboard | `ImageCodec.Load/Save/ToBitmapSource`, `ClipboardService.SetImage/SetFiles/GetImage` |
| Log (never titles, clipboard text or image content) | `Log.Info/Warn/Error` |

## Adding a setting

Add a property with a default to your section class. The settings window builds itself from it;
loading clamps it to `Min`/`Max`; missing values in old files get the default.

```csharp
[Setting("Show countdown", "Count down before recording starts.", Order = 7)]
public bool ShowCountdown { get; set; } = true;
[Setting("Bitrate", Order = 8, Min = 1, Max = 20, Step = 1, Unit = "Mbit/s")]
public int BitrateMbps { get; set; } = 6;
```

Read with `services.Settings.Recording.BitrateMbps`; change, then `services.Store.Save()`.
React to changes with `services.Store.Changed`. `Kind = SettingKind.Hidden` stores state without UI.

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
        var file = Path.Combine(ctx.WorkDir, "test.gif");
        // ... show a test window, record it, ctx.WaitUntil(() => File.Exists(file), TimeSpan.FromSeconds(30)) ...
        ctx.Check(File.Exists(file), "the GIF was written");      // records a failure, continues
        ctx.Require(new FileInfo(file).Length > 0, "non-empty");   // records a failure, stops
        ctx.SaveSnapshot("recording-first-frame", ImageCodec.Load(file)); // Visual, BitmapSource or PixelBuffer
        ctx.Note("Encoded 30 frames in 410 ms.");
    }
}
```

`ctx.DoEvents()` lets a shown window lay out and render; `ctx.PumpFor` waits while the dispatcher
runs. Settings, logs and captures go to the output folder, never the user's.
