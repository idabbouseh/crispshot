using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CrispShot.Core.Annotations;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;
using System.Threading.Tasks;
using CrispShot.Core.Guides;
using CrispShot.Features.Ocr;
using Path = System.IO.Path;

namespace CrispShot.Features.Editor;

/// <summary>
/// The annotation editor as a view hosted in the main window (PLAN 5.5): the tool strip with
/// Copy, Save, Save as and Pin, the properties strip, the canvas and a status line. It shows one
/// <see cref="EditorSession"/> at a time; <see cref="Attach"/> switches sessions without losing
/// any session's annotations or undo history. Tool keys work only while focus is inside the view
/// and never while text is being typed.
/// </summary>
internal partial class EditorView : UserControl
{
    private readonly Dictionary<EditorTool, ToggleButton> _toolButtons = new Dictionary<EditorTool, ToggleButton>();
    private readonly List<RadioButton> _swatches = new List<RadioButton>();
    private readonly List<RadioButton> _sizeButtons = new List<RadioButton>();
    private readonly List<Button> _presetButtons = new List<Button>();
    private Button? _hideSensitiveButton;
    private string? _presetSignature;
    private SettingsStore? _presetStore;
    private readonly RadioButton _outlineRadio;
    private readonly RadioButton _fillRadio;
    private readonly DispatcherTimer _statusTimer;
    private EditorSession? _session;
    private bool _updating;

