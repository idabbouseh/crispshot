using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Annotations;

/// <summary>
/// The editable state of one image: annotations in z-order (first = bottom) and the crop
/// rectangle, all in base-image pixels. The base image itself is not stored here; crop only
/// changes what is exported. Change it through <see cref="CommandStack"/> so every edit can be
/// undone; the mutators are internal for the commands.
/// </summary>
public sealed class AnnotationDocument
{
    private readonly List<Annotation> _items = new List<Annotation>();
    private int _nextId = 1;
    private RectI _crop;

    public AnnotationDocument(SizeI imageSize)
    {
        if (imageSize.Width <= 0 || imageSize.Height <= 0) throw new ArgumentOutOfRangeException(nameof(imageSize));
        ImageSize = imageSize;
        _crop = new RectI(0, 0, imageSize.Width, imageSize.Height);
    }

    public SizeI ImageSize { get; }

    public RectI ImageBounds => new RectI(0, 0, ImageSize.Width, ImageSize.Height);

    /// <summary>The exported part of the base image. Equals <see cref="ImageBounds"/> when not cropped.</summary>
    public RectI Crop => _crop;

    public bool IsCropped => _crop != ImageBounds;

    /// <summary>Bottom to top.</summary>
    public IReadOnlyList<Annotation> Items => _items;

    /// <summary>Raised after every change, with the ids of the annotations that changed (empty
    /// when only the crop changed).</summary>
    public event EventHandler<DocumentChangedEventArgs>? Changed;

    /// <summary>The number the next new step badge gets.</summary>
    public int NextStepNumber
    {
        get
        {
            int n = 1;
            foreach (var a in _items) if (a is StepAnnotation) n++;
            return n;
        }
    }

    public Annotation? Find(int id)
    {
        foreach (var a in _items) if (a.Id == id) return a;
        return null;
    }

    public int IndexOf(int id)
    {
        for (int i = 0; i < _items.Count; i++) if (_items[i].Id == id) return i;
        return -1;
    }

    /// <summary>The topmost annotation under the point, or null.</summary>
    public Annotation? HitTest(PointD p, double tolerance)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
            if (_items[i].HitTest(p, tolerance)) return _items[i];
        return null;
    }

    /// <summary>Gives a new annotation an id. Commands call this once, before the first insert.</summary>
    public void AssignId(Annotation annotation)
    {
        if (annotation == null) throw new ArgumentNullException(nameof(annotation));
        if (annotation.Id == 0) annotation.Id = _nextId++;
        else if (annotation.Id >= _nextId) _nextId = annotation.Id + 1;
    }

    internal void Insert(int index, Annotation annotation)
    {
        AssignId(annotation);
        if (IndexOf(annotation.Id) >= 0) throw new InvalidOperationException("Annotation " + annotation.Id + " is already in the document.");
        _items.Insert(Math.Max(0, Math.Min(index, _items.Count)), annotation);
        Renumber(annotation.Id);
    }

    internal Annotation RemoveAt(int index)
    {
        var removed = _items[index];
        _items.RemoveAt(index);
        Renumber(removed.Id);
        return removed;
    }

    internal void Replace(Annotation annotation)
    {
        int i = IndexOf(annotation.Id);
        if (i < 0) throw new InvalidOperationException("Annotation " + annotation.Id + " is not in the document.");
        _items[i] = annotation;
        Renumber(annotation.Id);
    }

    internal void Move(int id, int newIndex)
    {
        int i = IndexOf(id);
        if (i < 0) return;
        var a = _items[i];
        _items.RemoveAt(i);
        _items.Insert(Math.Max(0, Math.Min(newIndex, _items.Count)), a);
        Renumber(id);
    }

    internal void SetCrop(RectI crop)
    {
        _crop = ClampCrop(crop);
        Changed?.Invoke(this, new DocumentChangedEventArgs(Array.Empty<int>(), cropChanged: true));
    }

    /// <summary>The crop limited to the image; an empty result means "no crop".</summary>
    public RectI ClampCrop(RectI crop)
    {
        var r = crop.Intersect(ImageBounds);
        return r.IsEmpty ? ImageBounds : r;
    }

    // Steps are numbered by z-order, so numbering is a pure function of the list. Renumbered
    // badges are replaced by clones (instances in the document are never mutated in place, so
    // undo snapshots and the renderer's caches stay valid).
    private void Renumber(int changedId)
    {
        var changed = new List<int> { changedId };
        int n = 1;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i] is not StepAnnotation step) continue;
            if (step.Number != n)
            {
                var copy = (StepAnnotation)step.Clone();
                copy.Number = n;
                _items[i] = copy;
                if (copy.Id != changedId) changed.Add(copy.Id);
            }
            n++;
        }
        Changed?.Invoke(this, new DocumentChangedEventArgs(changed, cropChanged: false));
    }
}

public sealed class DocumentChangedEventArgs : EventArgs
{
    public DocumentChangedEventArgs(IReadOnlyList<int> ids, bool cropChanged)
    {
        Ids = ids;
        CropChanged = cropChanged;
    }

    public IReadOnlyList<int> Ids { get; }
    public bool CropChanged { get; }
}
