using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CrispShot.Core.Hotkeys;
using CrispShot.Features.Settings;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Home;

/// <summary>
/// The main window's left column: large buttons for the main actions with their shortcuts, a
/// compact list of the other actions, and Change shortcuts, Settings and the captures folder at
/// the bottom. Rebuilt when shortcuts change.
/// </summary>
internal sealed class HomeSidebar : Grid
{
    public const double SidebarWidth = 328;
    public const double LargeHeight = 56;
    public const double CompactHeight = 36;

    /// <summary>The large buttons, in this order; Capture region is the primary (accent) one.</summary>
    public static readonly string[] LargeIds =
    {
        ActionIds.CaptureRegion, ActionIds.CaptureWindow, ActionIds.CaptureFullScreen,
        ActionIds.CaptureScroll, ActionIds.Record, ActionIds.GrabText, ActionIds.GuideStart,
    };

    /// <summary>The compact list; other Capture and Tools actions from features follow these.</summary>
    public static readonly string[] CompactIds =
    {
        ActionIds.OpenImage, ActionIds.GuideOpen, ActionIds.EditClipboard, ActionIds.PinClipboard, ActionIds.CaptureRegionEdit,
    };

    private readonly AppServices _services;
    private readonly Action<string> _run;
    private readonly StackPanel _large = new StackPanel();
    private readonly StackPanel _compact = new StackPanel();

    public HomeSidebar(AppServices services, Action<string> run, Action changeShortcuts)
    {
        _services = services;
        _run = run;
        Width = SidebarWidth;
        SetResourceReference(BackgroundProperty, "SurfaceAltBrush");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var actions = new StackPanel { Margin = new Thickness(12, 12, 12, 8) };
        AutomationProperties.SetName(_large, "Capture");
        actions.Children.Add(_large);
        var more = Ui.Text("More", "CaptionSecondaryTextStyle");
        more.Margin = new Thickness(4, 12, 0, 4);
        actions.Children.Add(more);
        AutomationProperties.SetName(_compact, "More actions");
        actions.Children.Add(_compact);
        var scroll = new ScrollViewer
        {
            Content = actions,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        Children.Add(scroll);

        var bottom = new StackPanel { Margin = new Thickness(12, 8, 12, 12) };
        ChangeShortcutsButton = Link("Change shortcuts", Glyphs.Keyboard, changeShortcuts);
        AutomationProperties.SetHelpText(ChangeShortcutsButton, "Opens Settings on the Hotkeys page, where every shortcut can be changed.");
        bottom.Children.Add(ChangeShortcutsButton);
        bottom.Children.Add(Link("Settings", Glyphs.Settings, () => _services.SettingsUi.Show()));
        bottom.Children.Add(Link("Open captures folder", Glyphs.Folder, () => _services.Execute(ActionIds.OpenCapturesFolder)));
        var footer = new Border { Child = bottom, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        SetRow(footer, 1);
        Children.Add(footer);
        Build();
        EventHandler rebuild = (_, _) => ErrorGuard.Run("Updating the sidebar", Build);
        Loaded += (_, _) => ThemeManager.Changed += rebuild;
        Unloaded += (_, _) => ThemeManager.Changed -= rebuild;
    }

    public Button ChangeShortcutsButton { get; }

    public IReadOnlyList<Button> LargeButtons => _large.Children.OfType<Button>().ToList();

    public IReadOnlyList<Button> CompactButtons => _compact.Children.OfType<Button>().ToList();

    /// <summary>Lays the buttons out again from the current actions and shortcuts, keeping focus.</summary>
    public void Build()
    {
        var focused = LargeButtons.Concat(CompactButtons).FirstOrDefault(b => b.IsKeyboardFocused)?.Tag as string;
        _large.Children.Clear();
        _compact.Children.Clear();
        foreach (var id in LargeIds)
        {
            var action = _services.FindAction(id);
            if (action != null) _large.Children.Add(LargeButton(action, primary: id == ActionIds.CaptureRegion));
        }
        var compact = CompactIds.Select(_services.FindAction).Where(a => a != null).Select(a => a!).ToList();
        compact.AddRange(_services.Actions.Where(a => (a.Group == ActionGroups.Capture || a.Group == ActionGroups.Tools) &&
            !LargeIds.Contains(a.Id) && !CompactIds.Contains(a.Id)).OrderBy(a => a.Order));
        foreach (var action in compact) _compact.Children.Add(CompactButton(action));
        if (focused != null) LargeButtons.Concat(CompactButtons).FirstOrDefault(b => (string)b.Tag == focused)?.Focus();
    }

    private Button LargeButton(AppAction action, bool primary)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(action.Glyph);
        icon.FontSize = 20;
        icon.Width = 20;
        icon.TextAlignment = TextAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(icon);
        var title = new TextBlock
        {
            Text = action.CurrentTitle,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        var (shortcut, spoken) = Shortcut(action);
        shortcut.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(shortcut, 2);
        grid.Children.Add(shortcut);
        var button = ActionButton(action, grid, LargeHeight, new Thickness(12, 0, 10, 0), spoken);
        button.Margin = new Thickness(0, 0, 0, 4);
        if (primary)
        {
            button.SetResourceReference(StyleProperty, "AccentButtonStyle");
            OnAccent(shortcut);
        }
        return button;
    }

    private Button CompactButton(AppAction action)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(action.Glyph);
        icon.Width = 20;
        icon.TextAlignment = TextAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(icon);
        var title = new TextBlock { Text = action.CurrentTitle, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        var (shortcut, spoken) = Shortcut(action, compact: true);
        shortcut.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(shortcut, 2);
        grid.Children.Add(shortcut);
        var button = ActionButton(action, grid, CompactHeight, new Thickness(12, 0, 10, 0), spoken);
        button.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        return button;
    }

    private Button ActionButton(AppAction action, UIElement content, double height, Thickness padding, string spoken)
    {
        var button = new Button
        {
            Content = content,
            Tag = action.Id,
            Height = height,
            Padding = padding,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = string.IsNullOrEmpty(action.Description) ? action.CurrentTitle : action.Description,
        };
        AutomationProperties.SetName(button, action.CurrentTitle);
        AutomationProperties.SetHelpText(button, spoken);
        string id = action.Id;
        button.Click += (_, _) => _run(id);
        return button;
    }

    /// <summary>Key caps on the accent fill: outlined chips in the on-accent text colour, so they
    /// read in both themes. The sidebar is rebuilt on a theme change, which refreshes these.</summary>
    private static void OnAccent(FrameworkElement shortcut)
    {
        var on = ThemeManager.GetColor("TextOnAccentBrush");
        var text = new SolidColorBrush(on);
        var stroke = new SolidColorBrush(Color.FromArgb(0x80, on.R, on.G, on.B));
        var fill = new SolidColorBrush(Color.FromArgb(0x1A, on.R, on.G, on.B));
        foreach (var b in new Brush[] { text, stroke, fill }) b.Freeze();
        shortcut.Resources["TextSecondaryBrush"] = text;
        shortcut.Resources["StrongStrokeBrush"] = stroke;
        shortcut.Resources["ControlFillBrush"] = fill;
    }

    private static Button Link(string text, string glyph, Action click)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Ui.Icon(glyph);
        icon.Width = 20;
        icon.TextAlignment = TextAlignment.Center;
        icon.Margin = new Thickness(0, 0, 12, 0);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = row,
            Height = CompactHeight,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(12, 0, 10, 0),
        };
        button.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => ErrorGuard.Run(text, click);
        return button;
    }

