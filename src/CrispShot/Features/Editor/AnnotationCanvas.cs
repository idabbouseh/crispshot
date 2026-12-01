using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Annotations;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Editor;

/// <summary>
/// The editor surface: a <see cref="FrameworkElement"/> that owns its visuals directly: the base
/// image, one <see cref="DrawingVisual"/> per annotation, a preview visual for the shape being
/// drawn, and the selection adorner. Image and annotations live under one view transform (zoom,
/// pan, DPI compensation); the adorner is drawn in element coordinates so handles keep their size.
/// At 100% one image pixel covers exactly one device pixel: the scale divides out the monitor DPI
/// and the pan offset is snapped so the image origin lands on a device-pixel boundary.
/// </summary>
internal sealed class AnnotationCanvas : FrameworkElement
{
    public const double MinZoom = 0.02;
    public const double MaxZoom = 32;
    private const int TileSize = 2048;
    private const long ExportStripPixels = 8_000_000;
    private const double ViewMargin = 12;
    private const double HandleSize = 8;
    private static readonly double[] ZoomSteps =
        { 0.05, 0.1, 0.125, 0.25, 0.333, 0.5, 0.667, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32 };

    private readonly VisualCollection _children;
    private readonly ContainerVisual _content = new ContainerVisual();
    private readonly DrawingVisual _imageVisual = new DrawingVisual();
    private readonly ContainerVisual _layer = new ContainerVisual();
    private readonly DrawingVisual _previewVisual = new DrawingVisual();
    private readonly DrawingVisual _adorner = new DrawingVisual();
    private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();

    private AnnotationDocument? _doc;
    private EffectCache? _effects;
    private DrawingGroup? _baseDrawing;
    private Annotation? _preview;
    private bool _previewComplete = true;
    private int _selectedId;
    private int _hiddenId;
    private RectI? _cropPreview;

    private double _zoom = 1;
    private Vector _pan;            // device pixels from the element origin to image pixel (0,0)
    private Vector _effectivePan;   // _pan snapped to device pixels
    private Vector _deviceOrigin;
    private bool _viewInitialized;
    // True until the user zooms or scrolls: size, DPI and crop changes then re-fit the image.
    private bool _autoFit = true;

    public AnnotationCanvas()
    {
        _children = new VisualCollection(this) { _content, _adorner };
        _content.Children.Add(_imageVisual);
        _content.Children.Add(_layer);
        _content.Children.Add(_previewVisual);
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        LayoutUpdated += (_, _) =>
        {
            if (_doc != null && ComputeDeviceOrigin() != _deviceOrigin) UpdateTransform();
        };
        ThemeManager.Changed += OnThemeChanged;
    }

    private sealed class Entry
    {
        public Entry(Annotation source, DrawingVisual visual)
        {
            Source = source;
            Visual = visual;
        }

        public Annotation Source { get; set; }
        public DrawingVisual Visual { get; }
        public Drawing? Drawing { get; set; }
        public bool Complete { get; set; }
    }

    public AnnotationDocument? Document => _doc;

    public SizeI ImageSize => _doc?.ImageSize ?? new SizeI(1, 1);

    /// <summary>Image pixels per device pixel (1 = 100%).</summary>
    public double Zoom => _zoom;

    /// <summary>Raised when zoom, pan or the visible extents change.</summary>
    public event EventHandler? ViewChanged;

    public int SelectedId
    {
        get => _selectedId;
        set
        {
            if (_selectedId == value) return;
            _selectedId = value;
            RedrawAdorner();
        }
    }

    /// <summary>An annotation being drawn or edited (id 0 = new). While it edits an existing one,
    /// that one is hidden and the preview is drawn on top.</summary>
    public Annotation? Preview
    {
        get => _preview;
        set
        {
            int oldId = _preview?.Id ?? 0;
            _preview = value;
            if (oldId != 0) UpdateVisibility(oldId);
            if (value != null && value.Id != 0) UpdateVisibility(value.Id);
            RenderPreview();
            RedrawAdorner();
        }
    }

