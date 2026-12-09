using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Settings;
using CrispShot.Shell;

namespace CrispShot.Features.Editor;

/// <summary>
/// The editor's interaction logic: the current tool, selection, drawing, moving and resizing by
/// handles, in-place text editing, crop, and the keyboard commands. It changes the document only
/// through the command stack, so everything is undoable. The window owns one controller.
/// </summary>
internal sealed class EditorController
{
    private const double DragThreshold = 3;     // element units before a press becomes a move
    private const double MinShapeSize = 3;      // element units for a new shape to count

    private enum Mode { None, Drawing, Moving, Resizing, Panning, CropNew, CropMove, CropResize }

    private readonly AnnotationCanvas _canvas;
    private readonly Canvas _overlay;
    private readonly ToolMemory _memory;
    private readonly AppServices? _services;
    private readonly EffectCache _effects;

    private Mode _mode;
    private PointD _downImage;
    private Point _downElement;
    private Point _lastElement;
    private MouseButton _panButton;
    private System.Windows.Shapes.Rectangle? _textFrame;
    private bool _moved;
    private Annotation? _original;
    private Annotation? _working;
    private HandleKind _handle;
    private RectI _cropAtDown;
    private RectI _pendingCrop;
    private bool _spaceDown;

    private TextBox? _textBox;
    private TextAnnotation? _textModel;
    private bool _textIsNew;
    private bool _committingText;

