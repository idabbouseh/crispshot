using System;
using System.Collections.Generic;
using CrispShot.Core.Annotations;
using CrispShot.Core.Guides;

namespace CrispShot.Features.Guides;

/// <summary>
/// A guide open for editing: the model with its undo stack, and each step's image (PNG bytes) and
/// annotations (JSON), by step id. Content of a deleted step is kept so undo can bring it back.
/// Only the selected step is decoded (by the Guide view). UI thread only.
/// </summary>
internal sealed class GuideDocument : IStepContent
{
    private readonly Dictionary<string, byte[]> _png = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _json = new Dictionary<string, string>(StringComparer.Ordinal);
    private long _savedContent;
    private long _checkedStack = -1, _checkedContent = -1;

    public GuideDocument(Guide guide)
    {
        Guide = guide ?? throw new ArgumentNullException(nameof(guide));
        Stack = new GuideCommandStack(guide);
        Stack.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public Guide Guide { get; }
    public GuideCommandStack Stack { get; }

    /// <summary>Names this document's working copy in the autosave folder.</summary>
    public string Id { get; } = Guid.NewGuid().ToString("N");

    /// <summary>The .crispguide file it was opened from or last saved to (null: never saved).</summary>
    public string? FilePath { get; set; }

    /// <summary>Goes up when a step's image or annotations change (the guide stack counts the rest).</summary>
    public long ContentRevision { get; private set; }

    /// <summary>The guide, a step's text or a step's markup changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Unsaved changes (edits since the last save, or a guide that was never saved).</summary>
    public bool IsDirty => FilePath == null || Stack.IsDirty || ContentRevision != _savedContent;

    /// <summary>The sensitive data check ran on exactly what the guide holds now.</summary>
    public bool CheckIsCurrent => _checkedStack == Stack.Revision && _checkedContent == ContentRevision;

    public static GuideDocument From(Guide guide, IStepContent content, string? filePath = null)
    {
        var doc = new GuideDocument(guide) { FilePath = filePath };
        foreach (var s in guide.Steps)
        {
            if (content.GetPng(s.Id) is byte[] png) doc._png[s.Id] = png;
            if (content.GetAnnotationsJson(s.Id) is string json) doc._json[s.Id] = json;
        }
        if (filePath != null) doc.MarkSaved();
        return doc;
    }

    public byte[]? GetPng(string stepId) => _png.TryGetValue(stepId, out var b) ? b : null;

    public string? GetAnnotationsJson(string stepId) => _json.TryGetValue(stepId, out var j) ? j : null;

    /// <summary>The step's annotations as a document, or null when it has none (or they do not parse).</summary>
    public AnnotationDocument? GetAnnotations(string stepId)
    {
        string? json = GetAnnotationsJson(stepId);
        if (json == null) return null;
        try
        {
            return AnnotationSerializer.FromJson(json);
        }
        catch (Exception ex) when (ex is FormatException || ex is Core.Json.JsonException)
        {
            Platform.Log.Warn("A guide step's annotations could not be read; the step shows its image only.");
            return null;
        }
    }

    /// <summary>Replaces a step's annotations (from the editor or the sensitive data check).</summary>
    public void SetAnnotations(string stepId, string? json, bool raise = true)
    {
        string? old = GetAnnotationsJson(stepId);
        if (old == json) return;
        if (json == null) _json.Remove(stepId);
        else _json[stepId] = json;
        ContentChanged(raise);
    }

    /// <summary>Replaces a step's image and annotations (redactions burned in on save).</summary>
    public void SetContent(string stepId, byte[]? png, string? json)
    {
        if (png == null) _png.Remove(stepId);
        else _png[stepId] = png;
        if (json == null) _json.Remove(stepId);
        else _json[stepId] = json;
        ContentChanged(true);
    }

    public void MarkSaved()
    {
        _savedContent = ContentRevision;
        Stack.MarkSaved();
    }

    public void MarkChecked()
    {
        _checkedStack = Stack.Revision;
        _checkedContent = ContentRevision;
    }

    private void ContentChanged(bool raise)
    {
        ContentRevision++;
        if (raise) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The steps' content as a plain snapshot (for saving off the UI thread).</summary>
    public MemoryStepContent Snapshot()
    {
        var m = new MemoryStepContent();
        foreach (var s in Guide.Steps)
        {
            m.SetPng(s.Id, GetPng(s.Id));
            m.SetAnnotationsJson(s.Id, GetAnnotationsJson(s.Id));
        }
        return m;
    }

    /// <summary>A copy of the guide (steps cloned) that later edits do not change.</summary>
    public Guide CloneGuide()
    {
        var g = new Guide
        {
            Title = Guide.Title,
            Mode = Guide.Mode,
            Created = Guide.Created,
            Tester = Guide.Tester,
            Environment = Guide.Environment,
            TestCase = Guide.TestCase,
            AlwaysHide = new List<string>(Guide.AlwaysHide),
        };
        foreach (var s in Guide.Steps) g.Steps.Add(s.Clone());
        return g;
    }
}