    /// <summary>An annotation not drawn on the canvas (text being edited in a text box).</summary>
    public int HiddenId
    {
        get => _hiddenId;
        set
        {
            int old = _hiddenId;
            _hiddenId = value;
            UpdateVisibility(old);
            UpdateVisibility(value);
        }
    }

    /// <summary>While the crop tool is active: the pending crop. The whole image is shown and the
    /// outside of this rectangle is dimmed.</summary>
    public RectI? CropPreview
    {
        get => _cropPreview;
        set
        {
            bool modeChanged = _cropPreview.HasValue != value.HasValue;
            _cropPreview = value;
            if (modeChanged)
            {
                UpdateClip();
                if (_autoFit && _viewInitialized) FitInitial();
                else
                {
                    ClampPan();
                    UpdateTransform();
                }
            }
            else RedrawAdorner();
        }
    }

    /// <summary>The image area the view scrolls over: the crop, or the whole image while cropping.</summary>
    public RectI Extents => _doc == null ? new RectI(0, 0, 1, 1) : _cropPreview.HasValue || !_doc.IsCropped ? _doc.ImageBounds : _doc.Crop;

    public double DpiScale
    {
        get
        {
            double s = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return s > 0 ? s : 1;
        }
    }

    public void Load(PixelBuffer image, AnnotationDocument document, EffectCache effects)
    {
        _doc = document ?? throw new ArgumentNullException(nameof(document));
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
        _baseDrawing = BuildBaseDrawing(image);
        using (var dc = _imageVisual.RenderOpen()) dc.DrawDrawing(_baseDrawing);
        _doc.Changed += OnDocumentChanged;
        _effects.PatchReady += (_, _) => RefreshIncomplete();
        SyncAll();
        UpdateClip();
        _viewInitialized = false;
        InvalidateArrange();
    }

    /// <summary>Releases bitmaps and visuals (window closed).</summary>
    public void Release()
    {
        ThemeManager.Changed -= OnThemeChanged;
        if (_doc != null) _doc.Changed -= OnDocumentChanged;
        _layer.Children.Clear();
        _entries.Clear();
        using (_imageVisual.RenderOpen()) { }
        using (_previewVisual.RenderOpen()) { }
        using (_adorner.RenderOpen()) { }
        _baseDrawing = null;
        _preview = null;
        _doc = null;
    }

    // ---------------------------------------------------------------- view

    public Point ImageToElement(PointD p)
    {
        double dpi = DpiScale;
        return new Point((p.X * _zoom + _effectivePan.X) / dpi, (p.Y * _zoom + _effectivePan.Y) / dpi);
    }

    public PointD ElementToImage(Point e)
    {
        double dpi = DpiScale;
        return new PointD((e.X * dpi - _effectivePan.X) / _zoom, (e.Y * dpi - _effectivePan.Y) / _zoom);
    }

    /// <summary>Element units (DIPs) per image pixel.</summary>
    public double ElementScale => _zoom / DpiScale;

    /// <summary>The device-pixel offset of image pixel (0,0) from the element's device origin, as
    /// applied (whole device pixels relative to the window).</summary>
    public Vector EffectivePan => _effectivePan;

    public Vector DeviceOrigin => _deviceOrigin;

    public void ZoomToFit()
    {
        _autoFit = false;
        Fit();
    }

    private void Fit()
    {
        var ext = Extents;
        var (vw, vh, m) = Viewport();
        if (vw <= 2 * m || vh <= 2 * m) return;
        double fit = Math.Min((vw - 2 * m) / ext.Width, (vh - 2 * m) / ext.Height);
        // Prefer exactly 100% when the image fits once the margins are given up: a 99% view
        // blurs every pixel for the sake of a few pixels of breathing room.
        if (fit < 1 && Math.Min(vw / ext.Width, vh / ext.Height) >= 1) fit = 1;
        _zoom = Clamp(Math.Min(1, fit), MinZoom, MaxZoom);
        _pan = default;
        ClampPan(center: true);
        UpdateTransform();
    }