    public EditorController(PixelBuffer image, AnnotationCanvas canvas, Canvas overlay, AppServices? services, AnnotationDocument? initial = null)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        _canvas = canvas;
        _overlay = overlay;
        _services = services;
        _memory = new ToolMemory(services);
        Document = new AnnotationDocument(image.Size);
        // Saved annotations (a guide step) start the document; they are not an undoable edit.
        if (initial != null)
        {
            foreach (var a in initial.Items) Document.Insert(int.MaxValue, a.Clone());
            if (initial.IsCropped) Document.SetCrop(initial.Crop);
        }
        Stack = new CommandStack(Document);
        _effects = new EffectCache(image, canvas.Dispatcher);
        _canvas.Load(image, Document, _effects);
        _pendingCrop = Document.Crop;
        Stack.Changed += (_, _) => RaiseStateChanged();
        Document.Changed += (_, _) =>
        {
            if (SelectedId != 0 && Document.Find(SelectedId) == null) Select(0);
        };
        _canvas.MouseDown += OnMouseDown;
        _canvas.MouseMove += OnMouseMove;
        _canvas.MouseUp += OnMouseUp;
        _canvas.LostMouseCapture += (_, _) => { if (_mode != Mode.None && _mode != Mode.Panning) CancelInteraction(); _mode = Mode.None; };
        _canvas.MouseWheel += OnMouseWheel;
        Tool = ApplyStartChoice(EditorStartup.Resolve(services?.Settings.Editor));
    }

    /// <summary>The tool and style the editor opens with (Settings, Editor). The start colour and
    /// size apply to this editor only; the tool's remembered style is changed only when the user
    /// picks a colour or size in the strip.</summary>
    private EditorTool ApplyStartChoice(EditorStartChoice start)
    {
        if (!TryParseTool(start.ToolKey, out var tool)) tool = EditorTool.Arrow;
        var info = ToolInfo.For(tool);
        if ((start.Color != null && info.UsesColor) || (start.Size != null && info.UsesSize))
        {
            var style = _memory.Get(info);
            if (start.Color is uint color && info.UsesColor) style.Color = color;
            if (start.Size is int size && info.UsesSize) style.Size = AnnotationMetrics.ClampSize(size);
            _memory.SetForSession(info, style);
        }
        return tool;
    }

    /// <summary>Switches to style preset 1..3 from settings: its tool, and its colour and size for
    /// this editor only (like the start style). Any selection is cleared first, so a preset never
    /// recolours an existing annotation. Returns false when there is no such preset.</summary>
    public bool ApplyPreset(int number)
    {
        var preset = EditorStartup.Preset(_services?.Settings.Editor, number);
        // While cropping, a preset would apply the pending crop by switching tools; Esc or Enter
        // finishes the crop first.
        if (preset == null || IsCropping) return false;
        CommitText();
        Select(0);
        var tool = ApplyStartChoice(EditorStartup.ResolvePreset(preset));
        SetTool(tool);
        return true;
    }

    /// <summary>The strip shows a colour: the tool uses one, and a redaction only in solid mode.</summary>
    private bool StripShowsColor
    {
        get
        {
            var tool = StripTool;
            if (!tool.UsesColor) return false;
            if (tool.Tool != EditorTool.Redact) return true;
            var mode = Selected is RedactAnnotation r ? r.Mode : RedactMode;
            return mode == RedactMode.Solid;
        }
    }

    /// <summary>Solid redactions already in the document, as whole-pixel boxes (for "Hide sensitive
    /// text", which skips words that are already covered).</summary>
    public IReadOnlyList<RectI> RedactedAreas() => Document.Items.OfType<RedactAnnotation>().Where(r => r.Mode == RedactMode.Solid)
        .Select(r => RectI.FromLTRB((int)Math.Floor(r.Rect.X), (int)Math.Floor(r.Rect.Y),
            (int)Math.Ceiling(r.Rect.X + r.Rect.Width), (int)Math.Ceiling(r.Rect.Y + r.Rect.Height)))
        .ToList();

    /// <summary>Adds a solid black redaction over each area as one undoable step; returns how many.</summary>
    public int HideAreas(IReadOnlyList<RectI> areas)
    {
        if (areas == null || areas.Count == 0) return 0;
        CommitText();
        CancelInteraction();
        var adds = areas.Select(a => (IDocumentCommand)new AddCommand(new RedactAnnotation
        {
            Rect = new RectD(a.X, a.Y, a.Width, a.Height),
            Mode = RedactMode.Solid,
            Color = 0xFF000000u,
        }));
        Stack.Execute(new CompositeCommand("Hide sensitive text", adds));
        return areas.Count;
    }

    /// <summary>1..9 for the number keys above the letters and on the number pad, else 0.</summary>
    private static int NumberKey(Key key)
    {
        if (key >= Key.D1 && key <= Key.D9) return key - Key.D0;
        if (key >= Key.NumPad1 && key <= Key.NumPad9) return key - Key.NumPad0;
        return 0;
    }

    internal static bool TryParseTool(string? key, out EditorTool tool)
    {
        tool = EditorTool.Arrow;
        if (!EditorStartup.IsStartable(key)) return false;
        foreach (var info in ToolInfo.All)
        {
            if (!string.Equals(info.MemoryKey, key!.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
            tool = info.Tool;
            return true;
        }
        return false;
    }

    public PixelBuffer Image { get; }
    public AnnotationDocument Document { get; }
    public CommandStack Stack { get; }
    public EditorTool Tool { get; private set; }
    public ToolInfo ToolInfo => ToolInfo.For(Tool);
    public int SelectedId { get; private set; }
    public Annotation? Selected => SelectedId == 0 ? null : Document.Find(SelectedId);
    public bool IsEditingText => _textBox != null;
    public TextBox? TextEditor => _textBox;
    public bool IsCropping => Tool == EditorTool.Crop;
    public RectI PendingCrop => _pendingCrop;
    public bool Shadow => _memory.Shadow;
    public RedactMode RedactMode => _memory.RedactMode;

    /// <summary>Tool, selection, style or undo state changed: refresh the toolbar and strip.</summary>
    public event EventHandler? StateChanged;

    /// <summary>The style the properties strip shows: the selection's, else the tool's.</summary>
    public ToolStyle DisplayStyle => Selected is Annotation a ? ToolStyle.Of(a) : _memory.Get(ToolInfo);

    /// <summary>The tool whose properties the strip shows.</summary>
    public ToolInfo StripTool => Selected is Annotation a ? ToolInfo.ForKind(a.Kind) ?? ToolInfo : ToolInfo;

    public void Release()
    {
        RemoveTextBox();
        _effects.Dispose();
        _canvas.Release();
    }

    // ------------------------------------------------------------------ tools and selection

    /// <summary>Switches tool. <paramref name="remember"/> false is for the editor's own switch
    /// to Select after a crop, which is not a tool the user picked.</summary>
    public void SetTool(EditorTool tool, bool remember = true)
    {
        CommitText();
        CancelInteraction();
        if (Tool == EditorTool.Crop && tool != EditorTool.Crop) ApplyCrop(switchTool: false);
        Tool = tool;
        if (remember) _memory.LastTool = ToolInfo.For(tool).MemoryKey;
        if (tool == EditorTool.Crop)
        {
            Select(0);
            _pendingCrop = Document.Crop;
            _canvas.CropPreview = _pendingCrop;
        }
        else
        {
            _canvas.CropPreview = null;
        }
        UpdateCursor(null);
        RaiseStateChanged();
    }

    public void Select(int id)
    {
        if (SelectedId == id) return;
        SelectedId = id;
        _canvas.SelectedId = id;
        RaiseStateChanged();
    }

    /// <summary>Adds an annotation as one undoable step (text is measured first) and selects it.</summary>
    public void Add(Annotation a)
    {
        if (a is TextAnnotation t) Measure(t);
        Stack.Execute(new AddCommand(a));
        Select(a.Id);
    }

    public void Undo()
    {
        CommitText();
        CancelInteraction();
        Stack.Undo();
        SyncCropPreview();
    }

    public void Redo()
    {
        CommitText();
        CancelInteraction();
        Stack.Redo();
        SyncCropPreview();
    }

    public void DeleteSelected()
    {
        if (Selected == null) return;
        Stack.Execute(new RemoveCommand(SelectedId));
        Select(0);
    }

    public void DuplicateSelected()
    {
        if (Selected is not Annotation a) return;
        var copy = a.CloneAsNew();
        copy.Translate(16, 16);
        Add(copy);
    }

    public void Nudge(int dx, int dy)
    {
        if (Selected is not Annotation a) return;
        var moved = a.Clone();
        moved.Translate(dx, dy);
        Stack.Execute(new ModifyCommand(a, moved, "Move"));
        _canvas.EnsureVisible(moved.RenderBounds);
    }

    // ------------------------------------------------------------------ properties strip

    public void SetColor(uint argb) => ChangeStyle(s => s.Color = argb | 0xFF000000u);

    public void SetSize(int size) => ChangeStyle(s => s.Size = AnnotationMetrics.ClampSize(size));

    public void SetFontSize(double size) => ChangeStyle(s => s.FontSize = AnnotationMetrics.ClampFontSize(size));

    public void SetFilled(bool filled) => ChangeStyle(s => s.Filled = filled);

    public void SetShadow(bool shadow)
    {
        _memory.Shadow = shadow;
        if (Selected is Annotation a && ToolInfo.ForKind(a.Kind)?.UsesShadow == true && a.Shadow != shadow)
        {
            var changed = a.Clone();
            changed.Shadow = shadow;
            Stack.Execute(new ModifyCommand(a, changed, "Change shadow"));
        }
        RaiseStateChanged();
    }

    public void SetRedactMode(RedactMode mode)
    {
        _memory.RedactMode = mode;
        if (Selected is RedactAnnotation r && r.Mode != mode)
        {
            var changed = (RedactAnnotation)r.Clone();
            changed.Mode = mode;
            Stack.Execute(new ModifyCommand(r, changed, "Change redaction"));
        }
        RaiseStateChanged();
    }

    private void ChangeStyle(Action<ToolStyle> change)
    {
        CommitText();
        _memory.Change(StripTool, change);
        if (Selected is Annotation a)
        {
            var style = ToolStyle.Of(a);
            change(style);
            if (style.SameAs(ToolStyle.Of(a)))
            {
                RaiseStateChanged();
                return;
            }
            var changed = a.Clone();
            Apply(changed, style);
            Stack.Execute(new ModifyCommand(a, changed, "Change style"));
        }
        RaiseStateChanged();
    }

    private void Apply(Annotation a, ToolStyle style)
    {
        a.Color = style.Color;
        a.Size = style.Size;
        switch (a)
        {
            case RectangleAnnotation r: r.Filled = style.Filled; break;
            case EllipseAnnotation e: e.Filled = style.Filled; break;
            case TextAnnotation t:
                t.Filled = style.Filled;
                t.FontSize = style.FontSize;
                Measure(t);
                break;
        }
    }

    private Annotation? Create(EditorTool tool, PointD p)
    {
        var info = ToolInfo.For(tool);
        Annotation? a = tool switch
        {
            EditorTool.Arrow => new ArrowAnnotation { Start = p, End = p },
            EditorTool.Line => new LineAnnotation { Start = p, End = p },
            EditorTool.Rectangle => new RectangleAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) },
            EditorTool.Ellipse => new EllipseAnnotation { Rect = new RectD(p.X, p.Y, 0, 0) },
            EditorTool.Highlight => new HighlightAnnotation { Rect = new RectD(Math.Round(p.X), Math.Round(p.Y), 0, 0) },
            EditorTool.Redact => new RedactAnnotation { Rect = new RectD(Math.Round(p.X), Math.Round(p.Y), 0, 0), Mode = _memory.RedactMode },
            EditorTool.Step => new StepAnnotation { Center = p, Number = Document.NextStepNumber },
            EditorTool.Pen => new PenAnnotation(),
            EditorTool.Text => new TextAnnotation(),
            _ => null,
        };
        if (a == null) return null;
        Apply(a, _memory.Get(info));
        a.Shadow = info.UsesShadow && _memory.Shadow;
        if (a is PenAnnotation pen) pen.AddPoint(p);
        return a;
    }

    // ------------------------------------------------------------------ mouse

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        bool hadTextBox = _textBox != null;
        CommitText();
        _canvas.Focus();
        var pos = e.GetPosition(_canvas);
        // Middle-drag (or Space + left-drag) pans. Only from idle, so a middle click during a
        // drag cannot strand the shape being drawn.
        if (_mode == Mode.None && (e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && _spaceDown)))
        {
            _panButton = e.ChangedButton;
            BeginCapture(Mode.Panning, pos);
            e.Handled = true;
            return;
        }
        if (e.ChangedButton != MouseButton.Left || _mode != Mode.None) return;
        e.Handled = true;
        var p = _canvas.ElementToImage(pos);
        _downImage = p;
        _downElement = pos;
        _moved = false;
        double tol = 4 * _canvas.ImageUnitsPerElementUnit;

        if (Tool == EditorTool.Crop)
        {
            _cropAtDown = _pendingCrop;
            _handle = Handles.HitTest(Handles.ForRect(RectD.FromRectI(_pendingCrop)), p, _canvas.HandleRadiusImage);
            if (_handle != HandleKind.None) BeginCapture(Mode.CropResize, pos);
            else if (_pendingCrop.Contains((int)Math.Floor(p.X), (int)Math.Floor(p.Y))) BeginCapture(Mode.CropMove, pos);
            else BeginCapture(Mode.CropNew, pos);
            return;
        }

        if (e.ClickCount == 2 && Document.HitTest(p, tol) is TextAnnotation dbl)
        {
            BeginEditText(dbl);
            return;
        }

        var selected = Selected;
        if (selected != null)
        {
            var h = Handles.HitTest(selected, p, _canvas.HandleRadiusImage);
            if (h != HandleKind.None)
            {
                _original = selected;
                _handle = h;
                BeginCapture(Mode.Resizing, pos);
                return;
            }
        }

        if (Tool == EditorTool.Select)
        {
            var hit = Document.HitTest(p, tol);
            Select(hit?.Id ?? 0);
            if (hit != null)
            {
                _original = hit;
                BeginCapture(Mode.Moving, pos);
            }
            return;
        }

        if (selected != null && selected.HitTest(p, tol))
        {
            _original = selected;
            BeginCapture(Mode.Moving, pos);
            return;
        }

        if (Tool == EditorTool.Text)
        {
            // A click that only closed the previous text box should not open a new one.
            if (Document.HitTest(p, tol) is TextAnnotation hitText) BeginEditText(hitText);
            else if (!hadTextBox) BeginNewText(p);
            return;
        }

        _working = Create(Tool, p);
        if (_working == null) return;
        Select(0);
        BeginCapture(Mode.Drawing, pos);
        _canvas.Preview = _working;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(_canvas);
        if (_mode == Mode.Panning)
        {
            double dpi = _canvas.DpiScale;
            _canvas.PanBy(new Vector((pos.X - _lastElement.X) * dpi, (pos.Y - _lastElement.Y) * dpi));
            _lastElement = pos;
            return;
        }
        var p = _canvas.ElementToImage(pos);
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (!_moved && (pos - _downElement).Length >= DragThreshold) _moved = true;
        switch (_mode)
        {
            case Mode.None:
                UpdateCursor(p);
                return;
            case Mode.Drawing:
                UpdateDrawing(_working!, p, shift);
                _canvas.Preview = _working;
                return;
            case Mode.Moving:
                if (!_moved) return;
                _working = _original!.Clone();
                _working.Translate(Math.Round(p.X - _downImage.X), Math.Round(p.Y - _downImage.Y));
                _canvas.Preview = _working;
                return;
            case Mode.Resizing:
                _working = _original!.Clone();
                var target = p;
                if (shift && _working is LineAnnotation l)
                    target = SnapAngle(_handle == HandleKind.Start ? l.End : l.Start, p);
                if (_working is BoxAnnotation { Kind: AnnotationKind.Redact or AnnotationKind.Highlight })
                    target = new PointD(Math.Round(target.X), Math.Round(target.Y));
                Handles.Drag(_working, _handle, target);
                _canvas.Preview = _working;
                return;
            case Mode.CropResize:
                SetPendingCrop(Handles.DragCrop(_cropAtDown, _handle, p, Document.ImageSize));
                return;
            case Mode.CropMove:
                {
                    int dx = (int)Math.Round(p.X - _downImage.X), dy = (int)Math.Round(p.Y - _downImage.Y);
                    var size = Document.ImageSize;
                    dx = Math.Max(-_cropAtDown.X, Math.Min(size.Width - _cropAtDown.Right, dx));
                    dy = Math.Max(-_cropAtDown.Y, Math.Min(size.Height - _cropAtDown.Bottom, dy));
                    SetPendingCrop(_cropAtDown.Offset(dx, dy));
                    return;
                }
            case Mode.CropNew:
                if (!_moved) return;
                var r = RectD.FromPoints(_downImage, p).ToRoundedRectI().Intersect(Document.ImageBounds);
                if (!r.IsEmpty) SetPendingCrop(r);
                return;
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode == Mode.None) return;
        if (_mode == Mode.Panning && e.ChangedButton != _panButton) return;
        var mode = _mode;
        _mode = Mode.None;
        _canvas.ReleaseMouseCapture();
        e.Handled = true;
        switch (mode)
        {
            case Mode.Drawing:
                var created = _working!;
                _working = null;
                _canvas.Preview = null;
                if (IsBigEnough(created)) Add(created);
                break;
            case Mode.Moving:
            case Mode.Resizing:
                var before = _original!;
                var after = _working;
                _working = null;
                _original = null;
                _canvas.Preview = null;
                if (after != null && (mode == Mode.Resizing || _moved))
                {
                    if (after is TextAnnotation t) Measure(t);
                    Stack.Execute(new ModifyCommand(before, after, mode == Mode.Moving ? "Move" : "Resize"));
                }
                break;
        }
        UpdateCursor(_canvas.ElementToImage(e.GetPosition(_canvas)));
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var pos = e.GetPosition(_canvas);
        var mods = Keyboard.Modifiers;
        if ((mods & ModifierKeys.Control) != 0)
        {
            CommitText();
            _canvas.ZoomStep(Math.Sign(e.Delta), pos);
            return;
        }
        double step = e.Delta / 120.0 * 48 * _canvas.DpiScale;
        if ((mods & ModifierKeys.Shift) != 0) _canvas.PanBy(new Vector(step, 0));
        else _canvas.PanBy(new Vector(0, step));
        RepositionTextBox();
    }

    private void BeginCapture(Mode mode, Point pos)
    {
        _mode = mode;
        _lastElement = pos;
        _canvas.CaptureMouse();
        if (mode == Mode.Panning) _canvas.Cursor = Cursors.ScrollAll;
    }

    private void CancelInteraction()
    {
        if (_mode == Mode.None) return;
        var mode = _mode;
        _mode = Mode.None;
        _working = null;
        _original = null;
        _canvas.Preview = null;
        if (mode is Mode.CropMove or Mode.CropNew or Mode.CropResize) SetPendingCrop(_cropAtDown);
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
    }

    private void UpdateDrawing(Annotation a, PointD p, bool shift)
    {
        switch (a)
        {
            case LineAnnotation line:
                line.End = shift ? SnapAngle(line.Start, p) : p;
                break;
            case BoxAnnotation box:
                var end = shift ? Square(_downImage, p) : p;
                var start = _downImage;
                if (box is RedactAnnotation || box is HighlightAnnotation)
                {
                    start = new PointD(Math.Round(start.X), Math.Round(start.Y));
                    end = new PointD(Math.Round(end.X), Math.Round(end.Y));
                }
                box.Rect = RectD.FromPoints(start, end);
                break;
            case PenAnnotation pen:
                pen.AddPointIfMoved(p, 0.75 * _canvas.ImageUnitsPerElementUnit);
                break;
            case StepAnnotation step:
                step.Center = p;
                break;
        }
    }

    private bool IsBigEnough(Annotation a)
    {
        double min = MinShapeSize * _canvas.ImageUnitsPerElementUnit;
        return a switch
        {
            LineAnnotation l => l.Length >= min,
            BoxAnnotation b => b.Rect.Width >= Math.Max(1, min) && b.Rect.Height >= Math.Max(1, min),
            _ => true,
        };
    }

    private static PointD SnapAngle(PointD origin, PointD p)
    {
        var d = p - origin;
        double len = d.Length;
        double step = Math.PI / 12;
        double angle = Math.Round(Math.Atan2(d.Y, d.X) / step) * step;
        return new PointD(origin.X + len * Math.Cos(angle), origin.Y + len * Math.Sin(angle));
    }

    private static PointD Square(PointD origin, PointD p)
    {
        double size = Math.Max(Math.Abs(p.X - origin.X), Math.Abs(p.Y - origin.Y));
        return new PointD(origin.X + Math.Sign(p.X - origin.X) * size, origin.Y + Math.Sign(p.Y - origin.Y) * size);
    }

    private void UpdateCursor(PointD? p)
    {
        if (_spaceDown)
        {
            _canvas.Cursor = Cursors.Hand;
            return;
        }
        Cursor cursor = Tool switch
        {
            EditorTool.Select => Cursors.Arrow,
            EditorTool.Text => Cursors.IBeam,
            _ => Cursors.Cross,
        };
        if (p is PointD point)
        {
            double tol = 4 * _canvas.ImageUnitsPerElementUnit;
            if (Tool == EditorTool.Crop)
            {
                var h = Handles.HitTest(Handles.ForRect(RectD.FromRectI(_pendingCrop)), point, _canvas.HandleRadiusImage);
                if (h != HandleKind.None) cursor = CursorFor(h);
                else if (_pendingCrop.Contains((int)Math.Floor(point.X), (int)Math.Floor(point.Y))) cursor = Cursors.SizeAll;
            }
            else
            {
                var sel = Selected;
                var h = sel == null ? HandleKind.None : Handles.HitTest(sel, point, _canvas.HandleRadiusImage);
                if (h != HandleKind.None) cursor = CursorFor(h);
                else if (sel != null && sel.HitTest(point, tol)) cursor = Cursors.SizeAll;
                else if (Tool == EditorTool.Select && Document.HitTest(point, tol) != null) cursor = Cursors.SizeAll;
            }
        }
        _canvas.Cursor = cursor;
    }

    private static Cursor CursorFor(HandleKind h) => h switch
    {
        HandleKind.TopLeft or HandleKind.BottomRight => Cursors.SizeNWSE,
        HandleKind.TopRight or HandleKind.BottomLeft => Cursors.SizeNESW,
        HandleKind.Top or HandleKind.Bottom => Cursors.SizeNS,
        HandleKind.Left or HandleKind.Right => Cursors.SizeWE,
        _ => Cursors.SizeAll,
    };

    // ------------------------------------------------------------------ keyboard

    /// <summary>Editor keys. The window calls this only when no text box has focus. Returns true
    /// when the key was used.</summary>
    public bool HandleKeyDown(Key key, ModifierKeys mods)
    {
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        if (alt) return false;
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z when shift: Redo(); return true;
                case Key.Z: Undo(); return true;
                case Key.Y: Redo(); return true;
                case Key.D: DuplicateSelected(); return true;
                case Key.D0: case Key.NumPad0: _canvas.ZoomToFit(); return true;
                case Key.D1: case Key.NumPad1: _canvas.ZoomTo(1); return true;
                case Key.OemPlus: case Key.Add: _canvas.ZoomStep(+1); return true;
                case Key.OemMinus: case Key.Subtract: _canvas.ZoomStep(-1); return true;
            }
            return false;
        }
        switch (key)
        {
            case Key.Space:
                if (!_spaceDown)
                {
                    _spaceDown = true;
                    UpdateCursor(null);
                }
                return true;
            case Key.Delete:
            case Key.Back:
                DeleteSelected();
                return true;
            case Key.Left: Nudge(shift ? -10 : -1, 0); return Selected != null;
            case Key.Right: Nudge(shift ? 10 : 1, 0); return Selected != null;
            case Key.Up: Nudge(0, shift ? -10 : -1); return Selected != null;
            case Key.Down: Nudge(0, shift ? 10 : 1); return Selected != null;
            case Key.Escape:
                if (_mode != Mode.None)
                {
                    CancelInteraction();
                    return true;
                }
                if (Tool == EditorTool.Crop)
                {
                    _pendingCrop = Document.Crop;
                    SetTool(EditorTool.Select, remember: false);
                    return true;
                }
                return false;
            case Key.Enter:
                if (Tool == EditorTool.Crop)
                {
                    ApplyCrop(switchTool: true);
                    return true;
                }
                return false;
        }
        int number = NumberKey(key);
        if (number > 0)
        {
            // Shift+1..3 pick a style preset; 1..8 pick a colour swatch (like clicking it).
            if (shift) return number <= EditorStartup.PresetCount && ApplyPreset(number);
            if (!StripShowsColor || !EditorStartup.TrySwatchForNumber(number, out uint swatch)) return false;
            SetColor(swatch);
            return true;
        }
        if (shift) return false;
        foreach (var t in ToolInfo.All)
        {
            if (t.Key == key)
            {
                SetTool(t.Tool);
                return true;
            }
        }
        return false;
    }

    public void HandleKeyUp(Key key)
    {
        if (key == Key.Space && _spaceDown)
        {
            _spaceDown = false;
            UpdateCursor(null);
        }
    }

    // ------------------------------------------------------------------ crop

    public void ApplyCrop(bool switchTool)
    {
        if (_pendingCrop != Document.Crop) Stack.Execute(new CropCommand(_pendingCrop));
        if (switchTool) SetTool(EditorTool.Select, remember: false);
    }

    /// <summary>Crops to the rectangle as one undoable step (used by the crop tool and tests).</summary>
    public void Crop(RectI rect)
    {
        CommitText();
        Stack.Execute(new CropCommand(rect));
        SyncCropPreview();
    }

    public void ResetPendingCrop() => SetPendingCrop(Document.ImageBounds);

    private void SetPendingCrop(RectI r)
    {
        _pendingCrop = Document.ClampCrop(r);
        if (Tool == EditorTool.Crop) _canvas.CropPreview = _pendingCrop;
        RaiseStateChanged();
    }

    private void SyncCropPreview()
    {
        _pendingCrop = Document.Crop;
        if (Tool == EditorTool.Crop) _canvas.CropPreview = _pendingCrop;
    }

    // ------------------------------------------------------------------ text

    public void BeginNewText(PointD at)
    {
        var t = (TextAnnotation)Create(EditorTool.Text, at)!;
        var pad = AnnotationRenderer.TextPadding(t.FontSize, t.Filled);
        t.Position = new PointD(Math.Round(at.X - pad.X), Math.Round(at.Y - pad.Y - t.FontSize * 0.67));
        Measure(t);
        ShowTextBox(t, isNew: true);
    }

    public void BeginEditText(TextAnnotation t)
    {
        CommitText();
        Select(t.Id);
        _canvas.HiddenId = t.Id;
        ShowTextBox((TextAnnotation)t.Clone(), isNew: false);
    }

    /// <summary>Ends text editing: adds, changes or (when emptied) deletes the label.</summary>
    public void CommitText()
    {
        if (_textBox == null || _committingText) return;
        _committingText = true;
        try
        {
            var model = _textModel!;
            string text = AnnotationRenderer.NormalizeText(_textBox.Text).TrimEnd('\n');
            bool isNew = _textIsNew;
            RemoveTextBox();
            _canvas.HiddenId = 0;
            if (isNew)
            {
                if (text.Trim().Length == 0) return;
                model.Text = text;
                Add(model);
                return;
            }
            var current = Document.Find(model.Id) as TextAnnotation;
            if (current == null) return;
            if (text.Trim().Length == 0)
            {
                Stack.Execute(new RemoveCommand(current.Id));
                Select(0);
            }
            else if (text != current.Text)
            {
                var changed = (TextAnnotation)current.Clone();
                changed.Text = text;
                Measure(changed);
                Stack.Execute(new ModifyCommand(current, changed, "Edit text"));
            }
        }
        finally
        {
            _committingText = false;
            RaiseStateChanged();
        }
    }

    private void ShowTextBox(TextAnnotation model, bool isNew)
    {
        _textModel = model;
        _textIsNew = isNew;
        var pad = AnnotationRenderer.TextPadding(model.FontSize, model.Filled);
        uint fg = model.Filled ? AnnotationMetrics.ContrastingColor(model.Color) : model.Color;
        var tb = new TextBox
        {
            Text = model.Text,
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = AnnotationRenderer.TextFontFamily,
            FontWeight = AnnotationRenderer.TextFontWeight,
            FontSize = model.FontSize,
            Foreground = AnnotationRenderer.Brush(fg),
            CaretBrush = AnnotationRenderer.Brush(fg),
            Background = model.Filled ? AnnotationRenderer.Brush(model.Color) : Brushes.Transparent,
            BorderThickness = new Thickness(0),
            // TextBox keeps about 2 px between its edge and the text; take it out of the padding
            // so the typed text sits where the committed label will be drawn.
            Padding = new Thickness(Math.Max(0, pad.X - 2), pad.Y, pad.X, pad.Y),
            MinWidth = model.FontSize,
            MinHeight = 0,
            Height = double.NaN,
            Template = PlainTextBoxTemplate,
            FocusVisualStyle = null,
            SnapsToDevicePixels = false,
            RenderTransformOrigin = new Point(0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(tb, "Annotation text");
        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape || (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0))
            {
                e.Handled = true;
                CommitText();
                _canvas.Focus();
            }
        };
        tb.LostKeyboardFocus += (_, _) => CommitText();
        _textBox = tb;
        _textFrame = new System.Windows.Shapes.Rectangle
        {
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            IsHitTestVisible = false,
            SnapsToDevicePixels = true,
        };
        _textFrame.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AccentBrush");
        _overlay.Children.Add(_textFrame);
        tb.SizeChanged += (_, _) => RepositionTextBox();
        _overlay.Children.Add(tb);
        RepositionTextBox();
        tb.CaretIndex = tb.Text.Length;
        tb.Focus();
        // A box added this instant may not be focusable until it is loaded; try again then.
        tb.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_textBox == tb && !tb.IsKeyboardFocusWithin) Keyboard.Focus(tb);
        }));
        RaiseStateChanged();
    }

    /// <summary>Keeps the text box over its label after zoom or scroll.</summary>
    public void RepositionTextBox()
    {
        if (_textBox == null || _textModel == null) return;
        var origin = _canvas.ImageToElement(_textModel.Position);
        Canvas.SetLeft(_textBox, origin.X);
        Canvas.SetTop(_textBox, origin.Y);
        double s = _canvas.ElementScale;
        _textBox.RenderTransform = new ScaleTransform(s, s);
        if (_textFrame != null)
        {
            // A dashed frame like Paint's text box, so an empty or white label can be found.
            Canvas.SetLeft(_textFrame, Math.Round(origin.X) - 2.5);
            Canvas.SetTop(_textFrame, Math.Round(origin.Y) - 2.5);
            _textFrame.Width = Math.Max(8, Math.Ceiling(_textBox.ActualWidth * s) + 5);
            _textFrame.Height = Math.Max(8, Math.Ceiling(_textBox.ActualHeight * s) + 5);
        }
    }

    /// <summary>True while a pan (middle-drag or Space-drag) is in progress.</summary>
    public bool IsPanning => _mode == Mode.Panning;

    /// <summary>True while a drag (drawing, moving, resizing, cropping or panning) is in progress.</summary>
    public bool IsInteracting => _mode != Mode.None;

    private void RemoveTextBox()
    {
        if (_textFrame != null)
        {
            _overlay.Children.Remove(_textFrame);
            _textFrame = null;
        }
        if (_textBox == null) return;
        var tb = _textBox;
        _textBox = null;
        _overlay.Children.Remove(tb);
    }

    private static void Measure(TextAnnotation t) =>
        t.Measured = AnnotationRenderer.MeasureText(AnnotationRenderer.NormalizeText(t.Text), t.FontSize, t.Filled);

    private static ControlTemplate? _plainTextBoxTemplate;

    // A bare template: no border, focus line or minimum height, just the text host.
    private static ControlTemplate PlainTextBoxTemplate
    {
        get
        {
            if (_plainTextBoxTemplate != null) return _plainTextBoxTemplate;
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
            host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            host.SetValue(UIElement.FocusableProperty, false);
            host.SetValue(Control.TemplateProperty, PlainScrollViewerTemplate());
            border.AppendChild(host);
            var template = new ControlTemplate(typeof(TextBox)) { VisualTree = border };
            template.Seal();
            _plainTextBoxTemplate = template;
            return template;
        }
    }

    private static ControlTemplate PlainScrollViewerTemplate()
    {
        var presenter = new FrameworkElementFactory(typeof(ScrollContentPresenter)) { Name = "PART_ScrollContentPresenter" };
        presenter.SetValue(ScrollContentPresenter.CanContentScrollProperty, new TemplateBindingExtension(ScrollViewer.CanContentScrollProperty));
        var template = new ControlTemplate(typeof(ScrollViewer)) { VisualTree = presenter };
        template.Seal();
        return template;
    }

    private void RaiseStateChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    // ------------------------------------------------------------------ export

    /// <summary>The flattened, cropped image exactly as shown (any open text box is committed first).</summary>
    public PixelBuffer Export()
    {
        CommitText();
        CancelInteraction();
        return _canvas.Export();
    }

    /// <summary>Called by the window when the view changed (zoom, pan, DPI).</summary>
    public void OnViewChanged() => RepositionTextBox();
}
