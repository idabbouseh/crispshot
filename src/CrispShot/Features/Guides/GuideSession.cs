using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Guides;
using CrispShot.Core.Imaging;
using CrispShot.Platform;

namespace CrispShot.Features.Guides;

internal enum GuideSessionState { Idle, Running, Paused, Finished }

/// <summary>What each step captures (GUIDE-BUILDER flow 1).</summary>
internal enum StepScope { ActiveWindow, FullScreen, Region }

/// <summary>The choices of the start panel.</summary>
internal sealed class GuideStartOptions
{
    public string Title { get; set; } = "";
    public GuideMode Mode { get; set; } = GuideMode.HowTo;
    public StepScope Scope { get; set; } = StepScope.ActiveWindow;

    /// <summary>The region chosen once, in physical screen pixels (for <see cref="StepScope.Region"/>).</summary>
    public RectI Region { get; set; }

    /// <summary>"Capture a step on every mouse click". Off unless the user turns it on for this guide.</summary>
    public bool CaptureClicks { get; set; }

    /// <summary>Adds a click marker to each step (setting Guides.ClickMarker).</summary>
    public bool ClickMarker { get; set; } = true;

    /// <summary>The tester of a test evidence guide (setting Guides.TesterName).</summary>
    public string Tester { get; set; } = "";
}

/// <summary>
/// One recording: the guide being built, its step images (kept as PNG bytes, encoded off the UI
/// thread) and the state machine Idle, Running, Paused, Finished. UI thread only.
/// </summary>
internal sealed class GuideSession
{
    private readonly Dictionary<string, StepRecord> _records = new Dictionary<string, StepRecord>(StringComparer.Ordinal);

    public GuideSession(GuideStartOptions options)
    {
        Options = options ?? throw new ArgumentNullException(nameof(options));
        Guide = new Guide { Title = (options.Title ?? "").Trim(), Mode = options.Mode, Created = DateTime.Now, Tester = (options.Tester ?? "").Trim() };
    }

    public GuideStartOptions Options { get; }
    public Guide Guide { get; }
    public StepImageStore Content { get; } = new StepImageStore();
    public GuideSessionState State { get; private set; } = GuideSessionState.Idle;

    /// <summary>Set once the guide went to the workspace; later title updates are dropped.</summary>
    public bool HandedOver { get; set; }

    /// <summary>Steps that are not notes.</summary>
    public int StepCount => Guide.Steps.Count(s => !s.IsNote);

    /// <summary>Raised after any change (state, steps, a title resolved).</summary>
    public event EventHandler? Changed;