    /// <summary>100%, keeping the point under <paramref name="anchor"/> (element coordinates) or the centre.</summary>
    public void ZoomTo(double zoom, Point? anchor = null)
    {
        _autoFit = false;
        var a = anchor ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var image = ElementToImage(a);
        double dpi = DpiScale;
        _zoom = Clamp(zoom, MinZoom, MaxZoom);
        _pan = new Vector(a.X * dpi - image.X * _zoom, a.Y * dpi - image.Y * _zoom);
        ClampPan();
        UpdateTransform();
    }

    public void ZoomStep(int direction, Point? anchor = null)
    {
        double next = _zoom;
        if (direction > 0)
        {
            foreach (var s in ZoomSteps) if (s > _zoom * 1.001) { next = s; break; }
        }
        else
        {
            for (int i = ZoomSteps.Length - 1; i >= 0; i--) if (ZoomSteps[i] < _zoom * 0.999) { next = ZoomSteps[i]; break; }
        }
        ZoomTo(next, anchor);
    }

    public void PanBy(Vector deviceDelta)
    {
        _autoFit = false;
        _pan += deviceDelta;
        ClampPan();
        UpdateTransform();
    }

    /// <summary>Scrolls so the image point is visible (used after nudging off-screen).</summary>
    public void EnsureVisible(RectD r)
    {
        var (vw, vh, m) = Viewport();
        double l = r.Left * _zoom + _pan.X, t = r.Top * _zoom + _pan.Y;
        double rr = r.Right * _zoom + _pan.X, b = r.Bottom * _zoom + _pan.Y;
        var d = new Vector();
        if (rr > vw - m) d.X = vw - m - rr;
        if (l + d.X < m) d.X = m - l;
        if (b > vh - m) d.Y = vh - m - b;
        if (t + d.Y < m) d.Y = m - t;
        if (d.X != 0 || d.Y != 0) PanBy(d);
    }

    private void FitInitial()
    {
        var ext = Extents;
        var (vw, vh, m) = Viewport();
        if (vw <= 2 * m || vh <= 2 * m) return;
        double fit = Math.Min((vw - 2 * m) / ext.Width, (vh - 2 * m) / ext.Height);
        if (fit >= 1 || ext.Height < ext.Width * 2.5)
        {
            Fit();
            return;
        }
        // Tall scrolling captures: fit the width and start at the top instead of a thin sliver.
        _zoom = Clamp(Math.Min(1, (vw - 2 * m) / ext.Width), MinZoom, MaxZoom);
        _pan = new Vector(0, m - ext.Y * _zoom);
        ClampPan();
        UpdateTransform();
    }

    private (double width, double height, double margin) Viewport()
    {
        double dpi = DpiScale;
        return (ActualWidth * dpi, ActualHeight * dpi, ViewMargin * dpi);
    }

    private void ClampPan(bool center = false)
    {
        if (_doc == null) return;
        var ext = Extents;
        var (vw, vh, m) = Viewport();
        _pan = new Vector(ClampAxis(_pan.X, ext.X, ext.Width, vw, m, center), ClampAxis(_pan.Y, ext.Y, ext.Height, vh, m, center));
    }

    private double ClampAxis(double pan, int start, int length, double view, double margin, bool center)
    {
        double size = length * _zoom;
        if (center || size + 2 * margin <= view) return Math.Round((view - size) / 2 - start * _zoom);
        return Clamp(pan, view - margin - (start + length) * _zoom, margin - start * _zoom);
    }

