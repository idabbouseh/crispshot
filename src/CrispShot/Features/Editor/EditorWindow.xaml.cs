using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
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
using Path = System.IO.Path;

namespace CrispShot.Features.Editor;

/// <summary>
/// The annotation editor window (PLAN 5.5): tools in the title bar with the primary actions on
/// the right, the properties strip, the canvas and a status line. Each window owns its image,
/// document and undo history and releases them when it closes.
/// </summary>
internal partial class EditorWindow : FluentWindow
{
    private readonly AppServices? _services;
    private readonly AnnotationCanvas _canvas = new AnnotationCanvas();
    private readonly Canvas _overlay = new Canvas { ClipToBounds = true };
    private readonly Dictionary<EditorTool, ToggleButton> _toolButtons = new Dictionary<EditorTool, ToggleButton>();
    private readonly List<RadioButton> _swatches = new List<RadioButton>();
    private readonly List<RadioButton> _sizeButtons = new List<RadioButton>();
    private readonly RadioButton _outlineRadio;
    private readonly RadioButton _fillRadio;
    private readonly DispatcherTimer _statusTimer;
    private bool _updating;
    private bool _closeConfirmed;
    private string? _filePath;

    public EditorWindow(PixelBuffer image, AppServices? services, string? filePath = null, CaptureResult? capture = null)
    {
        _services = services;
        _filePath = filePath;
        InitializeComponent();
        Title = filePath != null ? Path.GetFileName(filePath) + " – " + AppInfo.Name : AppInfo.Name + " editor";
        CanvasHost.Children.Add(_canvas);
        CanvasHost.Children.Add(_overlay);
        Controller = new EditorController(image, _canvas, _overlay, services);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusText.Text = "";
        };

        BuildTools();
        BuildSwatches();
        BuildSizes();
        foreach (var size in AnnotationMetrics.FontSizes) FontSizeBox.Items.Add(size.ToString(CultureInfo.InvariantCulture) + " px");
        _outlineRadio = Segment("fill", "M2.5,2.5 L13.5,2.5 L13.5,13.5 L2.5,13.5 Z", filled: false, "Outline");
        _fillRadio = Segment("fill", "M2.5,2.5 L13.5,2.5 L13.5,13.5 L2.5,13.5 Z", filled: true, "Fill");
        FillPanel.Children.Add(_outlineRadio);
        FillPanel.Children.Add(_fillRadio);
        WireEvents();

        if (capture != null && capture.SavedPath == null && _filePath == null)
        {
            // CaptureAndEdit saves the original in the background; Save then overwrites that file.
            capture.WhenSaved.ContinueWith(t =>
            {
                if (t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result != null)
                    Dispatcher.BeginInvoke(new Action(() => _filePath ??= t.Result));
            }, System.Threading.Tasks.TaskScheduler.Default);
        }
        else if (capture?.SavedPath != null && _filePath == null)
        {
            _filePath = capture.SavedPath;
        }

