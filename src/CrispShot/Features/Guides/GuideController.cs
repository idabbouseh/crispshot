using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Native;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// Runs guide recording (GUIDE-BUILDER flows 1 to 3 and section 6): the start panel, the session,
/// shortcut and automatic step capture, normal captures turned into steps, the HUD, and the hand
/// over to <see cref="AppServices.GuideWorkspace"/> on Finish. UI thread only.
/// </summary>
internal sealed class GuideController : IDisposable
{
    /// <summary>How long Finish waits for step titles still being worked out.</summary>
    public static readonly TimeSpan ResolveGrace = TimeSpan.FromSeconds(3);

    private const int SM_CXDOUBLECLK = 36;
    private const int SM_CYDOUBLECLK = 37;

    private readonly AppServices _services;
    private readonly List<Task> _pending = new List<Task>();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly int _processId = Process.GetCurrentProcess().Id;
    private GuideRawMouse? _raw;
    private ClickThrottle _throttle;
    private GuideStartPanel? _panel;

    public GuideController(AppServices services)
    {
        _services = services;
        _throttle = NewThrottle();
    }

    /// <summary>The running instance, for the self-tests and the Guide view.</summary>
    public static GuideController? Current { get; set; }

    /// <summary>The session being recorded (Running or Paused), else null.</summary>
    public GuideSession? Session { get; private set; }

    public GuideHud? Hud { get; private set; }

    /// <summary>Whether raw mouse input is registered right now.</summary>
    public bool CapturesClicks => _raw?.IsRegistered == true;

    /// <summary>Step titles still being worked out in the background.</summary>
    public int PendingTitles => _pending.Count(t => !t.IsCompleted);

    /// <summary>Raised after a finished session was handed to the guide workspace.</summary>
    public event Action<GuideSession>? Finished;

    /// <summary>Self-tests only: windows of this process that count as another app's for clicks.</summary>
    internal Func<IntPtr, bool>? TreatAsForeign { get; set; }

    /// <summary>Tray title while recording.</summary>
    public string? TrayTitle => Session != null ? "Finish guide" : null;

    private string? StepShortcut => _services.GetHotkey(ActionIds.GuideStep)?.ToDisplayString();

    // ------------------------------------------------------------------ actions

    /// <summary>guide.start: the start panel, or Finish while a guide is being recorded.</summary>
    public void StartOrFinish()
    {
        if (Session != null)
        {
            Finish();
            return;
        }
        if (_panel != null)
        {
            _panel.Activate();
            return;
        }
        var panel = new GuideStartPanel(StepShortcut, _services.Settings.Guides);
        panel.Started += options => BeginAfterPanel(options);
        panel.Closed += (_, _) => _panel = null;
        _panel = panel;
        panel.Show();
        panel.Activate();
    }

    /// <summary>guide.step: a step now; with no session, a session with the default settings first.</summary>
    public GuideStep? StepNow()
    {
        if (Session == null)
        {
            var defaults = _services.Settings.Guides;
            // A region needs choosing first; a step taken at once uses the active window instead.
            Start(new GuideStartOptions
            {
                Mode = defaults.DefaultMode,
                Scope = defaults.DefaultScope == GuideStepScope.FullScreen ? StepScope.FullScreen : StepScope.ActiveWindow,
            });
        }
        return AddStep();
    }

    private async void BeginAfterPanel(GuideStartOptions options)
    {
        try
        {
            await _services.MainWindow.HideAsync();
            if (options.Scope == StepScope.Region)
            {
                // Let the start panel leave the screen before the overlay freezes it.
                await Task.Delay(200);
                SelectionResult? selection;
                using (_services.Capture.EnterBusy("Choosing the guide region"))
                using (CaptureExclusion.HideFallbackWindows())
                    selection = _services.RegionSelector.Select(new SelectionRequest(SelectionMode.Capture) { AllowModeSwitch = false });
                if (selection == null || selection.Rect.IsEmpty)
                {
                    Log.Info("Guide not started: no region chosen.");
                    return;
                }
                options.Region = selection.Rect;
            }
            Start(options);
        }
        catch (Exception ex)
        {
            ErrorGuard.Report("Starting the guide", ex);
        }
    }