    public EditorView()
    {
        InitializeComponent();
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusText.Text = "";
        };
        BuildTools();
        BuildPresets();
        BuildSwatches();
        BuildSizes();
        foreach (var size in AnnotationMetrics.FontSizes) FontSizeBox.Items.Add(size.ToString(CultureInfo.InvariantCulture) + " px");
        _outlineRadio = Segment("fill", "M2.5,2.5 L13.5,2.5 L13.5,13.5 L2.5,13.5 Z", filled: false, "Outline");
        _fillRadio = Segment("fill", "M2.5,2.5 L13.5,2.5 L13.5,13.5 L2.5,13.5 Z", filled: true, "Fill");
        FillPanel.Children.Add(_outlineRadio);
        FillPanel.Children.Add(_fillRadio);
        WireEvents();
        // WPF raises ContextMenuOpening only for an element that has a menu; the handler replaces
        // this placeholder with the host's menu, built fresh each time.
        CanvasHost.ContextMenu = new ContextMenu();
        CanvasHost.ContextMenuOpening += OnCanvasContextMenuOpening;
        // Presets follow the settings while the view is shown (the Settings window can change them).
        Loaded += (_, _) =>
        {
            if (_presetStore != null) _presetStore.Changed -= OnPresetSettingsChanged;
            _presetStore = Services?.Store;
            if (_presetStore != null) _presetStore.Changed += OnPresetSettingsChanged;
            RefreshPresets();
        };
        Unloaded += (_, _) =>
        {
            if (_presetStore != null) _presetStore.Changed -= OnPresetSettingsChanged;
            _presetStore = null;
        };
    }

    public AppServices? Services { get; set; }

    /// <summary>Builds the menu shown when the image is right-clicked (null or unset: no menu).
    /// The main window sets it; the guide's editor does not.</summary>
    public Func<ContextMenu?>? ImageMenuProvider { get; set; }

    public EditorSession? Session => _session;

    /// <summary>The shown session's controller (the view is only visible with a session).</summary>
    public EditorController Controller => _session?.Controller ?? throw new InvalidOperationException("No image is loaded.");

    public AnnotationCanvas Surface => _session?.Surface ?? throw new InvalidOperationException("No image is loaded.");

    /// <summary>The file Save writes to, if any.</summary>
    public string? FilePath => _session?.FilePath;

    /// <summary>Esc, or Enter with "Close after copy": the window should get out of the way.</summary>
    public event EventHandler? MinimizeRequested;

    /// <summary>The image was copied to the clipboard (the workspace writes its file then).</summary>
    public event EventHandler? Copied;

    /// <summary>The image was saved to <see cref="FilePath"/> (Save or Save as).</summary>
    public event EventHandler? Saved;

    /// <summary>Shows <paramref name="session"/> (null shows nothing). The previous session keeps
    /// its document, history and view; any open text box is committed first.</summary>
    public void Attach(EditorSession? session)
    {
        if (ReferenceEquals(session, _session)) return;
        if (_session != null)
        {
            _session.Controller.CommitText();
            _session.Controller.StateChanged -= OnStateChanged;
            _session.Surface.ViewChanged -= OnViewChanged;
            _session.Controller.Document.Changed -= OnDocumentChanged;
            CanvasHost.Children.Remove(_session.Host);
        }
        _session = session;
        StatusText.Text = "";
        if (session == null) return;
        if (session.Host.Parent is Panel old) old.Children.Remove(session.Host);
        CanvasHost.Children.Add(session.Host);
        session.Controller.StateChanged += OnStateChanged;
        session.Surface.ViewChanged += OnViewChanged;
        session.Controller.Document.Changed += OnDocumentChanged;
        RefreshState();
        RefreshView();
    }

    /// <summary>Puts keyboard focus on the canvas, where the tool keys work.</summary>
    public void FocusCanvas() => _session?.Surface.Focus();

    private void OnStateChanged(object? sender, EventArgs e) => RefreshState();

    private void OnViewChanged(object? sender, EventArgs e)
    {
        _session?.Controller.OnViewChanged();
        RefreshView();
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e) => RefreshView();

    // ------------------------------------------------------------------ building the UI

    private void BuildTools()
    {
        foreach (var info in ToolInfo.All)
        {
            var button = new ToggleButton
            {
                Content = info.CreateIcon(),
                ToolTip = info.ToolTip,
                Focusable = true,
            };
            button.SetResourceReference(StyleProperty, "IconToggleButtonStyle");
            System.Windows.Automation.AutomationProperties.SetName(button, info.Title);
            var tool = info.Tool;
            button.Click += (_, _) =>
            {
                if (_session == null) return;
                Controller.SetTool(tool);
                FocusCanvas();
            };
            _toolButtons[tool] = button;
            ToolsPanel.Children.Add(button);
            if (tool == EditorTool.Select || tool == EditorTool.Text || tool == EditorTool.Redact)
                ToolsPanel.Children.Add(new Separator { Style = (Style)FindResource("VerticalSeparatorStyle") });
        }
    }

    /// <summary>Preset buttons at the end of the tool row (Settings, Editor, Preset 1..3). Each
    /// shows its tool's icon in its colour; the content is filled in by <see cref="RefreshPresets"/>.</summary>
    private void BuildPresets()
    {
        ToolsPanel.Children.Add(new Separator { Style = (Style)FindResource("VerticalSeparatorStyle") });
        _hideSensitiveButton = new Button { Content = Themes.Glyphs.Hide, ToolTip = "Hide sensitive text: cover email addresses, phone numbers and long numbers", Focusable = true };
        _hideSensitiveButton.SetResourceReference(StyleProperty, "IconButtonStyle");
        System.Windows.Automation.AutomationProperties.SetName(_hideSensitiveButton, "Hide sensitive text");
        _hideSensitiveButton.Click += async (_, _) => await HideSensitiveAsync();
        ToolsPanel.Children.Add(_hideSensitiveButton);
        for (int i = 1; i <= EditorStartup.PresetCount; i++)
        {
            int number = i;
            var button = new Button { Focusable = true };
            button.SetResourceReference(StyleProperty, "IconButtonStyle");
            System.Windows.Automation.AutomationProperties.SetName(button, "Preset " + number);
            button.Click += (_, _) =>
            {
                if (_session == null) return;
                Controller.ApplyPreset(number);
                FocusCanvas();
            };
            _presetButtons.Add(button);
            ToolsPanel.Children.Add(button);
        }
    }

    /// <summary>The "Hide sensitive text" button (self-test access).</summary>
    internal Button? HideSensitiveButton => _hideSensitiveButton;

    /// <summary>Finds email addresses, phone numbers, long numbers and the Guides "always hide"
    /// terms with the offline Windows text recognition, and covers them with solid redactions as
    /// one undoable step. Recognition runs off the UI thread; the redactions go to the image that
    /// was shown when the button was pressed, even if another one is shown by then.</summary>
    internal async Task<int> HideSensitiveAsync()
    {
        var session = _session;
        if (session == null || _hideSensitiveButton == null || !_hideSensitiveButton.IsEnabled) return 0;
        if (WindowsOcr.UnavailableReason is string reason)
        {
            SetStatus("Text recognition is not available on this PC: " + reason);
            return 0;
        }
        var controller = session.Controller;
        controller.CommitText();
        var image = controller.Image;
        var hidden = controller.RedactedAreas();
        string? language = Services?.Settings.Ocr.Language;
        IReadOnlyList<string> terms = Services?.Settings.Guides.AlwaysHideTerms() ?? (IReadOnlyList<string>)new string[0];
        _hideSensitiveButton.IsEnabled = false;
        SetStatus("Looking for sensitive text…");
        try
        {
            var areas = await Task.Run(() =>
            {
                var outcome = WindowsOcr.Recognize(image, language, upscale: true);
                var words = outcome.Lines.SelectMany(l => l.Words).ToList();
                return SensitiveRedactions.Plan(words, terms, hidden, image.Width, image.Height);
            });
            if (session.IsDisposed) return 0;
            int count = controller.HideAreas(areas);
            Log.Info("Hide sensitive text: " + count + " area(s) covered.");
            string items = count + (count == 1 ? " item" : " items");
            if (!ReferenceEquals(_session, session))
                SetStatus(count == 0 ? "Nothing sensitive found in the previous image." : "Hid " + items + " in the previous image.");
            else
                SetStatus(count == 0 ? "No email addresses, phone numbers or long numbers found."
                    : "Hid " + items + ". Check the image; Ctrl+Z undoes it.");
            return count;
        }
        catch (OcrException ex)
        {
            Log.Warn("Hide sensitive text: text recognition failed.", ex);
            SetStatus("Could not read the text in this image: " + ex.Message);
            return 0;
        }
        catch (Exception ex) when (!(ex is OperationCanceledException))
        {
            // Recognition runs outside our code (WinRT, scaling of very large images): any failure
            // ends here with a status line rather than the app's generic error dialog.
            Log.Error("Hide sensitive text failed.", ex);
            SetStatus("Could not check this image for sensitive text.");
            return 0;
        }
        finally
        {
            _hideSensitiveButton.IsEnabled = true;
        }
    }

    /// <summary>The preset buttons, in order (self-test access).</summary>
    internal IReadOnlyList<Button> PresetButtons => _presetButtons;

    private void OnPresetSettingsChanged(object? sender, EventArgs e) => RefreshPresets();

    /// <summary>Shows the current presets; skipped when nothing about them changed.</summary>
    private void RefreshPresets()
    {
        var editor = Services?.Settings.Editor;
        string signature = editor == null ? "" : string.Join("|", Enumerable.Range(1, EditorStartup.PresetCount)
            .Select(n => EditorStartup.Preset(editor, n)).Select(p => p == null ? "" : p.Tool + " " + p.Color + " " + p.Size));
        if (signature == _presetSignature) return;
        _presetSignature = signature;
        for (int i = 0; i < _presetButtons.Count; i++)
        {
            var button = _presetButtons[i];
            var preset = EditorStartup.Preset(editor, i + 1);
            button.Visibility = preset == null ? Visibility.Collapsed : Visibility.Visible;
            if (preset == null) continue;
            var choice = EditorStartup.ResolvePreset(preset);
            if (!EditorController.TryParseTool(choice.ToolKey, out var tool)) tool = EditorTool.Arrow;
            var info = ToolInfo.For(tool);
            button.Content = PresetContent(info, choice.Color, i + 1);
            button.ToolTip = PresetDescription(i + 1, info, choice) + " (Shift+" + (i + 1).ToString(CultureInfo.InvariantCulture) + ")";
            System.Windows.Automation.AutomationProperties.SetHelpText(button, PresetDescription(i + 1, info, choice));
        }
    }

    /// <summary>The tool's icon over a small colour bar (the tool's last colour when the preset has none).</summary>
    private static FrameworkElement PresetContent(ToolInfo info, uint? color, int number)
    {
        var icon = info.CreateIcon();
        FrameworkElement glyph;
        if (icon is string text)
        {
            var block = new TextBlock { Text = text, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center };
            block.SetResourceReference(TextBlock.FontFamilyProperty, "IconFontFamily");
            glyph = block;
        }
        else
        {
            glyph = (FrameworkElement)icon;
        }
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(glyph);
        var bar = new Border
        {
            Height = 3,
            Width = 14,
            CornerRadius = new CornerRadius(1.5),
            Margin = new Thickness(0, 2, 0, 0),
            Background = color is uint c ? Swatches.Brush(c) : Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        if (color == null) bar.SetResourceReference(Border.BackgroundProperty, "TextSecondaryBrush");
        stack.Children.Add(bar);
        stack.Tag = number;
        return stack;
    }

    private static string PresetDescription(int number, ToolInfo info, EditorStartChoice choice)
    {
        string text = "Preset " + number.ToString(CultureInfo.InvariantCulture) + ": " + info.Title;
        if (choice.Color is uint c && info.UsesColor)
        {
            int at = Array.IndexOf(AnnotationMetrics.Palette, c);
            text += ", " + (at >= 0 ? AnnotationMetrics.PaletteNames[at].ToLowerInvariant() : AnnotationMetrics.ToHex(c));
        }
        if (choice.Size is int size && info.UsesSize) text += ", " + new[] { "S", "M", "L", "XL" }[AnnotationMetrics.ClampSize(size)];
        return text;
    }

    private void BuildSwatches()
    {
        string[] names = AnnotationMetrics.PaletteNames;
        for (int i = 0; i < AnnotationMetrics.Palette.Length; i++)
        {
            uint color = AnnotationMetrics.Palette[i];
            var swatch = new RadioButton
            {
                GroupName = "color",
                Tag = color,
                Width = 24,
                Height = 32,
                Background = AnnotationRenderer.Brush(color),
                Template = Swatches.Template(),
                ToolTip = names[i] + " " + AnnotationMetrics.ToHex(color) + " (" + (i + 1).ToString(CultureInfo.InvariantCulture) + ")",
                Cursor = Cursors.Hand,
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, names[i]);
            swatch.Checked += (_, _) =>
            {
                if (_updating || _session == null) return;
                Controller.SetColor(color);
            };
            _swatches.Add(swatch);
            SwatchPanel.Children.Add(swatch);
        }
    }

    private void BuildSizes()
    {
        string[] labels = { "S", "M", "L", "XL" };
        for (int i = 0; i < labels.Length; i++)
        {
            int size = i;
            var radio = new RadioButton { GroupName = "size", Content = labels[i], ToolTip = "Thickness " + labels[i] };
            radio.SetResourceReference(StyleProperty, "SegmentedRadioButtonStyle");
            radio.Checked += (_, _) =>
            {
                if (_updating || _session == null) return;
                Controller.SetSize(size);
            };
            _sizeButtons.Add(radio);
            SizePanel.Children.Add(radio);
        }
    }

    private RadioButton Segment(string group, string pathData, bool filled, string title)
    {
        var path = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(pathData),
            Width = 16,
            Height = 16,
            StrokeThickness = 1,
            SnapsToDevicePixels = true,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var binding = new Binding { Path = new PropertyPath(TextElement.ForegroundProperty), RelativeSource = RelativeSource.Self };
        path.SetBinding(Shape.StrokeProperty, binding);
        if (filled) path.SetBinding(Shape.FillProperty, binding);
        var radio = new RadioButton { GroupName = group, Content = path, ToolTip = title };
        radio.SetResourceReference(StyleProperty, "SegmentedRadioButtonStyle");
        System.Windows.Automation.AutomationProperties.SetName(radio, title);
        radio.Checked += (_, _) =>
        {
            if (_updating || _session == null) return;
            Controller.SetFilled(filled);
        };
        return radio;
    }

    private void WireEvents()
    {
        UndoButton.Click += (_, _) => _session?.Controller.Undo();
        RedoButton.Click += (_, _) => _session?.Controller.Redo();
        CopyButton.Click += (_, _) => Copy(minimizeAfter: false);
        SaveButton.Click += (_, _) => Save();
        SaveAsButton.Click += (_, _) => SaveAs();
        PinButton.Click += (_, _) => Pin();
        ZoomInButton.Click += (_, _) => _session?.Surface.ZoomStep(+1);
        ZoomOutButton.Click += (_, _) => _session?.Surface.ZoomStep(-1);
        ZoomButton.Click += (_, _) => _session?.Surface.ZoomTo(1);
        FitButton.Click += (_, _) => _session?.Surface.ZoomToFit();
        ApplyCropButton.Click += (_, _) => _session?.Controller.ApplyCrop(switchTool: true);
        ResetCropButton.Click += (_, _) => _session?.Controller.ResetPendingCrop();

        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ApplyHex();
                FocusCanvas();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                FocusCanvas();
                e.Handled = true;
            }
        };
        HexBox.LostKeyboardFocus += (_, _) => ApplyHex();
        FontSizeBox.SelectionChanged += (_, _) =>
        {
            if (_updating || _session == null || FontSizeBox.SelectedIndex < 0) return;
            Controller.SetFontSize(AnnotationMetrics.FontSizes[FontSizeBox.SelectedIndex]);
        };
        ShadowCheck.Click += (_, _) => _session?.Controller.SetShadow(ShadowCheck.IsChecked == true);
        PixelateRadio.Checked += (_, _) => { if (!_updating) _session?.Controller.SetRedactMode(RedactMode.Pixelate); };
        BlurRadio.Checked += (_, _) => { if (!_updating) _session?.Controller.SetRedactMode(RedactMode.Blur); };
        SolidRadio.Checked += (_, _) => { if (!_updating) _session?.Controller.SetRedactMode(RedactMode.Solid); };

        // On the view, not the window: tool keys only work while focus is in the editor pane.
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, e) => _session?.Controller.HandleKeyUp(e.Key);
        ToolStrip.SizeChanged += (_, _) => ArrangeToolStrip();
    }

    /// <summary>Tools and actions share one row when they fit; otherwise the actions wrap to a
    /// second row, right-aligned, so no tool is hidden at the window's minimum width.</summary>
    private void ArrangeToolStrip()
    {
        ToolsPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ActionsPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        bool wrap = ToolsPanel.DesiredSize.Width + ActionsPanel.DesiredSize.Width + 16 > ToolStrip.ActualWidth;
        Grid.SetRow(ActionsPanel, wrap ? 1 : 0);
        Grid.SetColumn(ActionsPanel, wrap ? 0 : 1);
        Grid.SetColumnSpan(ActionsPanel, wrap ? 2 : 1);
        ActionsPanel.Margin = new Thickness(0, wrap ? 8 : 0, 0, 0);
    }

    private void ApplyHex()
    {
        if (_updating || _session == null) return;
        if (AnnotationMetrics.TryParseHex(HexBox.Text, out uint c))
        {
            if ((c | 0xFF000000u) != Controller.DisplayStyle.Color) Controller.SetColor(c);
        }
        else RefreshState();
    }

    // ------------------------------------------------------------------ state → UI

    private void RefreshState()
    {
        if (_session == null) return;
        var c = _session.Controller;
        _updating = true;
        try
        {
            foreach (var pair in _toolButtons) pair.Value.IsChecked = pair.Key == c.Tool;
            UndoButton.IsEnabled = c.Stack.CanUndo;
            RedoButton.IsEnabled = c.Stack.CanRedo;
            UndoButton.ToolTip = c.Stack.UndoName is string u ? "Undo " + u.ToLowerInvariant() + " (Ctrl+Z)" : "Undo (Ctrl+Z)";
            RedoButton.ToolTip = c.Stack.RedoName is string r ? "Redo " + r.ToLowerInvariant() + " (Ctrl+Y)" : "Redo (Ctrl+Y)";

            var tool = c.StripTool;
            var style = c.DisplayStyle;
            bool cropping = c.IsCropping;
            bool isRedact = tool.Tool == EditorTool.Redact;
            var mode = c.Selected is RedactAnnotation sel ? sel.Mode : c.RedactMode;
            bool showColor = !cropping && tool.UsesColor && !(isRedact && mode != RedactMode.Solid);
            ColorGroup.Visibility = Show(showColor);
            SizeGroup.Visibility = Show(!cropping && (tool.UsesSize || (isRedact && mode != RedactMode.Solid)));
            FontSizeBox.Visibility = Show(!cropping && tool.UsesFont);
            FillGroup.Visibility = Show(!cropping && tool.UsesFill);
            RedactGroup.Visibility = Show(!cropping && isRedact);
            ShadowCheck.Visibility = Show(!cropping && tool.UsesShadow);
            CropGroup.Visibility = Show(cropping);

            foreach (var s in _swatches) s.IsChecked = (uint)s.Tag == (style.Color | 0xFF000000u);
            if (!HexBox.IsKeyboardFocusWithin) HexBox.Text = AnnotationMetrics.ToHex(style.Color);
            for (int i = 0; i < _sizeButtons.Count; i++) _sizeButtons[i].IsChecked = i == style.Size;
            int fontIndex = Array.IndexOf(AnnotationMetrics.FontSizes, (int)Math.Round(style.FontSize));
            FontSizeBox.SelectedIndex = fontIndex;
            _outlineRadio.IsChecked = !style.Filled;
            _fillRadio.IsChecked = style.Filled;
            PixelateRadio.IsChecked = mode == RedactMode.Pixelate;
            BlurRadio.IsChecked = mode == RedactMode.Blur;
            SolidRadio.IsChecked = mode == RedactMode.Solid;
            ShadowCheck.IsChecked = c.Selected is Annotation a && tool.UsesShadow ? a.Shadow : c.Shadow;
        }
        finally
        {
            _updating = false;
        }
    }

    private void RefreshView()
    {
        if (_session == null) return;
        var c = _session.Controller;
        ZoomText.Text = Math.Round(_session.Surface.Zoom * 100).ToString(CultureInfo.InvariantCulture) + "%";
        var crop = c.IsCropping ? c.PendingCrop : c.Document.Crop;
        SizeText.Text = crop.Width.ToString(CultureInfo.InvariantCulture) + " × " + crop.Height.ToString(CultureInfo.InvariantCulture) + " px";
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    public void SetStatus(string text)
    {
        StatusText.Text = text;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    /// <summary>The status line text (self-test).</summary>
    internal string StatusMessage => StatusText.Text;

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_session == null) return;
        var c = _session.Controller;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        // Typing in the annotation text box, the hex field or the size box: no tool keys, no shortcuts.
        if (Keyboard.FocusedElement is TextBoxBase || c.IsEditingText || FromTextInput(e.OriginalSource)) return;
        if (mods == ModifierKeys.Control && key == Key.C)
        {
            Copy(minimizeAfter: false);
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && key == Key.S)
        {
            Save();
            e.Handled = true;
            return;
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.S)
        {
            SaveAs();
            e.Handled = true;
            return;
        }
        if (c.HandleKeyDown(key, mods))
        {
            e.Handled = true;
            return;
        }
        // Enter on a focused button in the pane clicks that button instead.
        if (mods == ModifierKeys.None && key == Key.Enter && !(Keyboard.FocusedElement is ButtonBase b && IsAncestorOf(b)))
        {
            Copy(minimizeAfter: Services?.Settings.Editor.CloseAfterCopy ?? false);
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.None && key == Key.Escape)
        {
            MinimizeRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void OnCanvasContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = CanOpenImageMenu(e) ? ImageMenuProvider?.Invoke() : null;
        if (menu == null)
        {
            e.Handled = true;
            return;
        }
        CanvasHost.ContextMenu = menu;
    }

    /// <summary>The image menu opens over the image, never during a drag or while typing.</summary>
    private bool CanOpenImageMenu(ContextMenuEventArgs e)
    {
        if (_session == null) return false;
        var c = _session.Controller;
        if (c.IsInteracting || c.IsEditingText || FromTextInput(e.OriginalSource)) return false;
        // From the keyboard (Shift+F10, the menu key) the position is -1: no pointer to check.
        if (e.CursorLeft < 0 || e.CursorTop < 0) return true;
        var p = _session.Surface.ElementToImage(Mouse.GetPosition(_session.Surface));
        var shown = _session.Surface.Extents;
        return p.X >= shown.X && p.Y >= shown.Y && p.X < shown.Right && p.Y < shown.Bottom;
    }

    private static bool FromTextInput(object source)
    {
        for (var d = source as DependencyObject; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is TextBoxBase) return true;
            if (d is EditorView) return false;
        }
        return false;
    }

    // ------------------------------------------------------------------ actions

    /// <summary>The flattened image (crop and annotations), exactly as shown.</summary>
    public PixelBuffer Export() => Controller.Export();

    /// <summary>Copies the flattened image. With <paramref name="minimizeAfter"/> the window then
    /// gets out of the way so the user can paste.</summary>
    public bool Copy(bool minimizeAfter)
    {
        if (_session == null) return false;
        bool ok = false;
        Guard("Copying the image", () =>
        {
            ClipboardService.SetImage(Export());
            SetStatus("Copied to the clipboard.");
            ok = true;
        });
        if (!ok) return false;
        Copied?.Invoke(this, EventArgs.Empty);
        if (minimizeAfter) MinimizeRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void Save()
    {
        if (_session == null) return;
        if (_session.FilePath == null)
        {
            SaveAs();
            return;
        }
        SaveTo(_session.FilePath);
    }

    public void SaveAs()
    {
        if (_session == null) return;
        Controller.CommitText();
        string? current = _session.FilePath;
        string folder = current != null ? Path.GetDirectoryName(current) ?? "" :
            Services != null ? Paths.ResolveCaptureFolder(Services.Settings.Capture) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string name = current != null
            ? Path.GetFileNameWithoutExtension(current)
            : FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, new FileNameContext());
        bool jpeg = current != null ? IsJpeg(current) : Services?.Settings.Capture.ImageFormat == ImageFormat.Jpg;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save image as",
            Filter = "PNG image|*.png|JPEG image|*.jpg;*.jpeg",
            FilterIndex = jpeg ? 2 : 1,
            DefaultExt = jpeg ? ".jpg" : ".png",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = name,
        };
        try
        {
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
        }
        catch (ArgumentException)
        {
        }
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        // The session now lives in the new file; later edits are written there.
        if (SaveTo(dialog.FileName)) _session.FilePath = dialog.FileName;
        Saved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes the exported image (PNG or JPEG by extension). Returns false on failure.</summary>
    public bool SaveTo(string path)
    {
        if (_session == null) return false;
        var session = _session;
        bool ok = false;
        Guard("Saving the image", () =>
        {
            var image = Export();
            ImageCodec.Save(image, path, Services?.Settings.Capture.JpegQuality ?? 90);
            session.Controller.Stack.MarkSaved();
            if (string.Equals(path, session.FilePath, StringComparison.OrdinalIgnoreCase)) session.ChangedSinceWrite = false;
            SetStatus("Saved " + Path.GetFileName(path) + ".");
            Log.Info("Editor saved an image of " + image.Width + "x" + image.Height + ".");
            ok = true;
        });
        if (ok && string.Equals(path, session.FilePath, StringComparison.OrdinalIgnoreCase)) Saved?.Invoke(this, EventArgs.Empty);
        return ok;
    }

    public void Pin()
    {
        if (Services == null || _session == null) return;
        Guard("Pinning the image", () => Services.Pins.Pin(Export()));
    }

    private void Guard(string what, Action action)
    {
        if (Services != null) Services.Guard(what, action);
        else action();
    }

    private static bool IsJpeg(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".jpg" || ext == ".jpeg";
    }
}