        RefreshState();
        RefreshView();
    }

    public EditorController Controller { get; }

    public AnnotationCanvas Surface => _canvas;

    /// <summary>The file Save writes to (the capture's file or the opened image), if any.</summary>
    public string? FilePath => _filePath;

    /// <summary>True while the close confirmation is shown.</summary>
    public bool IsAskingToClose => CloseBar.IsOpen;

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
                Controller.SetTool(tool);
                _canvas.Focus();
            };
            _toolButtons[tool] = button;
            ToolsPanel.Children.Add(button);
            if (tool == EditorTool.Select || tool == EditorTool.Text || tool == EditorTool.Redact)
                ToolsPanel.Children.Add(new Separator { Style = (Style)FindResource("VerticalSeparatorStyle") });
        }
    }

    private void BuildSwatches()
    {
        string[] names = { "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Black", "White" };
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
                Template = SwatchTemplate(),
                ToolTip = names[i] + " " + AnnotationMetrics.ToHex(color),
                Cursor = Cursors.Hand,
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, names[i]);
            swatch.Checked += (_, _) =>
            {
                if (_updating) return;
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
                if (_updating) return;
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
            if (_updating) return;
            Controller.SetFilled(filled);
        };
        return radio;
    }

    // A round colour chip with an accent ring when selected.
    private static ControlTemplate? _swatchTemplate;

    private static ControlTemplate SwatchTemplate()
    {
        if (_swatchTemplate != null) return _swatchTemplate;
        var root = new FrameworkElementFactory(typeof(Grid));
        root.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
        var ring = new FrameworkElementFactory(typeof(Ellipse)) { Name = "Ring" };
        ring.SetValue(FrameworkElement.WidthProperty, 22.0);
        ring.SetValue(FrameworkElement.HeightProperty, 22.0);
        ring.SetValue(Shape.StrokeThicknessProperty, 2.0);
        ring.SetValue(Shape.StrokeProperty, Brushes.Transparent);
        var chip = new FrameworkElementFactory(typeof(Ellipse));
        chip.SetValue(FrameworkElement.WidthProperty, 14.0);
        chip.SetValue(FrameworkElement.HeightProperty, 14.0);
        chip.SetValue(Shape.FillProperty, new TemplateBindingExtension(BackgroundProperty));
        chip.SetValue(Shape.StrokeThicknessProperty, 1.0);
        chip.SetResourceReference(Shape.StrokeProperty, "ControlStrongStrokeBrush");
        root.AppendChild(ring);
        root.AppendChild(chip);
        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = root };
        var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("ControlStrongStrokeBrush"), "Ring"));
        var check = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("AccentBrush"), "Ring"));
        template.Triggers.Add(hover);
        template.Triggers.Add(check);
        template.Seal();
        _swatchTemplate = template;
        return template;
    }

    private void WireEvents()
    {
        Controller.StateChanged += (_, _) => RefreshState();
        _canvas.ViewChanged += (_, _) =>
        {
            Controller.OnViewChanged();
            RefreshView();
        };
        Controller.Document.Changed += (_, _) => RefreshView();

        UndoButton.Click += (_, _) => Controller.Undo();
        RedoButton.Click += (_, _) => Controller.Redo();
        CopyButton.Click += (_, _) => Copy(closeAfter: false);
        SaveButton.Click += (_, _) => Save();
        SaveAsButton.Click += (_, _) => SaveAs();
        PinButton.Click += (_, _) => Pin();
        ZoomInButton.Click += (_, _) => _canvas.ZoomStep(+1);
        ZoomOutButton.Click += (_, _) => _canvas.ZoomStep(-1);
        ZoomButton.Click += (_, _) => _canvas.ZoomTo(1);
        FitButton.Click += (_, _) => _canvas.ZoomToFit();
        ApplyCropButton.Click += (_, _) => Controller.ApplyCrop(switchTool: true);
        ResetCropButton.Click += (_, _) => Controller.ResetPendingCrop();
        CopyCloseButton.Click += (_, _) => Copy(closeAfter: true);
        DiscardButton.Click += (_, _) => CloseWithoutSaving();
        KeepButton.Click += (_, _) => CloseBar.IsOpen = false;

        HexBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ApplyHex();
                _canvas.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                _canvas.Focus();
                e.Handled = true;
            }
        };
        HexBox.LostKeyboardFocus += (_, _) => ApplyHex();
        FontSizeBox.SelectionChanged += (_, _) =>
        {
            if (_updating || FontSizeBox.SelectedIndex < 0) return;
            Controller.SetFontSize(AnnotationMetrics.FontSizes[FontSizeBox.SelectedIndex]);
        };
        ShadowCheck.Click += (_, _) => Controller.SetShadow(ShadowCheck.IsChecked == true);
        PixelateRadio.Checked += (_, _) => { if (!_updating) Controller.SetRedactMode(RedactMode.Pixelate); };
        BlurRadio.Checked += (_, _) => { if (!_updating) Controller.SetRedactMode(RedactMode.Blur); };
        SolidRadio.Checked += (_, _) => { if (!_updating) Controller.SetRedactMode(RedactMode.Solid); };

        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += (_, e) => Controller.HandleKeyUp(e.Key);
        Drop += OnDrop;
        DragOver += (_, e) =>
        {
            e.Effects = GetDroppedImages(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Loaded += (_, _) => _canvas.Focus();
    }

    private void ApplyHex()
    {
        if (_updating) return;
        if (AnnotationMetrics.TryParseHex(HexBox.Text, out uint c))
        {
            if ((c | 0xFF000000u) != Controller.DisplayStyle.Color) Controller.SetColor(c);
        }
        else RefreshState();
    }

    // ------------------------------------------------------------------ state → UI

    private void RefreshState()
    {
        _updating = true;
        try
        {
            foreach (var pair in _toolButtons) pair.Value.IsChecked = pair.Key == Controller.Tool;
            UndoButton.IsEnabled = Controller.Stack.CanUndo;
            RedoButton.IsEnabled = Controller.Stack.CanRedo;
            UndoButton.ToolTip = Controller.Stack.UndoName is string u ? "Undo " + u.ToLowerInvariant() + " (Ctrl+Z)" : "Undo (Ctrl+Z)";
            RedoButton.ToolTip = Controller.Stack.RedoName is string r ? "Redo " + r.ToLowerInvariant() + " (Ctrl+Y)" : "Redo (Ctrl+Y)";

            var tool = Controller.StripTool;
            var style = Controller.DisplayStyle;
            bool cropping = Controller.IsCropping;
            bool isRedact = tool.Tool == EditorTool.Redact;
            var mode = Controller.Selected is RedactAnnotation sel ? sel.Mode : Controller.RedactMode;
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
            ShadowCheck.IsChecked = Controller.Selected is Annotation a && tool.UsesShadow ? a.Shadow : Controller.Shadow;
            if (!Controller.Stack.IsDirty && CloseBar.IsOpen) CloseBar.IsOpen = false;
        }
        finally
        {
            _updating = false;
        }
    }

    private void RefreshView()
    {
        ZoomText.Text = Math.Round(_canvas.Zoom * 100).ToString(CultureInfo.InvariantCulture) + "%";
        var crop = Controller.IsCropping ? Controller.PendingCrop : Controller.Document.Crop;
        SizeText.Text = crop.Width.ToString(CultureInfo.InvariantCulture) + " × " + crop.Height.ToString(CultureInfo.InvariantCulture) + " px";
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private void SetStatus(string text)
    {
        StatusText.Text = text;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        // Typing in the annotation text box or the hex field: no tool keys, no canvas shortcuts.
        if (Keyboard.FocusedElement is TextBoxBase || Controller.IsEditingText) return;
        if (key == Key.Escape && CloseBar.IsOpen)
        {
            // Asked once already: a second Esc closes without saving.
            CloseWithoutSaving();
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Control && key == Key.C)
        {
            Copy(closeAfter: false);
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
        if (Controller.HandleKeyDown(key, mods))
        {
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.None && key == Key.Enter && !(Keyboard.FocusedElement is ButtonBase))
        {
            Copy(closeAfter: _services?.Settings.Editor.CloseAfterCopy ?? false);
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.None && key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    // ------------------------------------------------------------------ actions

    /// <summary>The flattened image (crop and annotations), exactly as shown.</summary>
    public PixelBuffer Export() => Controller.Export();

    public bool Copy(bool closeAfter)
    {
        bool ok = false;
        Guard("Copying the image", () =>
        {
            ClipboardService.SetImage(Export());
            Controller.Stack.MarkSaved();
            SetStatus("Copied to the clipboard.");
            ok = true;
        });
        if (ok && closeAfter)
        {
            _closeConfirmed = true;
            Close();
        }
        return ok;
    }

    public void Save()
    {
        if (_filePath == null)
        {
            SaveAs();
            return;
        }
        SaveTo(_filePath);
    }

    public void SaveAs()
    {
        Controller.CommitText();
        string folder = _filePath != null ? Path.GetDirectoryName(_filePath) ?? "" :
            _services != null ? Paths.ResolveCaptureFolder(_services.Settings.Capture) : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string name = _filePath != null
            ? Path.GetFileNameWithoutExtension(_filePath)
            : FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, new FileNameContext());
        bool jpeg = _filePath != null
            ? IsJpeg(_filePath)
            : _services?.Settings.Capture.ImageFormat == ImageFormat.Jpg;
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
        if (dialog.ShowDialog(this) != true) return;
        if (SaveTo(dialog.FileName)) _filePath = dialog.FileName;
    }

    /// <summary>Writes the exported image (PNG or JPEG by extension). Returns false on failure.</summary>
    public bool SaveTo(string path)
    {
        bool ok = false;
        Guard("Saving the image", () =>
        {
            var image = Export();
            ImageCodec.Save(image, path, _services?.Settings.Capture.JpegQuality ?? 90);
            Controller.Stack.MarkSaved();
            Title = Path.GetFileName(path) + " – " + AppInfo.Name;
            SetStatus("Saved " + Path.GetFileName(path) + ".");
            Log.Info("Editor saved an image of " + image.Width + "x" + image.Height + ".");
            ok = true;
        });
        return ok;
    }

    private void Pin()
    {
        if (_services == null) return;
        Guard("Pinning the image", () => _services.Pins.Pin(Export()));
    }

    private void Guard(string what, Action action)
    {
        if (_services != null) _services.Guard(what, action);
        else action();
    }

    private static bool IsJpeg(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".jpg" || ext == ".jpeg";
    }

    // ------------------------------------------------------------------ closing and dropping

    private void CloseWithoutSaving()
    {
        _closeConfirmed = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        Controller.CommitText();
        if (!_closeConfirmed && Controller.Stack.IsDirty)
        {
            if (CloseBar.IsOpen)
            {
                // Second close request after the question: the user means it.
                return;
            }
            e.Cancel = true;
            CloseBar.IsOpen = true;
            DiscardButton.Focus();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _statusTimer.Stop();
        Controller.Release();
        CanvasHost.Children.Clear();
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var files = GetDroppedImages(e);
        if (files.Count == 0 || _services == null) return;
        e.Handled = true;
        foreach (var f in files) _services.Guard("Opening the image", () => _services.Editor.OpenFile(f));
    }

    private static List<string> GetDroppedImages(DragEventArgs e)
    {
        var list = new List<string>();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return list;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files) if (ImageCodec.IsSupportedImageFile(f) && File.Exists(f)) list.Add(f);
        }
        return list;
    }
}