    // ------------------------------------------------------------------ session

    public void Start(GuideStartOptions options)
    {
        if (Session != null) throw new InvalidOperationException("A guide is already being recorded.");
        if (options.Scope == StepScope.Region && options.Region.IsEmpty) options.Scope = StepScope.ActiveWindow;
        options.ClickMarker = _services.Settings.Guides.ClickMarker;
        options.Tester = _services.Settings.Guides.TesterName;
        var session = new GuideSession(options);
        session.SetState(GuideSessionState.Running);
        Session = session;
        _throttle = NewThrottle();
        _services.Capture.StepSink = TakeCapture;

        var hud = new GuideHud(StepShortcut);
        hud.AddStepClicked += (_, _) => _services.Guard("Adding a guide step", () => AddStep());
        hud.AddNoteClicked += (_, _) => _services.Guard("Adding a note", AskNote);
        hud.UndoClicked += (_, _) => _services.Guard("Undoing the last step", UndoLast);
        hud.PauseClicked += (_, _) => _services.Guard("Pausing the guide", TogglePause);
        hud.FinishClicked += (_, _) => _services.Guard("Finishing the guide", Finish);
        Hud = hud;
        session.Changed += (_, _) => UpdateHud(session);
        UpdateHud(session);
        hud.ShowOn(Monitors.UnderCursor());

        if (options.CaptureClicks) StartClickCapture();
        Log.Info("Guide recording started (" + options.Scope + ", " + options.Mode + ", clicks " + (options.CaptureClicks ? "on" : "off") + ").");
    }

    /// <summary>Captures one step per the session's scope, with the marker at the pointer. Null
    /// when no session is running (paused) or another capture is in progress.</summary>
    public GuideStep? AddStep()
    {
        var session = Session;
        if (session == null) return null;
        if (session.State != GuideSessionState.Running)
        {
            Hud?.Flash("Paused. Resume to add steps.");
            return null;
        }
        if (_services.Capture.IsBusy)
        {
            Log.Info("Guide step ignored: busy with " + _services.Capture.BusyReason + ".");
            return null;
        }
        var pointer = Monitors.CursorPosition();
        var (rect, _) = ScopeRect(pointer, forClick: false);
        var image = _services.Capture.CaptureScreen(rect, includeCursor: false);
        var step = session.AddCapture(image, ClickIn(rect, pointer), null, MarkerColor, DateTime.Now);
        Flash(session, step);
        return step;
    }

    /// <summary>A left or right button press from raw input (or a self-test). Captures first, then
    /// works out the title in the background.</summary>
    public GuideStep? OnPress(ClickAction action, PointI at)
    {
        var session = Session;
        if (session == null || session.State != GuideSessionState.Running || action == ClickAction.None) return null;
        if (IsOwnWindowAt(at)) return null;
        var decision = _throttle.Next(action, at, _clock.ElapsedMilliseconds);
        if (decision == ClickDecision.Ignore) return null;
        if (decision == ClickDecision.MakeDoubleClick)
        {
            var last = session.LastStep;
            if (last != null && session.TargetOf(last) != null)
            {
                session.MakeDoubleClick(last);
                Flash(session, last);
            }
            return last;
        }
        if (_services.Capture.IsBusy) return null;

        var (rect, window) = ScopeRect(at, forClick: true);
        var image = _services.Capture.CaptureScreen(rect, includeCursor: false);
        var click = ClickIn(rect, at);
        var target = new ClickTarget { Action = action, WindowTitle = window?.Title ?? "", AppName = window?.ProcessName ?? "" };
        var step = session.AddCapture(image, click, target, MarkerColor, DateTime.Now);
        Flash(session, step);
        _pending.RemoveAll(t => t.IsCompleted);
        _pending.Add(ResolveAsync(session, step, target, at, image, click));
        return step;
    }