    private void UpdateTransform()
    {
        double dpi = DpiScale;
        _deviceOrigin = ComputeDeviceOrigin();
        // Snap so (element origin + pan) is a whole device pixel: then at 100% every image pixel
        // edge lies on a device pixel edge, whatever the layout offset and monitor scale.
        _effectivePan = new Vector(
            Math.Round(_pan.X + _deviceOrigin.X) - _deviceOrigin.X,
            Math.Round(_pan.Y + _deviceOrigin.Y) - _deviceOrigin.Y);
        double s = _zoom / dpi;
        var transform = new MatrixTransform(s, 0, 0, s, _effectivePan.X / dpi, _effectivePan.Y / dpi);
        transform.Freeze();
        _content.Transform = transform;
        // Nearest-neighbour at 100% and above keeps pixels crisp; smooth filtering below.
        RenderOptions.SetBitmapScalingMode(_imageVisual, _zoom >= 1 - 1e-9 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        RedrawAdorner();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private Vector ComputeDeviceOrigin()
    {
        try
        {
            var source = PresentationSource.FromVisual(this);
            if (source?.RootVisual == null || source.CompositionTarget == null) return default;
            var p = TransformToAncestor(source.RootVisual).Transform(new Point(0, 0));
            var m = source.CompositionTarget.TransformToDevice;
            return new Vector(p.X * m.M11, p.Y * m.M22);
        }
        catch (InvalidOperationException)
        {
            return default;
        }
    }

    private void UpdateClip()
    {
        if (_doc == null || _cropPreview.HasValue || !_doc.IsCropped) _content.Clip = null;
        else
        {
            var clip = new RectangleGeometry(AnnotationRenderer.ToRect(_doc.Crop));
            clip.Freeze();
            _content.Clip = clip;
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_doc == null || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (!_viewInitialized || _autoFit)
        {
            _viewInitialized = true;
            FitInitial();
        }
        else
        {
            ClampPan();
            UpdateTransform();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Zoom is in device pixels, so 100% stays 100% on the new monitor; only the transform changes.
        if (_autoFit && _viewInitialized) FitInitial();
        else
        {
            ClampPan();
            UpdateTransform();
        }
    }

    // ---------------------------------------------------------------- visuals

    protected override int VisualChildrenCount => _children.Count;

    protected override Visual GetVisualChild(int index) => _children[index];

    protected override void OnRender(DrawingContext dc)
    {
        // A transparent fill makes the whole surface hit-testable (empty areas included).
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
    }

    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        if (e.CropChanged)
        {
            UpdateClip();
            if (_autoFit) FitInitial();
            else
            {
                ClampPan(center: true);
                UpdateTransform();
            }
            ViewChanged?.Invoke(this, EventArgs.Empty);
        }
        SyncAll();
    }

    /// <summary>Brings the visuals in line with the document: order, new, removed and changed
    /// annotations (changed = a different instance, since document instances are immutable).</summary>
    private void SyncAll()
    {
        if (_doc == null) return;
        var seen = new HashSet<int>();
        _layer.Children.Clear();
        foreach (var a in _doc.Items)
        {
            seen.Add(a.Id);
            if (!_entries.TryGetValue(a.Id, out var entry))
            {
                entry = new Entry(a, new DrawingVisual());
                _entries[a.Id] = entry;
                Draw(entry);
            }
            else if (!ReferenceEquals(entry.Source, a))
            {
                entry.Source = a;
                Draw(entry);
            }
            _layer.Children.Add(entry.Visual);
            UpdateVisibility(a.Id);
        }
        foreach (var id in new List<int>(_entries.Keys)) if (!seen.Contains(id)) _entries.Remove(id);
        RedrawAdorner();
    }

    private void Draw(Entry entry, bool forExport = false)
    {
        var a = entry.Source;
        entry.Drawing = AnnotationRenderer.Render(a, ImageSize,
            b => forExport ? _effects?.ComputeNow(b) : _effects?.Get(b, a.Id), out bool complete);
        entry.Complete = complete;
        using var dc = entry.Visual.RenderOpen();
        dc.DrawDrawing(entry.Drawing);
    }

    private void RenderPreview()
    {
        using var dc = _previewVisual.RenderOpen();
        _previewComplete = true;
        if (_preview == null) return;
        var drawing = AnnotationRenderer.Render(_preview, ImageSize, b => _effects?.Get(b, 0), out _previewComplete);
        dc.DrawDrawing(drawing);
    }

    private void RefreshIncomplete()
    {
        foreach (var e in _entries.Values) if (!e.Complete) Draw(e);
        if (!_previewComplete) RenderPreview();
    }

    private void UpdateVisibility(int id)
    {
        if (id == 0 || !_entries.TryGetValue(id, out var e)) return;
        bool hidden = id == _hiddenId || (_preview != null && _preview.Id == id);
        e.Visual.Opacity = hidden ? 0 : 1;
    }

    private static DrawingGroup BuildBaseDrawing(PixelBuffer image)
    {
        // Tiles keep every bitmap well below GPU texture limits (a scrolling capture can be
        // 30,000 px tall) and below the size where WPF silently falls back to software.
        var group = new DrawingGroup();
        for (int y = 0; y < image.Height; y += TileSize)
        {
            for (int x = 0; x < image.Width; x += TileSize)
            {
                var r = new RectI(x, y, Math.Min(TileSize, image.Width - x), Math.Min(TileSize, image.Height - y));
                var tile = r.Width == image.Width && r.Height == image.Height ? image : image.Crop(r);
                group.Children.Add(new ImageDrawing(ImageCodec.ToBitmapSource(tile), AnnotationRenderer.ToRect(r)));
            }
        }
        group.Freeze();
        return group;
    }

    // ---------------------------------------------------------------- export

    /// <summary>
    /// Renders the base image and every annotation drawing (the same frozen drawings the screen
    /// shows; no preview, no adorner) at identity scale into the crop rectangle, in horizontal
    /// strips so a 2,000 x 30,000 capture never needs one huge render target.
    /// </summary>
    public PixelBuffer Export()
    {
        if (_doc == null || _baseDrawing == null) throw new InvalidOperationException("Nothing to export.");
        var drawings = new List<Drawing>();
        foreach (var a in _doc.Items)
        {
            if (!_entries.TryGetValue(a.Id, out var entry))
            {
                entry = new Entry(a, new DrawingVisual());
                _entries[a.Id] = entry;
            }
            if (!ReferenceEquals(entry.Source, a) || !entry.Complete || entry.Drawing == null)
            {
                entry.Source = a;
                Draw(entry, forExport: true);
            }
            drawings.Add(entry.Drawing!);
        }
        var crop = _doc.Crop;
        var result = new PixelBuffer(crop.Width, crop.Height);
        int strip = (int)Math.Max(1, Math.Min(TileSize, ExportStripPixels / crop.Width));
        for (int y0 = 0; y0 < crop.Height; y0 += strip)
        {
            int h = Math.Min(strip, crop.Height - y0);
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
            using (var dc = visual.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y - y0));
                dc.DrawDrawing(_baseDrawing);
                foreach (var d in drawings) dc.DrawDrawing(d);
                dc.Pop();
            }
            var target = new RenderTargetBitmap(crop.Width, h, 96, 96, PixelFormats.Pbgra32);
            target.Render(visual);
            var bgra = new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0);
            bgra.CopyPixels(new Int32Rect(0, 0, crop.Width, h), result.Data, result.Stride, y0 * result.Stride);
        }
        return result;
    }

