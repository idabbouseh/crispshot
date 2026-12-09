using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CrispShot.Themes;

/// <summary>The round colour chip used for the editor's colour swatches and the matching
/// settings control: a filled circle with an accent ring when checked.</summary>
internal static class Swatches
{
    private static ControlTemplate? _swatchTemplate;

    public static ControlTemplate Template()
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
        chip.SetValue(Shape.FillProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        chip.SetValue(Shape.StrokeThicknessProperty, 1.0);
        chip.SetResourceReference(Shape.StrokeProperty, "ControlStrongStrokeBrush");
        root.AppendChild(ring);
        root.AppendChild(chip);
        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = root };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("ControlStrongStrokeBrush"), "Ring"));
        var check = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        check.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension("AccentBrush"), "Ring"));
        template.Triggers.Add(hover);
        template.Triggers.Add(check);
        template.Seal();
        _swatchTemplate = template;
        return template;
    }

    /// <summary>An opaque, frozen brush for a 0xAARRGGBB colour.</summary>
    public static Brush Brush(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb(0xFF, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }
}