    public void AddNote(string text)
    {
        var session = Session;
        if (session == null || string.IsNullOrWhiteSpace(text)) return;
        session.AddNote(text, DateTime.Now);
        Hud?.Flash("Note added");
    }

    public void UndoLast()
    {
        var session = Session;
        if (session == null) return;
        if (session.UndoLast()) Hud?.Flash("Removed the last step");
        _throttle = NewThrottle();
    }

    public void TogglePause()
    {
        var session = Session;
        if (session == null) return;
        if (session.State == GuideSessionState.Running)
        {
            StopClickCapture();
            session.SetState(GuideSessionState.Paused);
            Log.Info("Guide recording paused.");
        }
        else if (session.State == GuideSessionState.Paused)
        {
            session.SetState(GuideSessionState.Running);
            if (session.Options.CaptureClicks) StartClickCapture();
            Log.Info("Guide recording resumed.");
        }
    }

    public void Finish() => _ = FinishAsync();

    /// <summary>Stops recording and hands the guide to the workspace once every step title and
    /// image is ready.</summary>
    public async Task FinishAsync()
    {
        var session = Session;
        if (session == null) return;
        try
        {
            Session = null;
            StopClickCapture();
            _services.Capture.StepSink = null;
            Hud?.Close();
            Hud = null;
            session.SetState(GuideSessionState.Finished);
            var pending = _pending.Where(t => !t.IsCompleted).ToList();
            if (pending.Count > 0) await Task.WhenAny(Task.WhenAll(pending), Task.Delay(ResolveGrace));
            session.HandedOver = true;
            var content = await session.Content.SnapshotAsync();
            Log.Info("Guide recording finished: " + session.StepCount + " step(s), " + (session.Guide.Steps.Count - session.StepCount) + " note(s).");
            _services.GuideWorkspace.Open(session.Guide, content);
            Finished?.Invoke(session);
        }
        catch (Exception ex)
        {
            ErrorGuard.Report("Finishing the guide", ex);
        }
    }

