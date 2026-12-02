using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using CrispShot.Core.Geometry;
using CrispShot.Core.Imaging;
using CrispShot.Core.Selection;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Features.Overlay;

/// <summary>One laid-out hint bar entry, in screen pixels.</summary>
internal sealed class HintBox
{
    public HintBox(HintItem item, RectI bounds, RectI keyBounds, RectI labelBounds)
    {
        Item = item;
        Bounds = bounds;
        KeyBounds = keyBounds;
        LabelBounds = labelBounds;
    }

    public HintItem Item { get; }
    public RectI Bounds { get; }
    public RectI KeyBounds { get; }
    public RectI LabelBounds { get; }
}

/// <summary>Where every decoration of an <see cref="OverlayState"/> goes, in screen pixels. Computed
/// once per state and used both to draw and to work out what to repaint.</summary>
internal sealed class OverlayFrame
{
    public RectI Highlight { get; set; }
    /// <summary>Outside edge of the border (hairline + accent), clipped to the virtual screen.</summary>
    public RectI BorderOuter { get; set; }
    public List<RectI> Handles { get; } = new List<RectI>();
    public RectI SizeLabel { get; set; }
    public string SizeText { get; set; } = "";
    public float SizeFontPx { get; set; }
    public RectI Magnifier { get; set; }
    public RectI MagnifierGrid { get; set; }
    public int MagnifierCell { get; set; }
    public RectI MagnifierInfo { get; set; }
    /// <summary>The readout's text and swatch colours (null without a magnifier).</summary>
    public MagnifierReadout? Readout { get; set; }
    public uint MagnifierColor { get; set; }
    public float MagnifierFontPx { get; set; }
    /// <summary>Inside <see cref="MagnifierInfo"/>: the two text lines and the swatch.</summary>
    public RectI ReadoutLine1 { get; set; }
    public RectI ReadoutLine2 { get; set; }
    public RectI ReadoutSwatch { get; set; }
    public PointI Cursor { get; set; }
    public RectI HintBar { get; set; }
    public List<HintBox> Hints { get; } = new List<HintBox>();
    public float HintFontPx { get; set; }
    public float HintKeyFontPx { get; set; }

    /// <summary>Every rectangle a decoration covers (without the highlight itself).</summary>
    public IEnumerable<RectI> DecorationRects()
    {
        foreach (var h in Handles) yield return h.Inflate(2, 2);
        if (!SizeLabel.IsEmpty) yield return SizeLabel.Inflate(1, 1);
        if (!Magnifier.IsEmpty) yield return Magnifier.Inflate(2, 2);
        if (!HintBar.IsEmpty) yield return HintBar.Inflate(1, 1);
    }
}

/// <summary>
/// Draws the overlay (PLAN 5.2) as a pure function of an <see cref="OverlayState"/>: BitBlt the
/// dimmed frozen screen, BitBlt the bright original inside the highlight, then the decorations
/// with GDI+. Works on any <c>Graphics</c> (the form's buffered paint or an off-screen bitmap).
/// Caches fonts and brushes; one instance per thread (the UI thread), disposed with the module.
/// </summary>
internal sealed class OverlayRenderer : IDisposable
{
    /// <summary>Hairline plus accent border, drawn outside the highlight.</summary>
    public const int BorderThickness = 3;
    public const int MagnifierCells = 15;
    private const double MagnifierCellDip = 8;
    private const string FontName = "Segoe UI";