    public void SetState(GuideSessionState state)
    {
        if (State == GuideSessionState.Finished || state == State) return;
        if (state == GuideSessionState.Idle) throw new InvalidOperationException("A session cannot go back to Idle.");
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a captured step. <paramref name="clickInImage"/> places the click marker
    /// (null when the pointer was outside the image); <paramref name="target"/> is null for a
    /// capture without a click (titled "Step N").</summary>
    public GuideStep AddCapture(PixelBuffer image, PointI? clickInImage, ClickTarget? target, uint markerColor, DateTime time)
    {
        if (image == null) throw new ArgumentNullException(nameof(image));
        var step = new GuideStep
        {
            Time = time,
            ImageWidth = image.Width,
            ImageHeight = image.Height,
            Click = clickInImage,
        };
        Guide.Steps.Add(step);
        var record = new StepRecord(target, markerColor);
        _records[step.Id] = record;
        step.Title = StepText.Describe(target, Guide.NumberOf(step));
        Content.AddImage(step.Id, image);
        WriteAnnotations(step, record);
        Changed?.Invoke(this, EventArgs.Empty);
        return step;
    }

    public GuideStep AddNote(string text, DateTime time)
    {
        var step = new GuideStep { IsNote = true, Title = (text ?? "").Trim(), Time = time };
        Guide.Steps.Add(step);
        Changed?.Invoke(this, EventArgs.Empty);
        return step;
    }

    /// <summary>Removes the last step or note. False when there is none.</summary>
    public bool UndoLast()
    {
        if (Guide.Steps.Count == 0) return false;
        var last = Guide.Steps[Guide.Steps.Count - 1];
        Guide.Steps.RemoveAt(Guide.Steps.Count - 1);
        _records.Remove(last.Id);
        Content.Remove(last.Id);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public GuideStep? LastStep => Guide.Steps.LastOrDefault(s => !s.IsNote);

    /// <summary>The click target of a step, when it was captured by a click.</summary>
    public ClickTarget? TargetOf(GuideStep step) => _records.TryGetValue(step.Id, out var r) ? r.Target : null;

    /// <summary>The second press of a double-click: the step's click becomes a double-click.</summary>
    public void MakeDoubleClick(GuideStep step)
    {
        if (!_records.TryGetValue(step.Id, out var record) || record.Target == null) return;
        record.Target.Action = ClickAction.DoubleClick;
        Retitle(step, record);
    }

    /// <summary>Writes the step title again after its target was resolved (off the UI thread).</summary>
    public void TargetResolved(GuideStep step)
    {
        if (!_records.TryGetValue(step.Id, out var record) || Guide.IndexOf(step.Id) < 0) return;
        Retitle(step, record);
    }

    private void Retitle(GuideStep step, StepRecord record)
    {
        step.Title = StepText.Describe(record.Target, Guide.NumberOf(step));
        WriteAnnotations(step, record);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void WriteAnnotations(GuideStep step, StepRecord record)
    {
        if (step.Click is not { } click || !Options.ClickMarker)
        {
            Content.SetAnnotations(step.Id, null);
            return;
        }
        var document = new AnnotationDocument(new SizeI(step.ImageWidth, step.ImageHeight));
        var marker = new ClickMarkerAnnotation
        {
            // The centre of the pixel the hot spot is on.
            Center = new PointD(click.X + 0.5, click.Y + 0.5),
            Color = record.MarkerColor,
            Button = record.Target?.Action switch
            {
                ClickAction.RightClick => ClickMarkerButton.Right,
                ClickAction.DoubleClick => ClickMarkerButton.Double,
                _ => ClickMarkerButton.Left,
            },
        };
        new AddCommand(marker).Apply(document);
        Content.SetAnnotations(step.Id, AnnotationSerializer.ToJson(document));
    }

    private sealed class StepRecord
    {
        public StepRecord(ClickTarget? target, uint markerColor)
        {
            Target = target;
            MarkerColor = markerColor;
        }

        public ClickTarget? Target { get; }
        public uint MarkerColor { get; }
    }
}

/// <summary>
/// Step images as PNG bytes. Encoding starts on a worker thread as soon as a step is captured so
/// the UI thread only pays for the screen grab; reading a PNG waits for its encoding.
/// </summary>
internal sealed class StepImageStore : IStepContent
{
    private readonly object _gate = new object();
    private readonly Dictionary<string, Task<byte[]>> _png = new Dictionary<string, Task<byte[]>>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _json = new Dictionary<string, string>(StringComparer.Ordinal);

    public void AddImage(string stepId, PixelBuffer image)
    {
        var task = Task.Run(() => ImageCodec.EncodePng(image));
        lock (_gate) _png[stepId] = task;
    }

    public void SetAnnotations(string stepId, string? json)
    {
        lock (_gate)
        {
            if (json == null) _json.Remove(stepId);
            else _json[stepId] = json;
        }
    }

    public void Remove(string stepId)
    {
        lock (_gate)
        {
            _png.Remove(stepId);
            _json.Remove(stepId);
        }
    }

    public byte[]? GetPng(string stepId)
    {
        Task<byte[]>? task;
        lock (_gate) _png.TryGetValue(stepId, out task);
        return task?.GetAwaiter().GetResult();
    }

    public string? GetAnnotationsJson(string stepId)
    {
        lock (_gate) return _json.TryGetValue(stepId, out var j) ? j : null;
    }

    /// <summary>Completes when every image is encoded; then copies everything into a
    /// <see cref="MemoryStepContent"/> for the guide workspace.</summary>
    public async Task<MemoryStepContent> SnapshotAsync()
    {
        List<KeyValuePair<string, Task<byte[]>>> images;
        lock (_gate) images = _png.ToList();
        await Task.WhenAll(images.Select(i => i.Value)).ConfigureAwait(true);
        var memory = new MemoryStepContent();
        foreach (var i in images) memory.SetPng(i.Key, i.Value.Result);
        lock (_gate)
        {
            foreach (var j in _json) memory.SetAnnotationsJson(j.Key, j.Value);
        }
        return memory;
    }
}