    // ---------------------------------------------------------------- adorner

    /// <summary>Hit radius for handles, in image pixels.</summary>
    public double HandleRadiusImage => (HandleSize / 2 + 2) / ElementScale;

    /// <summary>One element unit (DIP) in image pixels: for hit-testing tolerances.</summary>
    public double ImageUnitsPerElementUnit => 1 / ElementScale;

    public Annotation? SelectedAnnotation =>
        _preview != null && _preview.Id == _selectedId && _selectedId != 0 ? _preview : _doc?.Find(_selectedId);

    private void OnThemeChanged(object? sender, EventArgs e) => RedrawAdorner();

    public void RedrawAdorner()
    {
        using var dc = _adorner.RenderOpen();
        if (_doc == null) return;
        var accent = new SolidColorBrush(ThemeManager.Accent);
        accent.Freeze();
        DrawImageFrame(dc);
        if (_cropPreview is RectI crop) DrawCropAdorner(dc, crop, accent);
        var sel = SelectedAnnotation;
        if (sel == null || sel.Id == _hiddenId) return;
        var handles = Handles.For(sel);
        if (sel is not LineAnnotation)
        {
            var b = ElementRect(sel.Bounds);
            b.Inflate(sel is BoxAnnotation ? 0 : 3, sel is BoxAnnotation ? 0 : 3);
            var dash = new Pen(accent, 1) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) };
            dash.Freeze();
            dc.DrawRectangle(null, dash, Snap(b));
        }
        foreach (var h in handles) DrawHandle(dc, ImageToElement(h.Position), accent);
    }

    // A hairline just outside the image so it stands apart from the canvas background in both
    // themes (a dark title bar on the dark canvas, a light page on the light one). Not exported.
    private void DrawImageFrame(DrawingContext dc)
    {
        var r = Snap(ElementRect(RectD.FromRectI(Extents)));
        double px = 1 / DpiScale;
        r = new Rect(r.X - px, r.Y - px, r.Width + 2 * px, r.Height + 2 * px);
        var pen = new Pen(new SolidColorBrush(ThemeManager.GetColor("ControlStrongStrokeBrush")) { Opacity = 0.45 }, px);
        pen.Freeze();
        dc.DrawRectangle(null, pen, r);
    }

    private void DrawCropAdorner(DrawingContext dc, RectI crop, Brush accent)
    {
        var full = ElementRect(RectD.FromRectI(_doc!.ImageBounds));
        var inner = ElementRect(RectD.FromRectI(crop));
        var scrim = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0));
        scrim.Freeze();
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(inner));
        outside.Freeze();
        dc.DrawGeometry(scrim, null, outside);
        var dark = new Pen(new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)), 3);
        dark.Freeze();
        var light = new Pen(Brushes.White, 1);
        light.Freeze();
        var r = Snap(inner);
        dc.DrawRectangle(null, dark, r);
        dc.DrawRectangle(null, light, r);
        foreach (var h in Handles.ForRect(RectD.FromRectI(crop))) DrawHandle(dc, ImageToElement(h.Position), accent);
        string label = crop.Width + " × " + crop.Height;
        var ft = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var pill = new Rect(r.X, Math.Max(0, r.Y - ft.Height - 10), ft.Width + 12, ft.Height + 6);
        dc.DrawRoundedRectangle(scrim, null, pill, 4, 4);
        dc.DrawText(ft, new Point(pill.X + 6, pill.Y + 3));
    }

    private void DrawHandle(DrawingContext dc, Point p, Brush accent)
    {
        var r = Snap(new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize));
        var pen = new Pen(accent, 1);
        pen.Freeze();
        dc.DrawRectangle(Brushes.White, pen, r);
    }

    private Rect ElementRect(RectD r)
    {
        var a = ImageToElement(r.TopLeft);
        var b = ImageToElement(r.BottomRight);
        return new Rect(a, b);
    }

    // Puts 1 px lines on device pixel centres so they stay sharp at any scale.
    private Rect Snap(Rect r)
    {
        double dpi = DpiScale;
        double S(double v, double o) => (Math.Round(v * dpi + o) - o + 0.5) / dpi;
        double l = S(r.Left, _deviceOrigin.X), t = S(r.Top, _deviceOrigin.Y);
        double rr = S(r.Right, _deviceOrigin.X), b = S(r.Bottom, _deviceOrigin.Y);
        return new Rect(new Point(l, t), new Point(Math.Max(l, rr), Math.Max(t, b)));
    }

    private static double Clamp(double v, double min, double max) => v < min ? min : v > max ? max : v;
}