    private static readonly Color PillBack = Color.FromArgb(0xE0, 0x1C, 0x1C, 0x1C);
    private static readonly Color PillText = Color.White;
    private static readonly Color PillTextSecondary = Color.FromArgb(0xFF, 0xC5, 0xC5, 0xC5);
    private static readonly Color Hairline = Color.FromArgb(0xC0, 0x00, 0x00, 0x00);
    private static readonly Color KeyCapBack = Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF);
    private static readonly Color GridLine = Color.FromArgb(0x30, 0x00, 0x00, 0x00);

    private readonly Dictionary<int, Font> _fonts = new Dictionary<int, Font>();
    private readonly Dictionary<string, SizeF> _measured = new Dictionary<string, SizeF>(StringComparer.Ordinal);
    private readonly StringFormat _format;
    private readonly Bitmap _measureBitmap;
    private readonly Graphics _measureGraphics;
    private readonly SolidBrush _brush = new SolidBrush(Color.Black);
    private bool _disposed;

    public OverlayRenderer()
    {
        _format = (StringFormat)StringFormat.GenericTypographic.Clone();
        _format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        _measureBitmap = new Bitmap(1, 1, PixelFormat.Format32bppRgb);
        _measureGraphics = Graphics.FromImage(_measureBitmap);
        _measureGraphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    public OverlayFrame Compute(OverlayState state, OverlaySurface surface)
    {
        var layout = state.Layout;
        var frame = new OverlayFrame { Highlight = state.Highlight, Cursor = state.Cursor };
        var hl = state.Highlight;
        if (!hl.IsEmpty)
        {
            frame.BorderOuter = hl.Inflate(BorderThickness, BorderThickness).Intersect(layout.VirtualBounds);
            var monitor = layout.MonitorAt(hl.Location);
            if (state.ShowHandles)
            {
                int size = monitor.Px(8);
                foreach (var h in SelectionHandles.All) frame.Handles.Add(SelectionHandles.HandleRect(hl, h, size));
            }
            if (state.ShowSizeLabel)
            {
                frame.SizeText = OverlayText.Size(hl.Width, hl.Height);
                frame.SizeFontPx = (float)(12 * monitor.Scale);
                var text = Measure(frame.SizeText, frame.SizeFontPx, false);
                var size = new SizeI((int)Math.Ceiling(text.Width) + 2 * monitor.Px(8), monitor.Px(24));
                frame.SizeLabel = OverlayPlacement.SizeLabel(hl, size, monitor.Bounds, monitor.Px(6));
            }
        }
        if (state.ShowMagnifier) LayoutMagnifier(state, surface, frame);
        if (state.Hints.Count > 0) LayoutHints(state, frame);
        return frame;
    }

    /// <summary>
    /// Draws the part of the overlay inside <paramref name="clip"/> (screen pixels).
    /// <paramref name="origin"/> is the screen point at the graphics' (0,0): the form's top-left,
    /// or the top-left of an off-screen bitmap.
    /// </summary>
    public void Render(Graphics g, OverlayState state, OverlayFrame frame, OverlaySurface surface, RectI clip, PointI origin)
    {
        clip = clip.Intersect(surface.Bounds);
        if (clip.IsEmpty) return;
        DrawBackground(g, frame.Highlight, surface, clip, origin);

        var saved = g.Save();
        try
        {
            g.TranslateTransform(-origin.X, -origin.Y);
            g.SetClip(ToRect(clip));
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            if (!frame.BorderOuter.IsEmpty) DrawBorder(g, frame.BorderOuter, state.Colors.Accent, clip);
            if (frame.Handles.Count > 0) DrawHandles(g, frame, state.Colors.Accent);
            if (!frame.SizeLabel.IsEmpty && frame.SizeLabel.IntersectsWith(clip)) DrawSizeLabel(g, frame);
            if (!frame.Magnifier.IsEmpty && frame.Magnifier.Inflate(2, 2).IntersectsWith(clip)) DrawMagnifier(g, frame, surface);
            if (!frame.HintBar.IsEmpty && frame.HintBar.IntersectsWith(clip)) DrawHints(g, frame, state.Colors);
        }
        finally
        {
            g.Restore(saved);
        }
    }

    /// <summary>What has to be repainted when the overlay goes from one frame to the next.</summary>
    public static List<RectI> Dirty(OverlayFrame? before, OverlayFrame after, RectI bounds)
    {
        var rects = new List<RectI>();
        if (before == null)
        {
            rects.Add(bounds);
            return rects;
        }
        rects.AddRange(DirtyRegion.ForHighlightChange(before.Highlight, after.Highlight, BorderThickness + 1));
        bool decorationsChanged = before.Cursor != after.Cursor || before.Highlight != after.Highlight ||
            before.SizeText != after.SizeText || before.HintBar != after.HintBar || before.Handles.Count != after.Handles.Count ||
            before.Readout?.ColorText != after.Readout?.ColorText ||
            HintsDiffer(before, after);
        if (decorationsChanged)
        {
            rects.AddRange(before.DecorationRects());
            rects.AddRange(after.DecorationRects());
        }
        var clipped = new List<RectI>();
        foreach (var r in DirtyRegion.Coalesce(rects))
        {
            var c = r.Intersect(bounds);
            if (!c.IsEmpty) clipped.Add(c);
        }
        return clipped;
    }

    /// <summary>Renders the area (default: everything) into a new opaque image.</summary>
    public PixelBuffer RenderToBuffer(OverlayState state, OverlaySurface surface, RectI? area = null)
    {
        var rect = (area ?? surface.Bounds).Intersect(surface.Bounds);
        if (rect.IsEmpty) throw new ArgumentException("The area is outside the overlay.", nameof(area));
        var frame = Compute(state, surface);
        using var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bitmap))
            Render(g, state, frame, surface, rect, rect.Location);
        var buffer = ImageCodec.FromBitmap(bitmap);
        ImageOps.MakeOpaque(buffer);
        return buffer;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var f in _fonts.Values) f.Dispose();
        _fonts.Clear();
        _brush.Dispose();
        _measureGraphics.Dispose();
        _measureBitmap.Dispose();
        _format.Dispose();
    }

    private static bool HintsDiffer(OverlayFrame a, OverlayFrame b)
    {
        if (a.Hints.Count != b.Hints.Count) return true;
        for (int i = 0; i < a.Hints.Count; i++)
        {
            if (a.Hints[i].Item.IsActive != b.Hints[i].Item.IsActive || a.Hints[i].Item.Label != b.Hints[i].Item.Label) return true;
        }
        return false;
    }

    // The frozen screen: dimmed everywhere, bright inside the highlight. GetHdc ignores the GDI+
    // world transform (a buffered paint translates by the clip origin), so the device offset is
    // read from the transform and applied by hand.
    private static void DrawBackground(Graphics g, RectI highlight, OverlaySurface surface, RectI clip, PointI origin)
    {
        int dx, dy;
        using (var m = g.Transform)
        {
            dx = (int)Math.Round(m.OffsetX) - origin.X;
            dy = (int)Math.Round(m.OffsetY) - origin.Y;
        }
        IntPtr hdc = g.GetHdc();
        try
        {
            Blit(hdc, surface.DimDc, clip, surface.Bounds, dx, dy);
            var bright = highlight.Intersect(clip);
            if (!bright.IsEmpty) Blit(hdc, surface.BrightDc, bright, surface.Bounds, dx, dy);
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }
    }

    private static void Blit(IntPtr hdc, IntPtr source, RectI screen, RectI sourceBounds, int dx, int dy)
    {
        if (!Gdi32.BitBlt(hdc, screen.X + dx, screen.Y + dy, screen.Width, screen.Height,
                source, screen.X - sourceBounds.X, screen.Y - sourceBounds.Y, NativeConstants.SRCCOPY))
            Log.Warn("Overlay BitBlt failed for " + screen + ".");
    }

    private void DrawBorder(Graphics g, RectI outer, Color accent, RectI clip)
    {
        _brush.Color = Hairline;
        FillFrame(g, _brush, outer, 1, clip);
        _brush.Color = accent;
        FillFrame(g, _brush, outer.Inflate(-1, -1), 2, clip);
    }

    private static void FillFrame(Graphics g, Brush brush, RectI r, int t, RectI clip)
    {
        if (r.IsEmpty) return;
        var bands = DirtyRegion.Subtract(r, r.Inflate(-t, -t));
        foreach (var band in bands)
        {
            if (band.IntersectsWith(clip)) g.FillRectangle(brush, band.X, band.Y, band.Width, band.Height);
        }
    }

    private void DrawHandles(Graphics g, OverlayFrame frame, Color accent)
    {
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(accent, Math.Max(1.5f, frame.Handles[0].Width / 4f));
        _brush.Color = Color.White;
        foreach (var h in frame.Handles)
        {
            g.FillEllipse(_brush, h.X, h.Y, h.Width, h.Height);
            g.DrawEllipse(pen, h.X, h.Y, h.Width, h.Height);
        }
        g.SmoothingMode = oldMode;
    }

    private void DrawSizeLabel(Graphics g, OverlayFrame frame)
    {
        FillPill(g, frame.SizeLabel, PillBack, frame.SizeLabel.Height / 2f);
        DrawCentred(g, frame.SizeText, frame.SizeFontPx, false, PillText, frame.SizeLabel);
    }

    private void LayoutMagnifier(OverlayState state, OverlaySurface surface, OverlayFrame frame)
    {
        var monitor = state.Layout.MonitorAt(state.Cursor);
        int cell = monitor.Px(MagnifierCellDip);
        int gridSize = MagnifierCells * cell + 1;
        uint color = surface.PixelAt(state.Cursor) ?? 0xFF000000;
        frame.MagnifierColor = color;
        frame.MagnifierCell = cell;
        frame.MagnifierFontPx = (float)(12 * monitor.Scale);
        var readout = MagnifierReadout.For(state.Cursor, color, state.ColorCopied);
        frame.Readout = readout;
        // Two lines: "X 1234  Y 567", then [swatch] "#RRGGBB"  "H copies colour" (secondary).
        int pad = monitor.Px(8), vpad = monitor.Px(4), lineHeight = monitor.Px(18);
        int swatch = monitor.Px(12), swatchGap = monitor.Px(6), hintGap = monitor.Px(10);
        int line1 = (int)Math.Ceiling(Measure(readout.Coordinates, frame.MagnifierFontPx, false).Width);
        int colorWidth = (int)Math.Ceiling(Measure(readout.ColorText, frame.MagnifierFontPx, false).Width);
        int hintWidth = readout.Hint.Length == 0 ? 0 : (int)Math.Ceiling(Measure(readout.Hint, frame.MagnifierFontPx, false).Width) + hintGap;
        int line2 = swatch + swatchGap + colorWidth + hintWidth;
        int infoWidth = Math.Max(line1, line2) + 2 * pad;
        int infoHeight = 2 * lineHeight + 2 * vpad;
        int width = Math.Max(gridSize, infoWidth);
        int gap = monitor.Px(4);
        var block = OverlayPlacement.Magnifier(state.Cursor, new SizeI(width, gridSize + gap + infoHeight), monitor.Bounds, monitor.Px(20));
        frame.Magnifier = block;
        frame.MagnifierGrid = new RectI(block.X + (width - gridSize) / 2, block.Y, gridSize, gridSize);
        var info = new RectI(block.X + (width - infoWidth) / 2, block.Y + gridSize + gap, infoWidth, infoHeight);
        frame.MagnifierInfo = info;
        frame.ReadoutLine1 = new RectI(info.X + pad, info.Y + vpad, info.Width - 2 * pad, lineHeight);
        frame.ReadoutLine2 = new RectI(info.X + pad, info.Y + vpad + lineHeight, info.Width - 2 * pad, lineHeight);
        frame.ReadoutSwatch = new RectI(info.X + pad, frame.ReadoutLine2.Y + (lineHeight - swatch) / 2, swatch, swatch);
    }

    private void DrawMagnifier(Graphics g, OverlayFrame frame, OverlaySurface surface)
    {
        var grid = frame.MagnifierGrid;
        int cell = frame.MagnifierCell;
        int half = MagnifierCells / 2;
        var oldSmoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.None;
        // Hairline and white frame around the grid so it reads on any content.
        _brush.Color = Hairline;
        g.FillRectangle(_brush, grid.X - 2, grid.Y - 2, grid.Width + 4, grid.Height + 4);
        _brush.Color = Color.White;
        g.FillRectangle(_brush, grid.X - 1, grid.Y - 1, grid.Width + 2, grid.Height + 2);
        for (int row = 0; row < MagnifierCells; row++)
        {
            for (int col = 0; col < MagnifierCells; col++)
            {
                var p = new PointI(frame.Cursor.X + col - half, frame.Cursor.Y + row - half);
                uint argb = surface.PixelAt(p) ?? 0xFF202020;
                _brush.Color = Color.FromArgb(unchecked((int)(argb | 0xFF000000)));
                g.FillRectangle(_brush, grid.X + col * cell, grid.Y + row * cell, cell + 1, cell + 1);
            }
        }
        using (var pen = new Pen(GridLine, 1))
        {
            for (int i = 0; i <= MagnifierCells; i++)
            {
                int x = grid.X + i * cell, y = grid.Y + i * cell;
                g.DrawLine(pen, x, grid.Y, x, grid.Y + MagnifierCells * cell);
                g.DrawLine(pen, grid.X, y, grid.X + MagnifierCells * cell, y);
            }
        }
        // The centre pixel: black and white outline so it shows on light and dark pixels.
        int cx = grid.X + half * cell, cy = grid.Y + half * cell;
        using (var black = new Pen(Color.Black, 1))
        using (var white = new Pen(Color.White, 1))
        {
            g.DrawRectangle(black, cx - 1, cy - 1, cell + 2, cell + 2);
            g.DrawRectangle(white, cx, cy, cell, cell);
        }
        g.SmoothingMode = oldSmoothing;

        var info = frame.MagnifierInfo;
        var readout = frame.Readout;
        if (readout == null) return;
        FillPill(g, info, PillBack, Math.Min(info.Height / 2f, frame.MagnifierFontPx * 0.75f));
        DrawCentred(g, readout.Coordinates, frame.MagnifierFontPx, false, PillText, frame.ReadoutLine1, alignLeft: true);
        // The swatch with a 1 px outline that contrasts with its colour.
        var sw = frame.ReadoutSwatch;
        g.SmoothingMode = SmoothingMode.None;
        _brush.Color = Color.FromArgb(unchecked((int)readout.SwatchOutline));
        g.FillRectangle(_brush, sw.X - 1, sw.Y - 1, sw.Width + 2, sw.Height + 2);
        _brush.Color = Color.FromArgb(unchecked((int)readout.Swatch));
        g.FillRectangle(_brush, sw.X, sw.Y, sw.Width, sw.Height);
        g.SmoothingMode = oldSmoothing;
        var line2 = frame.ReadoutLine2;
        int textX = sw.Right + Math.Max(1, (int)Math.Round(frame.MagnifierFontPx / 2));
        DrawCentred(g, readout.ColorText, frame.MagnifierFontPx, false, PillText, RectI.FromLTRB(textX, line2.Top, line2.Right, line2.Bottom), alignLeft: true);
        if (readout.Hint.Length > 0)
        {
            int hintX = line2.Right - (int)Math.Ceiling(Measure(readout.Hint, frame.MagnifierFontPx, false).Width);
            DrawCentred(g, readout.Hint, frame.MagnifierFontPx, false, PillTextSecondary, RectI.FromLTRB(hintX, line2.Top, line2.Right, line2.Bottom), alignLeft: true);
        }
    }

    private void LayoutHints(OverlayState state, OverlayFrame frame)
    {
        var monitor = state.Layout.MonitorAt(state.Cursor);
        frame.HintFontPx = (float)(12 * monitor.Scale);
        frame.HintKeyFontPx = (float)(11 * monitor.Scale);
        int pad = monitor.Px(4), itemHeight = monitor.Px(28), itemPad = monitor.Px(10), keyGap = monitor.Px(6);
        int keyHeight = monitor.Px(18), keyMin = monitor.Px(18), keyPad = monitor.Px(5), spacing = monitor.Px(2);

        var widths = new List<(int item, int key, int label)>();
        int total = 2 * pad;
        foreach (var hint in state.Hints)
        {
            int label = (int)Math.Ceiling(Measure(hint.Label, frame.HintFontPx, false).Width);
            int key = hint.Key.Length == 0 ? 0 : Math.Max(keyMin, (int)Math.Ceiling(Measure(hint.Key, frame.HintKeyFontPx, true).Width) + 2 * keyPad);
            int item = 2 * itemPad + label + (key > 0 ? key + keyGap : 0);
            widths.Add((item, key, label));
            total += item;
        }
        total += spacing * Math.Max(0, state.Hints.Count - 1);
        var bar = OverlayPlacement.HintBar(new SizeI(total, itemHeight + 2 * pad), monitor.Bounds, monitor.Px(24), state.Cursor, frame.Magnifier);
        frame.HintBar = bar;
        int x = bar.X + pad;
        for (int i = 0; i < state.Hints.Count; i++)
        {
            var (item, key, label) = widths[i];
            var itemRect = new RectI(x, bar.Y + pad, item, itemHeight);
            int cx = x + itemPad;
            var keyRect = RectI.Empty;
            if (key > 0)
            {
                keyRect = new RectI(cx, itemRect.Y + (itemHeight - keyHeight) / 2, key, keyHeight);
                cx += key + keyGap;
            }
            frame.Hints.Add(new HintBox(state.Hints[i], itemRect, keyRect, new RectI(cx, itemRect.Y, label, itemHeight)));
            x += item + spacing;
        }
    }

    private void DrawHints(Graphics g, OverlayFrame frame, OverlayColors colors)
    {
        FillPill(g, frame.HintBar, PillBack, frame.HintBar.Height / 2f);
        foreach (var box in frame.Hints)
        {
            bool active = box.Item.IsActive;
            if (active) FillPill(g, box.Bounds, colors.Accent, box.Bounds.Height / 2f);
            var text = active ? colors.TextOnAccent : box.Item.Mode.HasValue ? PillText : PillTextSecondary;
            if (!box.KeyBounds.IsEmpty)
            {
                var keyBack = active ? Color.FromArgb(0x40, colors.TextOnAccent) : KeyCapBack;
                FillPill(g, box.KeyBounds, keyBack, Math.Max(2f, frame.HintKeyFontPx / 3f));
                DrawCentred(g, box.Item.Key, frame.HintKeyFontPx, true, text, box.KeyBounds);
            }
            DrawCentred(g, box.Item.Label, frame.HintFontPx, false, text, box.LabelBounds, alignLeft: true);
        }
    }

    private void FillPill(Graphics g, RectI r, Color color, float radius)
    {
        var oldMode = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _brush.Color = color;
        using (var path = RoundedRect(r, radius)) g.FillPath(_brush, path);
        g.SmoothingMode = oldMode;
    }

    private static GraphicsPath RoundedRect(RectI r, float radius)
    {
        float d = Math.Min(2 * radius, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        if (d < 1)
        {
            path.AddRectangle(ToRect(r));
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private void DrawCentred(Graphics g, string text, float fontPx, bool bold, Color color, RectI area, bool alignLeft = false)
    {
        var font = GetFont(fontPx, bold);
        var size = Measure(text, fontPx, bold);
        float x = alignLeft ? area.X : area.X + (area.Width - size.Width) / 2f;
        float y = area.Y + (area.Height - size.Height) / 2f;
        _brush.Color = color;
        g.DrawString(text, font, _brush, x, y, _format);
    }

    private SizeF Measure(string text, float fontPx, bool bold)
    {
        string key = (bold ? "b" : "r") + ((int)Math.Round(fontPx * 4)).ToString() + "|" + text;
        if (_measured.TryGetValue(key, out var size)) return size;
        size = _measureGraphics.MeasureString(text, GetFont(fontPx, bold), new PointF(0, 0), _format);
        // Typographic measurement of digits can be a hair short; never trust a zero height.
        if (size.Height <= 0) size = new SizeF(size.Width, fontPx * 1.33f);
        if (_measured.Count > 512) _measured.Clear();
        _measured[key] = size;
        return size;
    }

    private Font GetFont(float px, bool bold)
    {
        int key = (int)Math.Round(px * 4) * 2 + (bold ? 1 : 0);
        if (!_fonts.TryGetValue(key, out var font))
        {
            font = new Font(FontName, Math.Max(1f, px), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            _fonts[key] = font;
        }
        return font;
    }

    private static Rectangle ToRect(RectI r) => new Rectangle(r.X, r.Y, r.Width, r.Height);
}
