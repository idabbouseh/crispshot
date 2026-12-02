using System;
using System.Collections.Generic;
using CrispShot.Core.Geometry;

namespace CrispShot.Core.Annotations;

/// <summary>An undoable change to an <see cref="AnnotationDocument"/>.</summary>
public interface IDocumentCommand
{
    /// <summary>Short sentence-case description ("Add arrow").</summary>
    string Name { get; }

    void Apply(AnnotationDocument document);

    void Revert(AnnotationDocument document);
}

/// <summary>Adds an annotation on top (or at a given z-index).</summary>
public sealed class AddCommand : IDocumentCommand
{
    private readonly Annotation _annotation;
    private readonly int _index;

    public AddCommand(Annotation annotation, int index = int.MaxValue)
    {
        _annotation = annotation ?? throw new ArgumentNullException(nameof(annotation));
        _index = index;
    }

    public string Name => "Add " + KindNames.Of(_annotation.Kind);
    public Annotation Annotation => _annotation;

    public void Apply(AnnotationDocument document) => document.Insert(_index, _annotation);

    public void Revert(AnnotationDocument document)
    {
        int i = document.IndexOf(_annotation.Id);
        if (i >= 0) document.RemoveAt(i);
    }
}

/// <summary>Removes an annotation, remembering its z-index for undo.</summary>
public sealed class RemoveCommand : IDocumentCommand
{
    private readonly int _id;
    private Annotation? _removed;
    private int _index = -1;

    public RemoveCommand(int id) => _id = id;

    public string Name => "Delete";

    public void Apply(AnnotationDocument document)
    {
        _index = document.IndexOf(_id);
        if (_index >= 0) _removed = document.RemoveAt(_index);
    }

    public void Revert(AnnotationDocument document)
    {
        if (_removed != null && _index >= 0) document.Insert(_index, _removed);
    }
}

/// <summary>Swaps an annotation for an edited copy with the same id (move, resize, restyle,
/// text change).</summary>
public sealed class ModifyCommand : IDocumentCommand
{
    private readonly Annotation _before;
    private readonly Annotation _after;

    public ModifyCommand(Annotation before, Annotation after, string name = "Edit")
    {
        _before = before ?? throw new ArgumentNullException(nameof(before));
        _after = after ?? throw new ArgumentNullException(nameof(after));
        if (before.Id != after.Id) throw new ArgumentException("Both versions must have the same id.", nameof(after));
        Name = name;
    }

    public string Name { get; }

    public void Apply(AnnotationDocument document) => document.Replace(_after);

    public void Revert(AnnotationDocument document) => document.Replace(_before);
}

/// <summary>Changes the crop rectangle; the base image is kept, so undo restores everything.</summary>
public sealed class CropCommand : IDocumentCommand
{
    private readonly RectI _newCrop;
    private RectI _oldCrop;

    public CropCommand(RectI newCrop) => _newCrop = newCrop;

    public string Name => "Crop";

    public void Apply(AnnotationDocument document)
    {
        _oldCrop = document.Crop;
        document.SetCrop(_newCrop);
    }

    public void Revert(AnnotationDocument document) => document.SetCrop(_oldCrop);
}

/// <summary>Several commands undone and redone as one step.</summary>
public sealed class CompositeCommand : IDocumentCommand
{
    private readonly List<IDocumentCommand> _commands;

    public CompositeCommand(string name, IEnumerable<IDocumentCommand> commands)
    {
        Name = name;
        _commands = new List<IDocumentCommand>(commands);
    }

    public string Name { get; }
    public int Count => _commands.Count;

    public void Apply(AnnotationDocument document)
    {
        foreach (var c in _commands) c.Apply(document);
    }

    public void Revert(AnnotationDocument document)
    {
        for (int i = _commands.Count - 1; i >= 0; i--) _commands[i].Revert(document);
    }
}

/// <summary>Unlimited undo and redo, plus a save point for "unsaved changes".</summary>
public sealed class CommandStack
{
    private readonly AnnotationDocument _document;
    private readonly List<IDocumentCommand> _undo = new List<IDocumentCommand>();
    private readonly List<IDocumentCommand> _redo = new List<IDocumentCommand>();
    // Undo depth at the last save; -1 when the saved state is no longer reachable.
    private int _savedDepth;

    public CommandStack(AnnotationDocument document) => _document = document ?? throw new ArgumentNullException(nameof(document));

    public AnnotationDocument Document => _document;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public string? UndoName => CanUndo ? _undo[_undo.Count - 1].Name : null;
    public string? RedoName => CanRedo ? _redo[_redo.Count - 1].Name : null;

    /// <summary>True when the document differs from the last <see cref="MarkSaved"/> (or from the
    /// start).</summary>
    public bool IsDirty => _savedDepth != _undo.Count;

    public event EventHandler? Changed;

    public void Execute(IDocumentCommand command)
    {
        if (command == null) throw new ArgumentNullException(nameof(command));
        command.Apply(_document);
        _undo.Add(command);
        if (_savedDepth > _undo.Count - 1) _savedDepth = -1;
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var c = _undo[_undo.Count - 1];
        _undo.RemoveAt(_undo.Count - 1);
        c.Revert(_document);
        _redo.Add(c);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var c = _redo[_redo.Count - 1];
        _redo.RemoveAt(_redo.Count - 1);
        c.Apply(_document);
        _undo.Add(c);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void MarkSaved()
    {
        _savedDepth = _undo.Count;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public static class KindNames
{
    public static string Of(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Arrow => "arrow",
        AnnotationKind.Line => "line",
        AnnotationKind.Rectangle => "rectangle",
        AnnotationKind.Ellipse => "ellipse",
        AnnotationKind.Text => "text",
        AnnotationKind.Step => "step number",
        AnnotationKind.Highlight => "highlight",
        AnnotationKind.Pen => "pen stroke",
        AnnotationKind.Redact => "redaction",
        AnnotationKind.ClickMarker => "click marker",
        _ => "annotation",
    };
}
