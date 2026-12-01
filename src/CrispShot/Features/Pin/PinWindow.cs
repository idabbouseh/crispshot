using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;
using WpfImage = System.Windows.Controls.Image;

namespace CrispShot.Features.Pin;

/// <summary>
/// An always-on-top image (PLAN 5.4). At 100% one image pixel is one screen pixel on any DPI:
/// the window is sized in physical pixels around the image, and re-sized when it is dragged onto
/// a monitor with another scale. Drag moves, the wheel zooms around the pointer, Ctrl+C copies,
/// Esc or double-click closes, right-click opens the menu.
/// </summary>
internal sealed class PinWindow : Window
{
    /// <summary>Card border (1) plus padding (4) around the image, in device-independent pixels.</summary>
    private const double FrameDip = 5;
    private const double MinZoom = 0.1;
    private const double MaxZoom = 8;

    private readonly AppServices _services;
    private readonly PixelBuffer _image;
    private readonly WpfImage _view;
    private readonly Border _chip;
    private readonly TextBlock _chipText;
    private readonly DispatcherTimer _chipTimer;
    private double _zoom = 1;
    private double _scale = 1;

    public PinWindow(AppServices services, PixelBuffer image)
    {
        _services = services;
        _image = image ?? throw new ArgumentNullException(nameof(image));
        Title = AppInfo.Name + " pin";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.Manual;
        UseLayoutRounding = true;

        _view = new WpfImage
        {
            Source = ImageCodec.ToBitmapSource(image),
            Stretch = Stretch.Fill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _chipText = new TextBlock();
        _chipText.SetResourceReference(StyleProperty, "CaptionTextStyle");
        _chip = new Border
        {
            Child = _chipText,
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            BorderThickness = new Thickness(1),
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _chip.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        _chip.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        _chip.SetResourceReference(Border.CornerRadiusProperty, "ControlCornerRadius");
        _chip.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextPrimaryBrush");

        var grid = new Grid();
        grid.Children.Add(_view);
        grid.Children.Add(_chip);
        var root = new Border { Child = grid };
        root.SetResourceReference(StyleProperty, "FlyoutStyle");
        root.Padding = new Thickness(FrameDip - 1);
        Content = root;
        ContextMenu = BuildMenu();
        ThemeManager.ApplyWindowChrome(this, isFlyout: true);

        _chipTimer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(1.2) };
        _chipTimer.Tick += (_, _) =>
        {
            _chipTimer.Stop();
            _chip.Visibility = Visibility.Collapsed;
        };
        MouseLeftButtonDown += OnLeftButtonDown;
        MouseWheel += OnWheel;
        KeyDown += OnKey;
        Closed += (_, _) => _chipTimer.Stop();
    }

    public double Zoom => _zoom;

    /// <summary>The image's on-screen rectangle in physical pixels.</summary>
    public RectI ImageBounds
    {
        get
        {
            var window = WindowUtil.GetBoundsPhysical(this);
            int frame = FramePx(_scale);
            return new RectI(window.X + frame, window.Y + frame, window.Width - 2 * frame, window.Height - 2 * frame);
        }
    }

    internal FrameworkElement Card => (FrameworkElement)Content;

    /// <summary>Shows the pin with the image's top-left at <paramref name="imageAt"/> (physical
    /// pixels), or centred on the monitor under the cursor. Large images start zoomed out to fit.</summary>
    public void ShowAt(PointI? imageAt)
    {
        var monitor = imageAt.HasValue ? Monitors.FromPoint(imageAt.Value) : Monitors.UnderCursor();
        var work = monitor.WorkArea;
        double fit = Math.Min((work.Width * 0.9) / _image.Width, (work.Height * 0.9) / _image.Height);
        _zoom = Math.Max(MinZoom, Math.Min(1, fit));
        var size = ImageSizePx();
        var at = imageAt ?? new PointI(work.X + (work.Width - size.Width) / 2, work.Y + (work.Height - size.Height) / 2);
        Place(at, monitor.Scale);
        Show();
        // Showing can rescale a window that landed on a monitor with another DPI: place again.
        Place(at, WindowUtil.GetScale(this));
        Activate();
    }

    /// <summary>Zooms by <paramref name="factor"/> keeping the image point under <paramref name="anchor"/> still.</summary>
    internal void ZoomAt(double factor, PointI anchor)
    {
        var before = ImageBounds;
        double next = Math.Max(MinZoom, Math.Min(MaxZoom, _zoom * factor));
        // Snap to 100% when passing it, so the crisp 1:1 view is easy to get back to.
        if ((_zoom < 1 && next > 1) || (_zoom > 1 && next < 1)) next = 1;
        if (Math.Abs(next - _zoom) < 1e-6) return;
        double fx = before.Width > 0 ? (anchor.X - before.X) / (double)before.Width : 0.5;
        double fy = before.Height > 0 ? (anchor.Y - before.Y) / (double)before.Height : 0.5;
        _zoom = next;
        var size = ImageSizePx();
        var at = new PointI(anchor.X - (int)Math.Round(fx * size.Width), anchor.Y - (int)Math.Round(fy * size.Height));
        Place(at, _scale);
        ShowChip(Math.Round(_zoom * 100) + "%");
    }

    internal void ResetZoom() => ZoomAt(1 / _zoom, ImageBounds.Center);

    internal void CopyToClipboard()
    {
        _services.Guard("Copying the pinned image", () => ClipboardService.SetImage(_image));
        ShowChip("Copied");
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // WPF has just resized the window for the new DPI; restore the physical size so the image
        // stays at its pixel size.
        var bounds = WindowUtil.GetBoundsPhysical(this);
        int frame = FramePx(_scale);
        var at = new PointI(bounds.X + frame, bounds.Y + frame);
        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() => Place(at, newDpi.DpiScaleX)));
    }

    private void Place(PointI imageAt, double scale)
    {
        _scale = scale <= 0 ? 1 : scale;
        var size = ImageSizePx();
        int frame = FramePx(_scale);
        _view.Width = size.Width / _scale;
        _view.Height = size.Height / _scale;
        RenderOptions.SetBitmapScalingMode(_view, _zoom >= 1 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        WindowUtil.SetBoundsPhysical(this, new RectI(imageAt.X - frame, imageAt.Y - frame, size.Width + 2 * frame, size.Height + 2 * frame), topmost: true);
    }

    private SizeI ImageSizePx() => new SizeI(Math.Max(1, (int)Math.Round(_image.Width * _zoom)), Math.Max(1, (int)Math.Round(_image.Height * _zoom)));

    private static int FramePx(double scale) => (int)Math.Round(FrameDip * scale);

    private void ShowChip(string text)
    {
        _chipText.Text = text;
        _chip.Visibility = Visibility.Visible;
        _chipTimer.Stop();
        _chipTimer.Start();
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Copy", Glyphs.Copy, "Ctrl+C", CopyToClipboard));
        menu.Items.Add(Item("Save as", Glyphs.SaveAs, "Ctrl+S", SaveAs));
        menu.Items.Add(Item("Edit", Glyphs.Edit, "", () => _services.Guard("Opening the editor", () =>
            _services.Editor.Open(new CaptureResult(_image, CaptureKind.Region, RectI.Empty)))));
        menu.Items.Add(Item("Actual size", Glyphs.Zoom, "Ctrl+0", ResetZoom));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Close", Glyphs.Close, "Esc", Close));
        return menu;
    }

    private static MenuItem Item(string header, string glyph, string gesture, Action run)
    {
        var item = new MenuItem { Header = header, Icon = glyph, InputGestureText = gesture };
        item.Click += (_, _) => run();
        return item;
    }

    private void SaveAs()
    {
        _services.Guard("Saving the pinned image", () =>
        {
            var settings = _services.Settings.Capture;
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Save pinned image as",
                Filter = "PNG image|*.png|JPG image|*.jpg",
                FilterIndex = settings.ImageFormat == Core.Settings.ImageFormat.Jpg ? 2 : 1,
                FileName = FileNameTemplate.Format(FileNameTemplate.DefaultScreenshotPattern, new FileNameContext()),
                AddExtension = true,
                InitialDirectory = Paths.ResolveCaptureFolder(settings),
            };
            if (dialog.ShowDialog(this) != true) return;
            ImageCodec.Save(_image, dialog.FileName, settings.JpegQuality);
            Log.Info("Saved a pinned image.");
        });
    }

    private void OnLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Close();
            return;
        }
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The button was released before DragMove started.
        }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var anchor = Monitors.CursorPosition();
        ZoomAt(e.Delta > 0 ? 1.25 : 0.8, anchor);
        e.Handled = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Escape) Close();
        else if (ctrl && e.Key == Key.C) CopyToClipboard();
        else if (ctrl && e.Key == Key.S) SaveAs();
        else if (ctrl && (e.Key == Key.D0 || e.Key == Key.NumPad0)) ResetZoom();
        else return;
        e.Handled = true;
    }
}
