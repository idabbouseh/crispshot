using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>Small factory for themed elements built in code. Colours are always resource
/// references so a theme switch restyles open windows live.</summary>
internal static class Ui
{
    public static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }

    public static TextBlock Icon(string glyph, string? brush = null)
    {
        var block = new TextBlock { Text = glyph };
        block.SetResourceReference(FrameworkElement.StyleProperty, "IconTextStyle");
        if (brush != null) block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }

    public static Border Card(UIElement child)
    {
        var card = new Border { Child = child };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
        return card;
    }

    public static Button Button(string text, string? glyph = null, string? style = null)
    {
        var button = new Button();
        if (style != null) button.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (glyph == null)
        {
            button.Content = text;
        }
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Icon(glyph);
            icon.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            button.Content = row;
        }
        AutomationProperties.SetName(button, text);
        return button;
    }

    public static CheckBox Switch(string automationName)
    {
        var toggle = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
        toggle.SetResourceReference(FrameworkElement.StyleProperty, "ToggleSwitchStyle");
        AutomationProperties.SetName(toggle, automationName);
        return toggle;
    }

    public static KeyCaps KeyCaps(string keys) => new KeyCaps { Keys = keys };

    /// <summary>A Windows 11 settings row: optional glyph, title and description on the left, the control on the right.</summary>
    public static Grid Row(string title, string description, UIElement? control, string? glyph = null)
    {
        var grid = new Grid { MinHeight = 36 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (glyph != null)
        {
            var icon = Icon(glyph);
            icon.Margin = new Thickness(4, 0, 16, 0);
            icon.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(icon);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        text.Children.Add(Text(title, "BodyTextStyle"));
        if (!string.IsNullOrEmpty(description)) text.Children.Add(Text(description, "CaptionSecondaryTextStyle"));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        if (control is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(fe, 2);
            grid.Children.Add(fe);
        }
        return grid;
    }

    public static Thickness CardGap => new Thickness(0, 0, 0, 4);
}