    public void Dispose()
    {
        _raw?.Dispose();
        _raw = null;
        if (Session != null) _services.Capture.StepSink = null;
        Hud?.Close();
        Hud = null;
        _panel?.Close();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A normal capture (region, window, full screen, scrolling) while recording becomes a step.</summary>
    private bool TakeCapture(CaptureResult result)
    {
        var session = Session;
        if (session == null || session.State != GuideSessionState.Running) return false;
        // The pointer means something for window and screen captures; after a region or
        // scrolling capture it rests where the selection ended, which is no click.
        PointI? click = null;
        if (result.Kind == CaptureKind.Window || result.Kind == CaptureKind.FullScreen)
            click = ClickIn(result.SourceRect, Monitors.CursorPosition());
        if (click is { } c && (c.X >= result.Image.Width || c.Y >= result.Image.Height)) click = null;
        var step = session.AddCapture(result.Image, click, null, MarkerColor, result.Timestamp);
        Flash(session, step);
        return true;
    }

    /// <summary>Works the title out on a worker thread and applies it on the UI thread. The task
    /// completes once the title is applied (or dropped because the guide was handed over).</summary>
    private Task ResolveAsync(GuideSession session, GuideStep step, ClickTarget target, PointI at, PixelBuffer image, PointI? click)
    {
        var done = new TaskCompletionSource<bool>();
        Task.Run(() =>
        {
            try
            {
                StepTargetResolver.Resolve(target, at, image, click);
            }
            catch (Exception ex)
            {
                Log.Warn("Working out a step title failed.", ex);
            }
        }).ContinueWith(_ => _services.RunOnUi(() =>
        {
            try
            {
                if (session.HandedOver) return;
                session.TargetResolved(step);
                if (Session == session && session.LastStep == step) Flash(session, step);
            }
            finally
            {
                done.TrySetResult(true);
            }
        }), TaskScheduler.Default);
        return done.Task;
    }

    private void AskNote()
    {
        if (Session == null) return;
        var window = new GuideNoteWindow();
        window.Added += text => _services.Guard("Adding a note", () => AddNote(text));
        window.Show();
        window.Activate();
    }

    private void StartClickCapture()
    {
        _raw ??= new GuideRawMouse((action, at) => _services.Guard("Capturing a guide step", () => OnPress(action, at)));
        _throttle = NewThrottle();
        StepTargetResolver.WarmUp(Monitors.CursorPosition());
        if (!_raw.Register())
            _services.Toasts.ShowMessage("Clicks are not captured", "Windows did not allow " + AppInfo.Name +
                " to see mouse clicks. Use Add step or its shortcut instead.", ToastKind.Warning);
    }

    private void StopClickCapture() => _raw?.Unregister();

    private void UpdateHud(GuideSession session)
    {
        if (Session != session) return;
        Hud?.SetState(session.StepCount, session.State == GuideSessionState.Paused, session.Options.CaptureClicks, session.Guide.Steps.Count > 0);
    }

    private void Flash(GuideSession session, GuideStep step)
    {
        if (Hud == null) return;
        string title = StepText.Plain(step.Title);
        int n = session.Guide.NumberOf(step);
        Hud.Flash(n > 0 && title != "Step " + n ? n + ". " + title : title);
    }

    /// <summary>The screen area a step captures, and the window it shows when there is one.</summary>
    private (RectI Rect, WindowInfo? Window) ScopeRect(PointI pointer, bool forClick)
    {
        var options = Session!.Options;
        var monitor = Monitors.FromPoint(pointer).Bounds;
        WindowInfo? window = forClick ? WindowAt(pointer) : null;
        switch (options.Scope)
        {
            case StepScope.Region:
                return (options.Region, window);
            case StepScope.FullScreen:
                return (monitor, window);
            default:
                if (!forClick) window = WindowFinder.Foreground() ?? WindowFinder.TopLevelWindows().FirstOrDefault(w => !w.IsTaskbar);
                if (window == null || window.IsTaskbar) return (monitor, window);
                var rect = window.Bounds.Intersect(Monitors.VirtualScreen);
                return (rect.IsEmpty ? monitor : rect, window);
        }
    }

    private static PointI? ClickIn(RectI rect, PointI p) => rect.Contains(p) ? new PointI(p.X - rect.X, p.Y - rect.Y) : (PointI?)null;

    private static WindowInfo? WindowAt(PointI p)
    {
        var root = RootAt(p);
        return root == IntPtr.Zero ? null : WindowFinder.FromHandle(root);
    }

    private static IntPtr RootAt(PointI p)
    {
        var hwnd = User32.WindowFromPoint(new POINT { X = p.X, Y = p.Y });
        if (hwnd == IntPtr.Zero) return IntPtr.Zero;
        var root = User32.GetAncestor(hwnd, NativeConstants.GA_ROOT);
        return root == IntPtr.Zero ? hwnd : root;
    }

    /// <summary>Clicks on our own windows (the HUD, a note box, a toast) are not steps.</summary>
    private bool IsOwnWindowAt(PointI p)
    {
        var root = RootAt(p);
        if (root == IntPtr.Zero) return false;
        User32.GetWindowThreadProcessId(root, out uint pid);
        if (pid != _processId) return false;
        return TreatAsForeign?.Invoke(root) != true;
    }

    /// <summary>The click marker colour: the accent as used on light backgrounds, which is the
    /// darker shade, so the ring stays visible on bright app content.</summary>
    private static uint MarkerColor
    {
        get
        {
            var c = AccentShades.Resolve(dark: false).Accent;
            return 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
        }
    }

    private static ClickThrottle NewThrottle() =>
        new ClickThrottle((int)GetDoubleClickTime(), new SizeI(User32.GetSystemMetrics(SM_CXDOUBLECLK), User32.GetSystemMetrics(SM_CYDOUBLECLK)));

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();
}
