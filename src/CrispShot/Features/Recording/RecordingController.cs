using System;
using System.IO;
using System.Windows.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Recording;

/// <summary>What the user ends up with; raised by <see cref="RecordingController.Finished"/>.</summary>
internal sealed class RecordingResult
{
    public RecordingResult(RecordingOutcome outcome, string? savedPath)
    {
        Outcome = outcome;
        SavedPath = savedPath;
    }

    public RecordingOutcome Outcome { get; }
    /// <summary>The file in the captures folder, or null (discarded, cancelled or failed).</summary>
    public string? SavedPath { get; }
}

/// <summary>
/// Runs recordings on the UI thread side: holds the coordinator's busy flag for the whole
/// session, shows the frame and control bar, runs the countdown, mirrors the state in the tray,
/// and turns the outcome into a saved file and a toast. One recording at a time.
/// </summary>
internal sealed class RecordingController
{
    private readonly AppServices _services;
    private IDisposable? _busy;
    private RecordingOverlay? _overlay;
    private RecordingSession? _session;
    private DispatcherTimer? _timer;
    private DateTime _countdownEnd;
    private DateTime _startedAt;
    private RectI _region;
    private RecordingOptions? _options;

    public RecordingController(AppServices services) => _services = services;

    /// <summary>The controller of the running app (self-tests use it).</summary>
    public static RecordingController? Current { get; set; }

    public bool IsActive => _busy != null;
    public bool IsCountingDown => _busy != null && _session == null;
    public RecordingSession? Session => _session;
    public RecordingOverlay? Overlay => _overlay;
    public RecordingResult? LastResult { get; private set; }

    /// <summary>The tray title of the record action while one runs ("Stop recording 0:42"), else
    /// null so the menu shows "Record screen". Read each time the menu opens.</summary>
    public string? TrayTitle =>
        !IsActive ? null
        : _session == null ? "Cancel recording"
        : "Stop recording (" + RecordingControlBar.FormatElapsed(_session.Elapsed) + ")";

    /// <summary>Raised on the UI thread when a recording (or countdown) ends, saved or not.</summary>
    public event EventHandler<RecordingResult>? Finished;

    /// <summary>The tools.record action: select a region when idle, stop when recording.</summary>
    public void Toggle()
    {
        if (IsActive) Stop();
        else _services.Capture.StartSelection(SelectionMode.Record);
    }

    /// <summary>Starts recording a region (physical pixels) with the current settings.</summary>
    public void Start(RectI region) => Start(region, RecordingOptions.From(_services.Settings.Recording), _services.Settings.Recording.CountdownSeconds);

