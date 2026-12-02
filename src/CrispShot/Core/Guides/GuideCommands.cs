using System;
using System.Collections.Generic;

namespace CrispShot.Core.Guides;

/// <summary>A reversible change to a guide. Commands keep step objects, not copies of images:
/// a deleted step's content must stay in the content store until the guide is saved, so undo
/// can bring it back.</summary>
public interface IGuideCommand
{
    string Name { get; }
    void Apply(Guide guide);
    void Revert(Guide guide);
}

/// <summary>Adds a step (or a note) at an index; past the end appends.</summary>
public sealed class AddStepCommand : IGuideCommand
{
    private readonly GuideStep _step;
    private readonly int _index;

    public AddStepCommand(GuideStep step, int index = int.MaxValue)
    {
        _step = step ?? throw new ArgumentNullException(nameof(step));
        _index = index;
    }

    public GuideStep Step => _step;
    public string Name => _step.IsNote ? "Add note" : "Add step";

    public void Apply(Guide guide)
    {
        if (guide.IndexOf(_step.Id) >= 0) throw new InvalidOperationException("The step is already in the guide.");
        guide.Steps.Insert(Math.Max(0, Math.Min(_index, guide.Steps.Count)), _step);
    }

    public void Revert(Guide guide) => guide.Steps.Remove(_step);

    /// <summary>A text-only note inserted at <paramref name="index"/> (above a step: its index;
    /// below: its index + 1).</summary>
    public static AddStepCommand InsertNote(int index, string title, string description, DateTime time) =>
        new AddStepCommand(new GuideStep { IsNote = true, Title = title ?? "", Description = description ?? "", Time = time }, index);
}

public sealed class DeleteStepCommand : IGuideCommand
{
    private readonly string _id;
    private GuideStep? _removed;
    private int _index = -1;

    public DeleteStepCommand(string stepId) => _id = stepId ?? throw new ArgumentNullException(nameof(stepId));

    public string Name => "Delete step";

    public void Apply(Guide guide)
    {
        _index = guide.IndexOf(_id);
        if (_index < 0) throw new InvalidOperationException("The step is not in the guide.");
        _removed = guide.Steps[_index];
        guide.Steps.RemoveAt(_index);
    }

    public void Revert(Guide guide)
    {
        if (_removed != null) guide.Steps.Insert(Math.Min(_index, guide.Steps.Count), _removed);
    }
}

/// <summary>Moves a step to a new index (the index it has after the move).</summary>
public sealed class MoveStepCommand : IGuideCommand
{
    private readonly string _id;
    private readonly int _newIndex;
    private int _oldIndex = -1;

    public MoveStepCommand(string stepId, int newIndex)
    {
        _id = stepId ?? throw new ArgumentNullException(nameof(stepId));
        _newIndex = newIndex;
    }

    public string Name => "Move step";

    public void Apply(Guide guide)
    {
        _oldIndex = guide.IndexOf(_id);
        if (_oldIndex < 0) throw new InvalidOperationException("The step is not in the guide.");
        Move(guide, _oldIndex, _newIndex);
    }

    public void Revert(Guide guide)
    {
        int now = guide.IndexOf(_id);
        if (now >= 0) Move(guide, now, _oldIndex);
    }

    private static void Move(Guide guide, int from, int to)
    {
        var step = guide.Steps[from];
        guide.Steps.RemoveAt(from);
        guide.Steps.Insert(Math.Max(0, Math.Min(to, guide.Steps.Count)), step);
    }
}

/// <summary>Edits fields of one step (title, description, evidence fields, status ...). The
/// step object stays the same; its field values are swapped on undo and redo.</summary>
public sealed class EditStepCommand : IGuideCommand
{
    private readonly string _id;
    private readonly Action<GuideStep> _edit;
    private GuideStep? _before;
    private GuideStep? _after;

    public EditStepCommand(string stepId, Action<GuideStep> edit, string name = "Edit step")
    {
        _id = stepId ?? throw new ArgumentNullException(nameof(stepId));
        _edit = edit ?? throw new ArgumentNullException(nameof(edit));
        Name = name;
    }

    public string Name { get; }

