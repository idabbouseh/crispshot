using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CrispShot.Core.Annotations;
using CrispShot.Core.Guides;
using CrispShot.Core.Settings;
using CrispShot.Features.Editor;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// The Guide view in the main window's right pane (flows 4 to 7): a header with the title, the
/// How-to / Test evidence switch, the sensitive data check, Export, Save and Close guide; the
/// numbered steps on the left (drag to reorder, context menu); the selected step's title,
/// description, evidence fields and image in the embedded editor on the right. Only the selected
/// step's image is decoded. Guide edits go through the guide's undo stack; markup through the
/// editor's own.
/// </summary>
internal sealed class GuideView : UserControl
{
    public const double ListWidth = 236, ThumbWidth = 196;
    private static readonly TimeSpan CommitDelay = TimeSpan.FromMilliseconds(700);

    private readonly AppServices _services;
    private readonly GuideHost _host;
    private readonly TextBox _title = new TextBox { FontSize = 20, FontWeight = FontWeights.SemiBold, MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly RadioButton _howTo, _evidence;
    private readonly TextBlock _status;
    private readonly Button _undo, _redo, _check, _save, _export, _close;
    private readonly Grid _guideFields = new Grid { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _tester = Field("Tester"), _environment = Field("Environment"), _testCase = Field("Test case");
    private readonly ListBox _list = new ListBox();
    private readonly Grid _detail = new Grid();
    private readonly RunsTextBox _stepTitle = RunsTextBox.Create("Step title");
    private readonly TextBox _description = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 84, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
    private readonly Grid _evidencePanel = new Grid { Margin = new Thickness(0, 0, 0, 12) };
    private readonly TextBox _expected = Field("Expected result", multiline: true), _actual = Field("Actual result", multiline: true), _comment = Field("Comment");
    private readonly ComboBox _statusBox = new ComboBox { MinWidth = 140 };
    private readonly TextBlock _stepLabel;
    private readonly EditorView _editor;
    private readonly Border _editorFrame;
    private readonly TextBlock _noteHint;
    private readonly SensitivePanel _panel;
    private readonly DispatcherTimer _commitTimer = new DispatcherTimer { Interval = CommitDelay };
    private readonly Dictionary<string, (byte[]? Png, string? Json, BitmapSource Thumb)> _thumbs = new Dictionary<string, (byte[]?, string?, BitmapSource)>(StringComparer.Ordinal);

    private GuideDocument? _doc;
    private string? _selectedId;
    // The step the title, description and evidence boxes were filled from; typing is only ever
    // written back to that step.
    private string? _fieldsStepId;
    private EditorSession? _session;
    private string? _sessionStepId;
    private long _sessionRevision;
    private bool _refreshing;
    private Point _dragStart;
    private string? _dragId;

    public GuideView(AppServices services, GuideHost host)
    {
        _services = services;
        _host = host;
        Focusable = false;
        Ask = (title, message, primary, secondary) => GuideQuestion.Ask(Window.GetWindow(this), title, message, primary, secondary);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content = root;

        // ---- header
        var header = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        var rowA = new Grid();
        rowA.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowA.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowA.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        TextBoxHelper.SetPlaceholder(_title, "Untitled guide");
        AutomationProperties.SetName(_title, "Guide title");
        rowA.Children.Add(_title);
        string group = "guide-mode-" + Guid.NewGuid().ToString("N");
        _howTo = Segment("How-to", group);
        _evidence = Segment("Test evidence", group);
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        modes.Children.Add(_howTo);
        modes.Children.Add(_evidence);
        AutomationProperties.SetName(modes, "Mode");
        var segmented = new Border { Child = modes, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        segmented.SetResourceReference(StyleProperty, "SegmentedPanelStyle");
        Grid.SetColumn(segmented, 1);
        rowA.Children.Add(segmented);
        _close = Ui.Button("Close guide", Glyphs.Close, "SubtleButtonStyle");
        _close.Margin = new Thickness(8, 0, 0, 0);
        _close.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_close, 2);
        rowA.Children.Add(_close);
        header.Children.Add(rowA);

        var rowB = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        rowB.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowB.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowB.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var undoRedo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _undo = IconButton(Glyphs.Undo, "Undo (Ctrl+Z)");
        _redo = IconButton(Glyphs.Redo, "Redo (Ctrl+Y)");
        undoRedo.Children.Add(_undo);
        undoRedo.Children.Add(_redo);
        rowB.Children.Add(undoRedo);
        _status = Ui.Text("", "CaptionSecondaryTextStyle");
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(12, 0, 12, 0);
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(_status, 1);
        rowB.Children.Add(_status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        _check = Ui.Button("Check for sensitive data", Glyphs.Hide);
        _save = Ui.Button("Save", Glyphs.Save);
        _export = Ui.Button("Export", Glyphs.Share, "AccentButtonStyle");
        AutomationProperties.SetHelpText(_export, "Word, PowerPoint, web page, Markdown, or copy for Word or Outlook.");
        foreach (var b in new[] { _check, _save, _export })
        {
            b.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(b);
        }
        Grid.SetColumn(actions, 2);
        rowB.Children.Add(actions);
        header.Children.Add(rowB);

        // Labels beside the boxes, so test evidence leaves the screenshot as much room as it can.
        InlineFields(_guideFields, new[] { ("Tester", (FrameworkElement)_tester), ("Environment", _environment), ("Test case", _testCase) });
        header.Children.Add(_guideFields);

        var headerFrame = new Border { Child = header, BorderThickness = new Thickness(0, 0, 0, 1) };
        headerFrame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        root.Children.Add(headerFrame);

        // ---- body: steps | detail (or the sensitive data panel)
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWidth) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        _list.SetResourceReference(StyleProperty, "ListBoxStyle");
        _list.BorderThickness = new Thickness(0);
        _list.Background = Brushes.Transparent;
        _list.Padding = new Thickness(8);
        _list.AllowDrop = true;
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_list, false);
        AutomationProperties.SetName(_list, "Steps");
        AutomationProperties.SetHelpText(_list, "Alt+Up and Alt+Down move the selected step. Delete removes it. The context menu inserts notes.");
        var listFrame = new Border { Child = _list, BorderThickness = new Thickness(0, 0, 1, 0) };
        listFrame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        listFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
        body.Children.Add(listFrame);

        _detail.Margin = new Thickness(16, 12, 16, 12);
        _detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });  // step n
        _detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });  // title
        _detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });  // description
        _detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });  // evidence
        _detail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });  // image
        Grid.SetColumn(_detail, 1);
        body.Children.Add(_detail);
        _stepLabel = Ui.Text("", "CaptionSecondaryTextStyle");
        _stepLabel.Margin = new Thickness(0, 0, 0, 4);
        _detail.Children.Add(_stepLabel);
        Grid.SetRow(_stepTitle, 1);
        _stepTitle.Margin = new Thickness(0, 0, 0, 8);
        _detail.Children.Add(_stepTitle);
        TextBoxHelper.SetPlaceholder(_description, "Description (optional)");
        AutomationProperties.SetName(_description, "Step description");
        _description.Margin = new Thickness(0, 0, 0, 12);
        Grid.SetRow(_description, 2);
        _detail.Children.Add(_description);

        foreach (StepStatus st in Enum.GetValues(typeof(StepStatus))) _statusBox.Items.Add(new ComboBoxItem { Content = EvidenceSummary.Label(st), Tag = st });
        AutomationProperties.SetName(_statusBox, "Status");
        _statusBox.HorizontalAlignment = HorizontalAlignment.Left;
        InlineFields(_evidencePanel, new[] { ("Expected", (FrameworkElement)_expected), ("Actual", _actual) });
        InlineFields(_evidencePanel, new[] { ("Status", (FrameworkElement)_statusBox), ("Comment", _comment) }, row: 1);
        Grid.SetRow(_evidencePanel, 3);
        _detail.Children.Add(_evidencePanel);

        _editor = new EditorView { Services = services };
        _editor.MinimizeRequested += (_, _) =>
        {
            if (Window.GetWindow(this) is Window w) w.WindowState = WindowState.Minimized;
        };
        _editorFrame = new Border { Child = _editor, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), ClipToBounds = true };
        _editorFrame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        Grid.SetRow(_editorFrame, 4);
        _detail.Children.Add(_editorFrame);
        _noteHint = Ui.Text("A note is a step with text only, for example a hint or a check to make. It is not numbered.", "BodySecondaryTextStyle");
        _noteHint.TextWrapping = TextWrapping.Wrap;
        Grid.SetRow(_noteHint, 4);
        _detail.Children.Add(_noteHint);

        _panel = new SensitivePanel(services, host) { Visibility = Visibility.Collapsed };
        _panel.CloseRequested += (_, _) => ShowPanel(false);
        _panel.Checked += (_, _) => Guard("Showing the guide", Refresh);
        Grid.SetColumn(_panel, 1);
        body.Children.Add(_panel);

        // ---- events
        _title.TextChanged += (_, _) => ScheduleCommit();
        _title.LostKeyboardFocus += (_, _) => CommitAll();
        foreach (var box in new[] { _tester, _environment, _testCase, _description, _expected, _actual, _comment })
        {
            box.TextChanged += (_, _) => ScheduleCommit();
            box.LostKeyboardFocus += (_, _) => CommitAll();
        }
        _stepTitle.MarkupChanged += (_, _) => ScheduleCommit();
        _stepTitle.LostKeyboardFocus += (_, _) => CommitAll();
        _statusBox.SelectionChanged += (_, _) =>
        {
            if (!_refreshing) CommitAll();
        };
        _commitTimer.Tick += (_, _) => CommitAll();
        _howTo.Checked += (_, _) => SetMode(GuideMode.HowTo);
        _evidence.Checked += (_, _) => SetMode(GuideMode.TestEvidence);
        _undo.Click += (_, _) => Guard("Undoing", () => Undo());
        _redo.Click += (_, _) => Guard("Redoing", () => Redo());
        _check.Click += (_, _) => Guard("Checking for sensitive data", () => ShowPanel(true, run: true));
        _save.Click += (_, _) => Guard("Saving the guide", () => _ = _host.SaveAsync());
        _export.Click += (_, _) => Guard("Exporting the guide", OpenExportMenu);
        _close.Click += (_, _) => Guard("Closing the guide", () => AskClose());
        _list.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _list.SelectedItem is ListBoxItem item) Guard("Showing the step", () => Select((string)item.Tag));
        };
        _list.PreviewMouseLeftButtonDown += OnListMouseDown;
        _list.PreviewMouseMove += OnListMouseMove;
        _list.DragOver += OnListDragOver;
        _list.Drop += OnListDrop;
        _list.PreviewKeyDown += OnListKeyDown;
        KeyDown += OnKeyDown;
        _host.StateChanged += OnHostChanged;
        _host.StepsReplaced += OnStepsReplaced;
        Loaded += (_, _) => Bind(_host.Current);
        Unloaded += (_, _) => CommitAll();
    }

    // ------------------------------------------------------------------ test surface

    /// <summary>Answers questions (export without a check, unsaved changes); the self-test swaps it.
    /// Returns 0 for the first answer, 1 for the second, 2 for Cancel.</summary>
    internal Func<string, string, string, string?, int> Ask { get; set; }
    internal Func<GuideExportFormat, string?>? ExportPath { get; set; }
    internal ListBox Steps => _list;
    internal RunsTextBox StepTitle => _stepTitle;
    internal TextBox Description => _description;
    internal TextBox GuideTitle => _title;
    internal TextBox Expected => _expected;
    internal TextBox Actual => _actual;
    internal TextBox Comment => _comment;
    internal ComboBox StatusBox => _statusBox;
    internal TextBox Tester => _tester;
    internal TextBox EnvironmentBox => _environment;
    internal TextBox TestCase => _testCase;
    internal RadioButton EvidenceMode => _evidence;
    internal RadioButton HowToMode => _howTo;
    internal Grid EvidencePanel => _evidencePanel;
    internal Grid GuideFields => _guideFields;
    internal EditorView Editor => _editor;
    internal EditorSession? Session => _session;
    internal string? SelectedId => _selectedId;
    internal SensitivePanel Panel => _panel;
    internal Button ExportButton => _export;
    internal Button CheckButton => _check;

    // ------------------------------------------------------------------ binding

    private void OnHostChanged(object? sender, EventArgs e) => Guard("Showing the guide", () => Bind(_host.Current));

    private void Bind(GuideDocument? doc)
    {
        if (ReferenceEquals(doc, _doc))
        {
            Refresh();
            return;
        }
        if (_doc != null)
        {
            CommitAll();
            _doc.Changed -= OnDocChanged;
            CloseSession();
        }
        _doc = doc;
        _selectedId = null;
        _thumbs.Clear();
        ShowPanel(false);
        _panel.Reset();
        if (doc == null)
        {
            if (ReferenceEquals(_host.CommitLive, (Action)CommitLive)) _host.CommitLive = null;
            return;
        }
        _host.CommitLive = CommitLive;
        _host.LiveSession = id => id == _sessionStepId ? _session : null;
        doc.Changed += OnDocChanged;
        Refresh();
        var first = doc.Guide.Steps.FirstOrDefault();
        if (first != null) Select(first.Id);
    }

    /// <summary>Called when the window closes: the selected step's markup goes back into the guide.</summary>
    public void Detach()
    {
        CommitAll();
        CommitLive();
        CloseSession();
        _host.StateChanged -= OnHostChanged;
        _host.StepsReplaced -= OnStepsReplaced;
        if (_doc != null) _doc.Changed -= OnDocChanged;
        if (_host.CommitLive == (Action)CommitLive) _host.CommitLive = null;
        _host.LiveSession = null;
        _doc = null;
    }

    private void OnDocChanged(object? sender, EventArgs e) => Guard("Showing the guide", Refresh);

    private void Refresh()
    {
        var doc = _doc;
        if (doc == null) return;
        _refreshing = true;
        try
        {
            var g = doc.Guide;
            if (!_title.IsKeyboardFocusWithin && _title.Text != g.Title) _title.Text = g.Title;
            _howTo.IsChecked = g.Mode == GuideMode.HowTo;
            _evidence.IsChecked = g.Mode == GuideMode.TestEvidence;
            bool evidence = g.Mode == GuideMode.TestEvidence;
            _guideFields.Visibility = evidence ? Visibility.Visible : Visibility.Collapsed;
            SetText(_tester, g.Tester);
            SetText(_environment, g.Environment);
            SetText(_testCase, g.TestCase);
            _undo.IsEnabled = doc.Stack.CanUndo;
            _redo.IsEnabled = doc.Stack.CanRedo;
            _undo.ToolTip = doc.Stack.UndoName is string u ? "Undo " + u.ToLowerInvariant() + " (Ctrl+Z)" : "Undo (Ctrl+Z)";
            _redo.ToolTip = doc.Stack.RedoName is string r ? "Redo " + r.ToLowerInvariant() + " (Ctrl+Y)" : "Redo (Ctrl+Y)";
            _status.Text = (doc.FilePath == null ? "Not saved yet" : doc.IsDirty ? "Unsaved changes" : "Saved") +
                           " · " + (doc.CheckIsCurrent ? "Checked for sensitive data" : "Not checked for sensitive data");
            BuildList(doc);
            if (_selectedId != null && g.IndexOf(_selectedId) < 0)
            {
                // The selected step was deleted (or undone away): select a neighbour.
                CloseSession();
                _selectedId = null;
            }
            if (_selectedId == null && g.Steps.Count > 0) _selectedId = g.Steps[0].Id;
            SelectListItem();
            ShowStepFields();
        }
        finally
        {
            _refreshing = false;
        }
        if (_selectedId != null && _sessionStepId != _selectedId) Select(_selectedId);
        if (_selectedId == null) ShowStepFields();
    }

    private static void SetText(TextBox box, string text)
    {
        if (!box.IsKeyboardFocusWithin && box.Text != text) box.Text = text;
    }

    private void BuildList(GuideDocument doc)
    {
        bool hadFocus = _list.IsKeyboardFocusWithin;
        _list.Items.Clear();
        foreach (var step in doc.Guide.Steps) _list.Items.Add(StepItem(doc, step));
        if (hadFocus) (_list.SelectedItem as ListBoxItem)?.Focus();
    }

    private void SelectListItem()
    {
        foreach (ListBoxItem item in _list.Items)
        {
            if ((string)item.Tag != _selectedId) continue;
            _list.SelectedItem = item;
            item.BringIntoView();
            return;
        }
        _list.SelectedItem = null;
    }

    private ListBoxItem StepItem(GuideDocument doc, GuideStep step)
    {
        int number = doc.Guide.NumberOf(step);
        var panel = new StackPanel { Margin = new Thickness(4, 6, 4, 6) };
        var top = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        FrameworkElement badge;
        if (step.IsNote)
        {
            var icon = Ui.Icon(Glyphs.Edit, "TextSecondaryBrush");
            icon.Width = 24;
            icon.TextAlignment = TextAlignment.Center;
            badge = icon;
        }
        else
        {
            var n = Ui.Text(number.ToString(System.Globalization.CultureInfo.CurrentCulture), "CaptionTextStyle");
            n.SetResourceReference(TextBlock.ForegroundProperty, "TextOnAccentBrush");
            n.FontWeight = FontWeights.SemiBold;
            n.HorizontalAlignment = HorizontalAlignment.Center;
            n.VerticalAlignment = VerticalAlignment.Center;
            var circle = new Border { Child = n, Width = 22, Height = 22, CornerRadius = new CornerRadius(11) };
            circle.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            badge = circle;
        }
        badge.VerticalAlignment = VerticalAlignment.Top;
        badge.Margin = new Thickness(0, 0, 8, 0);
        top.Children.Add(badge);
        string title = step.Title.Trim().Length > 0 ? step.Title : step.IsNote ? "Note" : "Step " + number;
        var text = RunsText.Block(title, "BodyTextStyle");
        text.TextWrapping = TextWrapping.Wrap;
        text.MaxHeight = 40;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(text, 1);
        top.Children.Add(text);
        panel.Children.Add(top);
        if (!step.IsNote && Thumbnail(doc, step) is BitmapSource thumb)
        {
            var image = new Image { Source = thumb, Stretch = Stretch.Uniform, MaxHeight = 120, HorizontalAlignment = HorizontalAlignment.Left };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var frame = new Border { Child = image, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(30, 0, 0, 0) };
            frame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
            panel.Children.Add(frame);
        }
        if (doc.Guide.Mode == GuideMode.TestEvidence && !step.IsNote)
        {
            var status = Ui.Text(EvidenceSummary.Label(step.Status), "CaptionSecondaryTextStyle");
            status.Margin = new Thickness(30, 4, 0, 0);
            if (step.Status == StepStatus.Pass) status.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            else if (step.Status == StepStatus.Fail) status.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            panel.Children.Add(status);
        }
        var item = new ListBoxItem { Content = panel, Tag = step.Id, Padding = new Thickness(4) };
        item.SetResourceReference(StyleProperty, "ListBoxItemStyle");
        string spoken = (step.IsNote ? "Note" : "Step " + number) + ": " + StepText.Plain(title);
        AutomationProperties.SetName(item, spoken);
        var menu = new ContextMenu();
        string id = step.Id;
        menu.Items.Add(Menu("Insert note above", Glyphs.Up, () => InsertNote(id, below: false)));
        menu.Items.Add(Menu("Insert note below", Glyphs.Down, () => InsertNote(id, below: true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("Delete", Glyphs.Delete, () => DeleteStep(id), "Delete"));
        item.ContextMenu = menu;
        return item;
    }

    private BitmapSource? Thumbnail(GuideDocument doc, GuideStep step)
    {
        byte[]? png = doc.GetPng(step.Id);
        string? json = doc.GetAnnotationsJson(step.Id);
        if (png == null) return null;
        if (_thumbs.TryGetValue(step.Id, out var cached) && ReferenceEquals(cached.Png, png) && (cached.Json == json || cached.Json == null))
            return cached.Thumb;
        try
        {
            // Decoded small: a long guide keeps only these and the PNG bytes in memory.
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.StreamSource = new MemoryStream(png, writable: false);
            bitmap.DecodePixelWidth = (int)ThumbWidth;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            _thumbs[step.Id] = (png, null, bitmap);
            return bitmap;
        }
        catch (Exception ex) when (ex is NotSupportedException || ex is FileFormatException || ex is InvalidOperationException)
        {
            Log.Warn("A guide step's thumbnail could not be decoded.");
            return null;
        }
    }

    private void RememberThumbnail(string stepId, Core.Imaging.PixelBuffer flattened)
    {
        if (_doc?.GetPng(stepId) is not byte[] png) return;
        double scale = Math.Min(1, ThumbWidth / flattened.Width);
        var small = scale < 1 ? Core.Imaging.ImageOps.ScaleBilinear(flattened, Math.Max(1, (int)(flattened.Width * scale)), Math.Max(1, (int)(flattened.Height * scale))) : flattened;
        var source = ImageCodec.ToBitmapSource(small);
        if (source.CanFreeze) source.Freeze();
        _thumbs[stepId] = (png, _doc.GetAnnotationsJson(stepId), source);
    }

    // ------------------------------------------------------------------ selected step

    /// <summary>Shows a step: its fields, and its image (decoded now) in the editor.</summary>
    internal void Select(string stepId)
    {
        var doc = _doc;
        if (doc == null) return;
        CommitAll();
        if (_sessionStepId == stepId && _session != null)
        {
            _selectedId = stepId;
            ShowStepFields();
            return;
        }
        CommitLive();
        CloseSession();
        _selectedId = stepId;
        var step = doc.Guide.Find(stepId);
        if (step != null && !step.IsNote && doc.GetPng(stepId) is byte[] png)
        {
            try
            {
                var image = GuideRendering.Decode(png);
                _session = new EditorSession(image, _services, null, doc.GetAnnotations(stepId));
                _sessionStepId = stepId;
                _sessionRevision = _session.Revision;
                _editor.Attach(_session);
            }
            catch (Exception ex) when (ex is NotSupportedException || ex is FileFormatException || ex is InvalidOperationException || ex is IOException)
            {
                Log.Warn("A guide step's image could not be decoded (" + ex.GetType().Name + ").");
            }
        }
        _refreshing = true;
        try
        {
            SelectListItem();
        }
        finally
        {
            _refreshing = false;
        }
        ShowStepFields();
    }

    private void ShowStepFields()
    {
        var doc = _doc;
        var step = _selectedId != null ? doc?.Guide.Find(_selectedId) : null;
        bool has = step != null;
        _detail.IsEnabled = has;
        bool wasRefreshing = _refreshing;
        _refreshing = true;
        try
        {
            if (step == null || doc == null)
            {
                _fieldsStepId = null;
                _stepLabel.Text = "No steps";
                _evidencePanel.Visibility = Visibility.Collapsed;
                _editorFrame.Visibility = Visibility.Collapsed;
                _noteHint.Visibility = Visibility.Collapsed;
                return;
            }
            bool other = _fieldsStepId != step.Id;
            _fieldsStepId = step.Id;
            if (other) ForceFields(step);
            int n = doc.Guide.NumberOf(step);
            _stepLabel.Text = step.IsNote ? "Note" : "Step " + n + " of " + (doc.Guide.NextNumber - 1) + " · " + EvidenceSummary.FormatTime(step.Time);
            if (!_stepTitle.IsKeyboardFocusWithin) _stepTitle.Markup = step.Title;
            SetText(_description, step.Description);
            bool evidence = doc.Guide.Mode == GuideMode.TestEvidence && !step.IsNote;
            _evidencePanel.Visibility = evidence ? Visibility.Visible : Visibility.Collapsed;
            SetText(_expected, step.Expected);
            SetText(_actual, step.Actual);
            SetText(_comment, step.Comment);
            _statusBox.SelectedIndex = (int)step.Status;
            _editorFrame.Visibility = _session != null && _sessionStepId == step.Id ? Visibility.Visible : Visibility.Collapsed;
            _noteHint.Visibility = step.IsNote ? Visibility.Visible : Visibility.Collapsed;
            _description.MinHeight = step.IsNote ? 120 : 0;
            _description.MaxHeight = step.IsNote ? 240 : 84;
        }
        finally
        {
            _refreshing = wasRefreshing;
        }
    }

    /// <summary>Fills the step boxes even when one has focus (another step was selected).</summary>
    private void ForceFields(GuideStep step)
    {
        _stepTitle.Markup = step.Title;
        _description.Text = step.Description;
        _expected.Text = step.Expected;
        _actual.Text = step.Actual;
        _comment.Text = step.Comment;
    }

    /// <summary>Writes the selected step's markup from the editor into the guide when it changed.</summary>
    internal void CommitLive()
    {
        var session = _session;
        var doc = _doc;
        if (session == null || doc == null || _sessionStepId == null || session.IsDisposed) return;
        session.Controller.CommitText();
        if (session.Revision == _sessionRevision) return;
        _sessionRevision = session.Revision;
        var d = session.Controller.Document;
        string? json = d.Items.Count == 0 && !d.IsCropped ? null : AnnotationSerializer.ToJson(d);
        try
        {
            RememberThumbnail(_sessionStepId, session.Export());
        }
        catch (Exception ex)
        {
            Log.Warn("Updating a step thumbnail failed (" + ex.GetType().Name + ").");
        }
        doc.SetAnnotations(_sessionStepId, json);
    }

    private void CloseSession()
    {
        _editor.Attach(null);
        _session?.Dispose();
        _session = null;
        _sessionStepId = null;
    }

    /// <summary>The selected step's image or markup changed outside the editor: show it again.</summary>
    private void ReloadSelected()
    {
        string? id = _selectedId;
        if (id == null) return;
        CloseSession();
        Select(id);
    }

    private void OnStepsReplaced(IReadOnlyCollection<string> ids)
    {
        foreach (var id in ids) _thumbs.Remove(id);
        if (_sessionStepId != null && ids.Contains(_sessionStepId)) Guard("Showing the step", ReloadSelected);
        else Refresh();
    }

    // ------------------------------------------------------------------ edits

    private void ScheduleCommit()
    {
        if (_refreshing) return;
        _commitTimer.Stop();
        _commitTimer.Start();
    }

    /// <summary>Turns what was typed into guide edits (one undo step per field change).</summary>
    internal void CommitAll()
    {
        _commitTimer.Stop();
        var doc = _doc;
        if (doc == null || _refreshing) return;
        var g = doc.Guide;
        var guideEdits = new List<Action<Guide>>();
        string title = _title.Text.Trim();
        if (title != g.Title) guideEdits.Add(x => x.Title = title);
        if (g.Mode == GuideMode.TestEvidence)
        {
            string tester = _tester.Text, env = _environment.Text, tc = _testCase.Text;
            if (tester != g.Tester) guideEdits.Add(x => x.Tester = tester);
            if (env != g.Environment) guideEdits.Add(x => x.Environment = env);
            if (tc != g.TestCase) guideEdits.Add(x => x.TestCase = tc);
        }
        // Every box is read before anything is executed: an edit refreshes the view, which shows
        // the model's values in the boxes that do not have focus.
        IGuideCommand? guideCommand = guideEdits.Count > 0
            ? new EditGuideCommand(x => guideEdits.ForEach(e => e(x)), guideEdits.Count == 1 && title != g.Title ? "Edit title" : "Edit guide details")
            : null;

        var step = _selectedId != null ? g.Find(_selectedId) : null;
        if (step == null || step.Id != _fieldsStepId)
        {
            if (guideCommand != null) doc.Stack.Execute(guideCommand);
            return;
        }
        string stepTitle = _stepTitle.Markup.Trim(), description = _description.Text;
        var stepEdits = new List<Action<GuideStep>>();
        string name = "Edit step";
        if (stepTitle != step.Title)
        {
            stepEdits.Add(s => s.Title = stepTitle);
            name = "Edit step title";
        }
        if (description != step.Description)
        {
            stepEdits.Add(s => s.Description = description);
            name = stepEdits.Count == 1 ? "Edit description" : "Edit step";
        }
        if (g.Mode == GuideMode.TestEvidence && !step.IsNote)
        {
            string expected = _expected.Text, actual = _actual.Text, comment = _comment.Text;
            var status = _statusBox.SelectedItem is ComboBoxItem { Tag: StepStatus st } ? st : step.Status;
            if (expected != step.Expected) stepEdits.Add(s => s.Expected = expected);
            if (actual != step.Actual) stepEdits.Add(s => s.Actual = actual);
            if (comment != step.Comment) stepEdits.Add(s => s.Comment = comment);
            if (status != step.Status) stepEdits.Add(s => s.Status = status);
            if (stepEdits.Count > 0 && stepTitle == step.Title && description == step.Description) name = "Edit test result";
        }
        if (guideCommand != null) doc.Stack.Execute(guideCommand);
        if (stepEdits.Count > 0) doc.Stack.Execute(new EditStepCommand(step.Id, s => stepEdits.ForEach(e => e(s)), name));
    }

    private void SetMode(GuideMode mode)
    {
        if (_refreshing || _doc == null || _doc.Guide.Mode == mode) return;
        CommitAll();
        _doc.Stack.Execute(new EditGuideCommand(g => g.Mode = mode, mode == GuideMode.TestEvidence ? "Switch to test evidence" : "Switch to how-to"));
    }

    internal bool Undo()
    {
        CommitAll();
        // The boxes show the step as it is after the undo, even the one being typed in.
        _fieldsStepId = null;
        return _doc?.Stack.Undo() == true;
    }

    internal bool Redo()
    {
        CommitAll();
        // The boxes show the step as it is after the redo, even the one being typed in.
        _fieldsStepId = null;
        return _doc?.Stack.Redo() == true;
    }

    internal void DeleteStep(string id)
    {
        var doc = _doc;
        if (doc == null || doc.Guide.IndexOf(id) < 0) return;
        CommitAll();
        int index = doc.Guide.IndexOf(id);
        if (id == _sessionStepId)
        {
            CommitLive();
            CloseSession();
        }
        doc.Stack.Execute(new DeleteStepCommand(id));
        if (doc.Guide.Steps.Count > 0) Select(doc.Guide.Steps[Math.Min(index, doc.Guide.Steps.Count - 1)].Id);
        else
        {
            _selectedId = null;
            Refresh();
        }
    }

    internal void InsertNote(string id, bool below)
    {
        var doc = _doc;
        if (doc == null) return;
        CommitAll();
        int index = doc.Guide.IndexOf(id);
        if (index < 0) return;
        var command = AddStepCommand.InsertNote(below ? index + 1 : index, "Note", "", DateTime.Now);
        doc.Stack.Execute(command);
        Select(command.Step.Id);
        _stepTitle.Focus();
        _stepTitle.SelectAll();
    }

    internal void MoveStep(string id, int newIndex)
    {
        var doc = _doc;
        if (doc == null) return;
        int old = doc.Guide.IndexOf(id);
        newIndex = Math.Max(0, Math.Min(newIndex, doc.Guide.Steps.Count - 1));
        if (old < 0 || old == newIndex) return;
        CommitAll();
        doc.Stack.Execute(new MoveStepCommand(id, newIndex));
        Select(id);
    }

    // ------------------------------------------------------------------ list: keys and drag

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (_selectedId == null || _doc == null) return;
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        int index = _doc.Guide.IndexOf(_selectedId);
        if (mods == ModifierKeys.Alt && (key == Key.Up || key == Key.Down))
        {
            string id = _selectedId;
            Guard("Moving the step", () => MoveStep(id, index + (key == Key.Up ? -1 : 1)));
            (_list.SelectedItem as ListBoxItem)?.Focus();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.None && key == Key.Delete)
        {
            string id = _selectedId;
            Guard("Deleting the step", () => DeleteStep(id));
            (_list.SelectedItem as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(_list);
        _dragId = (ItemsControl.ContainerFromElement(_list, (DependencyObject)e.OriginalSource) as ListBoxItem)?.Tag as string;
    }

    private void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragId == null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(_list);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        string id = _dragId;
        _dragId = null;
        DragDrop.DoDragDrop(_list, new DataObject(typeof(StepDrag), new StepDrag(id)), DragDropEffects.Move);
    }

    private void OnListDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(StepDrag)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnListDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(typeof(StepDrag)) is not StepDrag drag || _doc == null) return;
        e.Handled = true;
        int target = DropIndex(e.GetPosition(_list));
        int old = _doc.Guide.IndexOf(drag.Id);
        if (old < 0) return;
        // Dropping below its own place: the step leaves a gap above the target first.
        if (target > old) target--;
        Guard("Moving the step", () => MoveStep(drag.Id, target));
    }

    /// <summary>The index a step dropped at <paramref name="p"/> goes to (before the item under
    /// the pointer when in its upper half, after it otherwise).</summary>
    private int DropIndex(Point p)
    {
        for (int i = 0; i < _list.Items.Count; i++)
        {
            if (_list.Items[i] is not ListBoxItem item || !item.IsVisible) continue;
            var top = item.TranslatePoint(new Point(0, 0), _list);
            if (p.Y < top.Y + item.ActualHeight / 2) return i;
        }
        return _list.Items.Count;
    }

    private sealed class StepDrag
    {
        public StepDrag(string id) => Id = id;
        public string Id { get; }
    }

    // ------------------------------------------------------------------ keys

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || _doc == null) return;
        var mods = Keyboard.Modifiers;
        bool typing = Keyboard.FocusedElement is TextBoxBase;
        if (mods == ModifierKeys.Control && e.Key == Key.S)
        {
            Guard("Saving the guide", () => _ = _host.SaveAsync());
            e.Handled = true;
            return;
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            Guard("Saving the guide", () => _ = _host.SaveAsync(saveAs: true));
            e.Handled = true;
            return;
        }
        // In a text box the box undoes typing; in the editor the editor undoes markup.
        if (typing || _editor.IsKeyboardFocusWithin) return;
        if (mods == ModifierKeys.Control && e.Key == Key.Z)
        {
            Guard("Undoing", () => Undo());
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.Y)
        {
            Guard("Redoing", () => Redo());
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ check, export, close

    internal void ShowPanel(bool show, bool run = false)
    {
        if (show)
        {
            CommitAll();
            CommitLive();
        }
        _panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _detail.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        _check.IsEnabled = !show;
        if (show)
        {
            _panel.Open();
            if (run) _panel.Run();
        }
    }

    private void OpenExportMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _export, Placement = PlacementMode.Bottom };
        menu.Items.Add(Menu("Word document (.docx)", Glyphs.Document, () => Export(GuideExportFormat.Word)));
        menu.Items.Add(Menu("PowerPoint (.pptx)", Glyphs.Picture, () => Export(GuideExportFormat.PowerPoint)));
        menu.Items.Add(Menu("Web page (.html)", Glyphs.Globe, () => Export(GuideExportFormat.WebPage)));
        menu.Items.Add(Menu("Markdown (.md and images)", Glyphs.Text, () => Export(GuideExportFormat.Markdown)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Menu("Copy for Word or Outlook", Glyphs.Copy, () => Export(GuideExportFormat.Clipboard)));
        menu.IsOpen = true;
    }

    /// <summary>Export, after a warning when the sensitive data check is not current.</summary>
    internal async void Export(GuideExportFormat format)
    {
        try
        {
            var doc = _doc;
            if (doc == null) return;
            CommitAll();
            CommitLive();
            if (!doc.CheckIsCurrent)
            {
                int answer = Ask("Check for sensitive data first?",
                    "The guide changed since it was last checked for sensitive data, or it was never checked. Screenshots can show names, email addresses and numbers you did not mean to share.",
                    "Check now", "Export anyway");
                if (answer == 0)
                {
                    ShowPanel(true, run: true);
                    return;
                }
                if (answer != 1) return;
            }
            string? path = null;
            if (format != GuideExportFormat.Clipboard)
            {
                path = ExportPath != null ? ExportPath(format) : AskExportPath(doc, format);
                if (path == null) return;
            }
            SetBusy(true, format == GuideExportFormat.Clipboard ? "Copying..." : "Exporting...");
            string? written;
            try
            {
                written = await _host.ExportAsync(format, path);
            }
            finally
            {
                SetBusy(false, null);
            }
            if (written == null)
            {
                _services.Toasts.ShowMessage("Copied for Word or Outlook", "Paste the guide into a document or an email.", ToastKind.Success);
                return;
            }
            if (_services.Settings.Guides.OpenAfterExport && ExportPath == null) _host.OpenExported(written);
            else _services.Toasts.ShowMessage("Guide exported", Path.GetFileName(written) + " was saved.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Log.Error("Exporting the guide failed (" + ex.GetType().Name + ").", null);
            _services.Toasts.ShowMessage("Could not export the guide", "The file could not be written. Try another folder or close it in other apps.", ToastKind.Error);
        }
    }

    private string? AskExportPath(GuideDocument doc, GuideExportFormat format)
    {
        string folder = doc.FilePath != null ? Path.GetDirectoryName(doc.FilePath)! : GuideFiles.GuidesFolder(_services);
        string name = Core.Naming.FileNameTemplate.Sanitize(doc.Guide.Title.Trim().Length > 0 ? doc.Guide.Title.Trim() : "Guide");
        string ext = GuideHost.Extension(format);
        string filter = format switch
        {
            GuideExportFormat.Word => "Word document (*.docx)|*.docx",
            GuideExportFormat.PowerPoint => "PowerPoint presentation (*.pptx)|*.pptx",
            GuideExportFormat.WebPage => "Web page (*.html)|*.html",
            _ => "Markdown, in a folder of its own (*.md)|*.md",
        };
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = format == GuideExportFormat.Markdown ? "Export as Markdown (a folder with guide.md and its images)" : "Export guide",
            Filter = filter,
            DefaultExt = ext,
            AddExtension = true,
            FileName = name + ext,
            InitialDirectory = folder,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return null;
        if (format != GuideExportFormat.Markdown) return dialog.FileName;
        // Markdown is a document plus an images folder: they go into a folder of that name.
        string chosen = dialog.FileName;
        return Path.Combine(Path.GetDirectoryName(chosen) ?? folder, Path.GetFileNameWithoutExtension(chosen));
    }

    private void SetBusy(bool busy, string? text)
    {
        foreach (var b in new[] { _export, _save, _check, _close }) b.IsEnabled = !busy;
        if (text != null) _status.Text = text;
        if (!busy) Refresh();
    }

    /// <summary>Close guide: asks to save unsaved changes first. True when it closed.</summary>
    internal bool AskClose()
    {
        var doc = _doc;
        if (doc == null) return true;
        CommitAll();
        CommitLive();
        if (doc.IsDirty)
        {
            int answer = Ask("Save this guide?", doc.FilePath == null
                    ? "The guide has not been saved yet. Save it to keep it; otherwise it is gone when you close it."
                    : "The guide has changes that are not saved.", "Save", "Don't save");
            if (answer == 2) return false;
            if (answer == 0)
            {
                _ = SaveThenClose();
                return false;
            }
        }
        _host.Close();
        return true;
    }

    private async System.Threading.Tasks.Task SaveThenClose()
    {
        if (await _host.SaveAsync()) _host.Close();
    }

    // ------------------------------------------------------------------ helpers

    private void Guard(string what, Action action) => _services.Guard(what, action);

    private MenuItem Menu(string header, string glyph, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = header, Icon = glyph };
        if (gesture != null) item.InputGestureText = gesture;
        item.Click += (_, _) => Guard(header, action);
        return item;
    }

    private static RadioButton Segment(string text, string group)
    {
        var r = new RadioButton { Content = text, GroupName = group };
        r.SetResourceReference(StyleProperty, "SegmentedRadioButtonStyle");
        AutomationProperties.SetName(r, text);
        return r;
    }

    private static Button IconButton(string glyph, string tip)
    {
        var b = new Button { Content = glyph, ToolTip = tip, Width = 36, Height = 32 };
        b.SetResourceReference(StyleProperty, "IconButtonStyle");
        AutomationProperties.SetName(b, tip);
        return b;
    }

    private static TextBox Field(string name, bool multiline = false)
    {
        var box = new TextBox();
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            // One line to start with; grows with the text up to three lines.
            box.MaxHeight = 76;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.VerticalContentAlignment = VerticalAlignment.Top;
        }
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Label and box pairs side by side in one row of <paramref name="grid"/>.</summary>
    private static void InlineFields(Grid grid, (string Label, FrameworkElement Control)[] fields, int row = 0)
    {
        if (grid.ColumnDefinitions.Count == 0)
        {
            foreach (var _ in fields)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
        }
        while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < fields.Length; i++)
        {
            var label = Ui.Text(fields[i].Label, "BodySecondaryTextStyle");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(i == 0 ? 0 : 16, row == 0 ? 0 : 8, 8, 0);
            Grid.SetRow(label, row);
            Grid.SetColumn(label, i * 2);
            grid.Children.Add(label);
            var control = fields[i].Control;
            control.Margin = new Thickness(0, row == 0 ? 0 : 8, 0, 0);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(control, row);
            Grid.SetColumn(control, i * 2 + 1);
            grid.Children.Add(control);
        }
    }
}