    public void Start(RectI region, RecordingOptions options, int countdownSeconds)
    {
        if (IsActive)
        {
            Log.Info("A recording is already running; the new request is ignored.");
            return;
        }
        try
        {
            RecordingLayout.Plan(region, options.Format);
        }
        catch (ArgumentException ex)
        {
            _services.Toasts.ShowMessage("Cannot record this area", ex.Message, ToastKind.Warning);
            return;
        }

        _busy = _services.Capture.EnterBusy("recording");
        try
        {
            _region = region;
            _options = options;
            _startedAt = DateTime.Now;
            _overlay = new RecordingOverlay(region);
            _overlay.Bar.PauseClicked += (_, _) => _services.Guard("Pausing the recording", TogglePause);
            _overlay.Bar.StopClicked += (_, _) => _services.Guard("Stopping the recording", Stop);
            _overlay.Bar.DiscardClicked += (_, _) => _services.Guard("Discarding the recording", Discard);
            _services.Tray.SetRecording(true, Stop);

            _timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) => _services.Guard("Updating the recording bar", Tick);
            if (countdownSeconds > 0)
            {
                _countdownEnd = DateTime.UtcNow + TimeSpan.FromSeconds(countdownSeconds);
                _overlay.Bar.SetState(RecordingBarState.Countdown, TimeSpan.FromSeconds(countdownSeconds));
                _overlay.Show();
            }
            else
            {
                _overlay.Bar.SetState(RecordingBarState.Recording, TimeSpan.Zero);
                _overlay.Show();
                BeginSession();
            }
            _timer.Start();
        }
        catch
        {
            TearDown();
            throw;
        }
    }

    public void TogglePause()
    {
        var session = _session;
        if (session == null || _overlay == null || !session.IsCapturing) return;
        if (session.IsPaused) session.Resume();
        else session.Pause();
        Tick();
    }

    /// <summary>Stops and saves. During the countdown it cancels.</summary>
    public void Stop() => End(discard: false);

    public void Discard() => End(discard: true);

    private void End(bool discard)
    {
        if (!IsActive) return;
        if (_session == null)
        {
            Log.Info("Recording cancelled during the countdown.");
            var outcome = new RecordingOutcome { Discarded = true };
            TearDown();
            Report(new RecordingResult(outcome, null));
            return;
        }
        _session.Stop(discard);
        _overlay?.Bar.SetState(RecordingBarState.Saving, TimeSpan.Zero);
    }

    private void BeginSession()
    {
        var capture = _services.Settings.Capture;
        _session = new RecordingSession(_region, _options!, Paths.TempDir, Paths.ResolveCaptureFolder(capture));
        _session.Finished += outcome => Finish(outcome);
        _session.Start();
    }

    private void Tick()
    {
        var bar = _overlay?.Bar;
        if (bar == null) return;
        if (_session == null)
        {
            var left = _countdownEnd - DateTime.UtcNow;
            if (left > TimeSpan.Zero)
            {
                bar.SetState(RecordingBarState.Countdown, left);
                return;
            }
            bar.SetState(RecordingBarState.Recording, TimeSpan.Zero);
            BeginSession();
            return;
        }
        if (bar.State == RecordingBarState.Saving) return;
        bar.SetState(_session.IsPaused ? RecordingBarState.Paused : RecordingBarState.Recording, _session.Elapsed);
    }

    // Encoder thread: move the file into place there (it can be large), then report on the UI thread.
    private void Finish(RecordingOutcome outcome)
    {
        string? saved = null;
        Exception? saveError = null;
        if (outcome.FilePath != null)
        {
            try
            {
                saved = MoveIntoCapturesFolder(outcome);
            }
            catch (Exception ex)
            {
                saveError = ex;
                Log.Error("Moving the recording into the captures folder failed.", ex);
            }
        }
        _services.RunOnUi(() =>
        {
            TearDown();
            var result = new RecordingResult(outcome, saved);
            if (saveError != null)
                _services.Toasts.ShowMessage("Could not save the recording", saveError.Message + " The file is in " + Path.GetDirectoryName(outcome.FilePath) + ".", ToastKind.Error);
            else ShowResult(result);
            Report(result);
        });
    }

    private string MoveIntoCapturesFolder(RecordingOutcome outcome)
    {
        string extension = Path.GetExtension(outcome.FilePath!);
        var context = new FileNameContext { Time = _startedAt, Width = outcome.Size.Width, Height = outcome.Size.Height };
        string target = Paths.ResolveSavePath(_services.Settings.Capture, context, extension, FileNameTemplate.DefaultRecordingPattern);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Move(outcome.FilePath!, target);
        Log.Info("Saved recording " + Path.GetFileName(target) + " (" + new FileInfo(target).Length / 1024 + " KB).");
        return target;
    }

    private void ShowResult(RecordingResult result)
    {
        var o = result.Outcome;
        if (o.Discarded)
        {
            _services.Toasts.ShowMessage("Recording discarded", "Nothing was saved.", ToastKind.Info);
            return;
        }
        if (o.Error != null || result.SavedPath == null)
        {
            _services.Toasts.ShowMessage("Recording failed", o.Error?.Message ?? "The recording could not be saved.", ToastKind.Error);
            return;
        }
        string title = o.AutoStopReason != null ? "Recording stopped and saved" : "Recording saved";
        // A finished recording follows "After a capture", like a screenshot.
        if (_services.Settings.Capture.AfterCapture == AfterCapture.OpenInApp)
            _services.MainWindow.ShowRecording(result.SavedPath, o.Thumbnail);
        else
            _services.Toasts.ShowFile(result.SavedPath, o.Thumbnail, title);
        // ShowFile has no message line, so the notes go in a second, informational toast.
        string? details = Join(o.AutoStopReason, o.Note);
        if (details != null)
            _services.Toasts.ShowMessage(title, details, o.Format != _options?.Format ? ToastKind.Warning : ToastKind.Info);
    }

    private static string? Join(string? a, string? b) =>
        a == null ? b : b == null ? a : a + " " + b;

    private void Report(RecordingResult result)
    {
        LastResult = result;
        Finished?.Invoke(this, result);
    }

    private void TearDown()
    {
        _timer?.Stop();
        _timer = null;
        try
        {
            _overlay?.Dispose();
        }
        finally
        {
            _overlay = null;
            _session = null;
            _services.Tray.SetRecording(false, null);
            _busy?.Dispose();
            _busy = null;
        }
    }
}