    /// <summary>The shortcut cell: key caps, a warning when Windows refused the combination, or
    /// "No shortcut". Returns the element and its text for screen readers.</summary>
    private (FrameworkElement Element, string Spoken) Shortcut(AppAction action, bool compact = false)
    {
        var gesture = action.AllowHotkey ? _services.GetHotkey(action.Id) : null;
        if (gesture == null)
        {
            // Inherits the button's text colour (also on the accent button) at reduced strength.
            var none = new TextBlock { Text = "No shortcut", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
            none.SetResourceReference(TextBlock.StyleProperty, "CaptionTextStyle");
            none.TextWrapping = TextWrapping.NoWrap;
            if (compact) none.Visibility = Visibility.Collapsed;
            return (none, "No shortcut");
        }
        string keys = gesture.ToDisplayString();
        var caps = Ui.KeyCaps(keys);
        caps.VerticalAlignment = VerticalAlignment.Center;
        if (_services.GetHotkeyStatus(action.Id) == HotkeyStatus.Registered) return (caps, "Shortcut " + keys);

        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var warning = Ui.Icon(Glyphs.Warning, "WarningBrush");
        warning.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(warning);
        row.Children.Add(caps);
        row.ToolTip = "Another app is using " + keys + ". Choose a different shortcut with Change shortcuts.";
        return (row, "Shortcut " + keys + " is not available");
    }
}
