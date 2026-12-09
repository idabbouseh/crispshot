using System.Collections.Generic;
using CrispShot.Core.Annotations;
using CrispShot.Core.Settings;
using CrispShot.Shell;

namespace CrispShot.Features.Editor;

/// <summary>What the properties strip shows and new annotations get.</summary>
internal sealed class ToolStyle
{
    public uint Color { get; set; } = AnnotationMetrics.Red;
    public int Size { get; set; } = AnnotationMetrics.DefaultSize;
    public double FontSize { get; set; } = AnnotationMetrics.DefaultFontSize;
    public bool Filled { get; set; }

    public ToolStyle Copy() => (ToolStyle)MemberwiseClone();

    public bool SameAs(ToolStyle other) =>
        Color == other.Color && Size == other.Size && FontSize.Equals(other.FontSize) && Filled == other.Filled;

    public static ToolStyle Of(Annotation a) => new ToolStyle
    {
        Color = a.Color,
        Size = a.Size,
        FontSize = a is TextAnnotation t ? t.FontSize : AnnotationMetrics.DefaultFontSize,
        Filled = a switch
        {
            RectangleAnnotation r => r.Filled,
            EllipseAnnotation e => e.Filled,
            TextAnnotation text => text.Filled,
            _ => false,
        },
    };
}

/// <summary>The remembered colour and size per tool (Editor.Tools in settings), plus the global
/// shadow and redaction choices. Works without settings (in-memory) for off-screen use.</summary>
internal sealed class ToolMemory
{
    private readonly AppServices? _services;
    private readonly Dictionary<string, ToolStyle> _local = new Dictionary<string, ToolStyle>();
    private bool _shadow = true;
    private RedactMode _redactMode = RedactMode.Pixelate;

    public ToolMemory(AppServices? services) => _services = services;

    public bool Shadow
    {
        get => _services?.Settings.Editor.Shadow ?? _shadow;
        set
        {
            _shadow = value;
            _services?.Store.Update(s => s.Editor.Shadow = value);
        }
    }

    public RedactMode RedactMode
    {
        get => _services?.Settings.Editor.RedactMode ?? _redactMode;
        set
        {
            _redactMode = value;
            _services?.Store.Update(s => s.Editor.RedactMode = value);
        }
    }

    /// <summary>The tool used last, for "Start with tool: The last tool I used". Crop is not
    /// remembered (the editor never opens on it); an unchanged value is not written again.</summary>
    public string? LastTool
    {
        get => _services?.Settings.Editor.LastTool;
        set
        {
            if (_services == null || !EditorStartup.IsStartable(value)) return;
            if (string.Equals(_services.Settings.Editor.LastTool, value, System.StringComparison.Ordinal)) return;
            _services.Store.UpdateQuietly(s => s.Editor.LastTool = value!);
        }
    }

    /// <summary>Uses a style for this editor only, without writing it to the remembered style.</summary>
    public void SetForSession(ToolInfo tool, ToolStyle style) => _local[tool.MemoryKey] = style.Copy();

    public ToolStyle Get(ToolInfo tool)
    {
        if (_local.TryGetValue(tool.MemoryKey, out var cached)) return cached.Copy();
        var style = Stored(tool);
        _local[tool.MemoryKey] = style.Copy();
        return style;
    }

    /// <summary>Applies a change the user made in the strip: to this editor's style, and to the
    /// remembered style. Only the changed field reaches the remembered style, so a start colour or
    /// size (used for this editor only) is not saved by changing something else.</summary>
    public ToolStyle Change(ToolInfo tool, System.Action<ToolStyle> change)
    {
        var current = Get(tool);
        change(current);
        _local[tool.MemoryKey] = current.Copy();
        if (_services != null)
        {
            var remembered = Stored(tool);
            change(remembered);
            Persist(tool, remembered);
        }
        return current;
    }

    /// <summary>The remembered style from settings (or the tool's defaults), ignoring this editor.</summary>
    private ToolStyle Stored(ToolInfo tool)
    {
        var style = new ToolStyle { Color = tool.DefaultColor };
        if (_services != null && _services.Settings.Editor.Tools.TryGetValue(tool.MemoryKey, out var m) && m != null)
        {
            if (AnnotationMetrics.TryParseHex(m.Color, out uint c)) style.Color = c;
            style.Size = AnnotationMetrics.ClampSize(m.Size);
            if (m.FontSize > 0) style.FontSize = AnnotationMetrics.ClampFontSize(m.FontSize);
            style.Filled = m.Filled;
        }
        return style;
    }

    private void Persist(ToolInfo tool, ToolStyle style)
    {
        if (_services == null) return;
        var memory = new EditorToolMemory
        {
            Color = AnnotationMetrics.ToHex(style.Color),
            Size = style.Size,
            FontSize = (int)System.Math.Round(style.FontSize),
            Filled = style.Filled,
        };
        _services.Store.Update(s => s.Editor.Tools[tool.MemoryKey] = memory);
    }
}
