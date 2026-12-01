using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using Glyphs = CrispShot.Themes.Glyphs;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CrispShot.Core.Annotations;
using CrispShot.Themes;

namespace CrispShot.Features.Editor;

internal enum EditorTool { Select, Arrow, Line, Rectangle, Ellipse, Text, Step, Highlight, Pen, Redact, Crop }

/// <summary>Static description of one tool: key, tooltip, icon, which properties it uses.</summary>
internal sealed class ToolInfo
{
    private ToolInfo(EditorTool tool, string title, Key key, string? glyph, string? iconPath, AnnotationKind? kind,
        bool usesColor = true, bool usesSize = true, bool usesFill = false, bool usesFont = false, bool usesShadow = true)
    {
        Tool = tool;
        Title = title;
        Key = key;
        Glyph = glyph;
        IconPath = iconPath;
        Kind = kind;
        UsesColor = usesColor;
        UsesSize = usesSize;
        UsesFill = usesFill;
        UsesFont = usesFont;
        UsesShadow = usesShadow;
    }

    public EditorTool Tool { get; }
    public string Title { get; }
    public Key Key { get; }
    public string? Glyph { get; }
    /// <summary>Path data on a 16 px grid, drawn as a 1 px outline, for tools without a fitting glyph.</summary>
    public string? IconPath { get; }
    public AnnotationKind? Kind { get; }
    public bool UsesColor { get; }
    public bool UsesSize { get; }
    public bool UsesFill { get; }
    public bool UsesFont { get; }
    public bool UsesShadow { get; }
    public string KeyText => Key.ToString();
    public string ToolTip => Title + " (" + KeyText + ")";
    /// <summary>Settings key for the remembered colour and size.</summary>
    public string MemoryKey => Tool.ToString().ToLowerInvariant();

    public static readonly IReadOnlyList<ToolInfo> All = new[]
    {
        new ToolInfo(EditorTool.Select, "Select", Key.V, null, "M4.5,1.5 L4.5,13 L7.3,10.4 L9.4,14.6 L11.2,13.7 L9.2,9.6 L12.8,9.3 Z", null,
            usesColor: false, usesSize: false, usesShadow: false),
        new ToolInfo(EditorTool.Arrow, "Arrow", Key.A, null, "M2.5,13.5 L12.5,3.5 M6.5,2.5 L13.5,2.5 L13.5,9.5", AnnotationKind.Arrow),
        new ToolInfo(EditorTool.Line, "Line", Key.L, null, "M2.5,13.5 L13.5,2.5", AnnotationKind.Line),
        new ToolInfo(EditorTool.Rectangle, "Rectangle", Key.R, Glyphs.Rectangle, null, AnnotationKind.Rectangle, usesFill: true),
        new ToolInfo(EditorTool.Ellipse, "Ellipse", Key.O, Glyphs.Ellipse, null, AnnotationKind.Ellipse, usesFill: true),
        new ToolInfo(EditorTool.Text, "Text", Key.T, Glyphs.Font, null, AnnotationKind.Text, usesSize: false, usesFill: true, usesFont: true),
        new ToolInfo(EditorTool.Step, "Step number", Key.N, null,
            "M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 Z M6.5,6 L8.5,4.5 L8.5,11.5 M6.5,11.5 L10.5,11.5", AnnotationKind.Step),
        new ToolInfo(EditorTool.Highlight, "Highlighter", Key.H, Glyphs.Highlight, null, AnnotationKind.Highlight,
            usesSize: false, usesShadow: false),
        // The Pen glyph reads as a marker next to the highlighter; a freehand stroke is clearer.
        new ToolInfo(EditorTool.Pen, "Pen", Key.P, null, "M2.5,12.5 C3.5,6.5 5.5,3.5 7,6.5 C8.5,9.5 9,12.5 11,9.5 C12,8 12.8,6 13.5,3.5", AnnotationKind.Pen),
        new ToolInfo(EditorTool.Redact, "Blur or redact", Key.B, null,
            "M1.5,1.5 L14.5,1.5 L14.5,14.5 L1.5,14.5 Z M5.5,1.5 L5.5,14.5 M10.5,1.5 L10.5,14.5 M1.5,5.5 L14.5,5.5 M1.5,10.5 L14.5,10.5",
            AnnotationKind.Redact, usesSize: false, usesShadow: false),
        new ToolInfo(EditorTool.Crop, "Crop", Key.C, Glyphs.Crop, null, null, usesColor: false, usesSize: false, usesShadow: false),
    };

    public static ToolInfo For(EditorTool tool) => All[(int)tool];

    public static ToolInfo? ForKind(AnnotationKind kind)
    {
        foreach (var t in All) if (t.Kind == kind) return t;
        return null;
    }

    /// <summary>The colour a tool starts with before the user picks one.</summary>
    public uint DefaultColor => Tool switch
    {
        EditorTool.Highlight => AnnotationMetrics.Yellow,
        EditorTool.Redact => AnnotationMetrics.Black,
        _ => AnnotationMetrics.Red,
    };

    /// <summary>The button content: a glyph string, or a small vector icon whose stroke follows
    /// the button's text colour (so the checked state turns it to the on-accent colour).</summary>
    public object CreateIcon()
    {
        if (Glyph != null) return Glyph;
        var path = new Path
        {
            Data = Geometry.Parse(IconPath),
            Width = 16,
            Height = 16,
            Stretch = Stretch.None,
            StrokeThickness = 1,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            SnapsToDevicePixels = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        path.SetBinding(Shape.StrokeProperty, new Binding
        {
            Path = new PropertyPath(TextElement.ForegroundProperty),
            RelativeSource = RelativeSource.Self,
        });
        return path;
    }
}