    public void Apply(Guide guide)
    {
        var step = guide.Find(_id) ?? throw new InvalidOperationException("The step is not in the guide.");
        if (_after == null)
        {
            _before = step.Clone();
            _edit(step);
            step.Id = _id;
            _after = step.Clone();
        }
        else
        {
            CopyFields(_after, step);
        }
    }

    public void Revert(Guide guide)
    {
        var step = guide.Find(_id);
        if (step != null && _before != null) CopyFields(_before, step);
    }

    private static void CopyFields(GuideStep from, GuideStep to)
    {
        to.Title = from.Title;
        to.Description = from.Description;
        to.Time = from.Time;
        to.IsNote = from.IsNote;
        to.ImageWidth = from.ImageWidth;
        to.ImageHeight = from.ImageHeight;
        to.Click = from.Click;
        to.Expected = from.Expected;
        to.Actual = from.Actual;
        to.Comment = from.Comment;
        to.Status = from.Status;
    }
}

/// <summary>Edits guide-level fields (title, mode, tester, environment, test case, always-hide).</summary>
public sealed class EditGuideCommand : IGuideCommand
{
    private readonly Action<Guide> _edit;
    private Guide? _before;
    private Guide? _after;

    public EditGuideCommand(Action<Guide> edit, string name = "Edit guide")
    {
        _edit = edit ?? throw new ArgumentNullException(nameof(edit));
        Name = name;
    }

    public string Name { get; }

    public void Apply(Guide guide)
    {
        if (_after == null)
        {
            _before = guide.CloneHeader();
            var steps = guide.Steps;
            _edit(guide);
            guide.Steps = steps;
            _after = guide.CloneHeader();
        }
        else
        {
            guide.CopyHeaderFrom(_after);
        }
    }

    public void Revert(Guide guide)
    {
        if (_before != null) guide.CopyHeaderFrom(_before);
    }
}

/// <summary>Several commands as one undo step (for example "Hide selected" over many steps).</summary>
public sealed class CompositeGuideCommand : IGuideCommand
{
    private readonly List<IGuideCommand> _commands;

    public CompositeGuideCommand(string name, IEnumerable<IGuideCommand> commands)
    {
        Name = name;
        _commands = new List<IGuideCommand>(commands);
    }

    public string Name { get; }

    public void Apply(Guide guide)
    {
        foreach (var c in _commands) c.Apply(guide);
    }

    public void Revert(Guide guide)
    {
        for (int i = _commands.Count - 1; i >= 0; i--) _commands[i].Revert(guide);
    }
}

/// <summary>Undo and redo over a guide.</summary>
public sealed class GuideCommandStack
{
    private readonly List<IGuideCommand> _undo = new List<IGuideCommand>();
    private readonly List<IGuideCommand> _redo = new List<IGuideCommand>();
    private int _savedDepth;

    public GuideCommandStack(Guide guide) => Guide = guide ?? throw new ArgumentNullException(nameof(guide));

    public Guide Guide { get; }
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoName => CanUndo ? _undo[_undo.Count - 1].Name : null;
    public string? RedoName => CanRedo ? _redo[_redo.Count - 1].Name : null;

    /// <summary>True when the guide differs from the last <see cref="MarkSaved"/>.</summary>
    public bool IsDirty => _savedDepth != _undo.Count;

    /// <summary>Goes up on every change, undo and redo; compare it with a stored value to tell
    /// whether anything changed since then (for example since the last sensitive-data check).</summary>
    public long Revision { get; private set; }

    public event EventHandler? Changed;

    public void Execute(IGuideCommand command)
    {
        if (command == null) throw new ArgumentNullException(nameof(command));
        command.Apply(Guide);
        _undo.Add(command);
        if (_savedDepth > _undo.Count - 1 && _redo.Count > 0) _savedDepth = -1; // the saved state can no longer be reached
        _redo.Clear();
        OnChanged();
    }

    public bool Undo()
    {
        if (!CanUndo) return false;
        var c = _undo[_undo.Count - 1];
        _undo.RemoveAt(_undo.Count - 1);
        c.Revert(Guide);
        _redo.Add(c);
        OnChanged();
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var c = _redo[_redo.Count - 1];
        _redo.RemoveAt(_redo.Count - 1);
        c.Apply(Guide);
        _undo.Add(c);
        OnChanged();
        return true;
    }

    public void MarkSaved()
    {
        _savedDepth = _undo.Count;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged()
    {
        Revision++;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
