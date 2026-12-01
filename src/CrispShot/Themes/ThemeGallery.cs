using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CrispShot.Themes;

/// <summary>
/// Renders every control style and state in light and dark and writes PNG snapshots, so the look can be
/// reviewed from CI artifacts. Hover, pressed, highlighted and keyboard-focused states are forced
/// through WPF's internal read-only property keys, because nothing moves the mouse in CI.
/// </summary>
public static class ThemeGallery
{
    private const double SheetWidth = 1800;

    /// <summary>Writes theme-gallery-dark.png and theme-gallery-light.png into the directory, plus
    /// theme-window-*, theme-menu-*, theme-tooltip-* and theme-combo-* snapshots of real windows and
    /// popups. Must be called on an STA thread with a WPF Application present. Attempts every part,
    /// then throws one exception listing every problem found.</summary>
    public static void SaveSnapshots(string outputDirectory)
    {
        if (string.IsNullOrEmpty(outputDirectory)) throw new ArgumentException("An output directory is required.", nameof(outputDirectory));
        var app = Application.Current ?? throw new InvalidOperationException("ThemeGallery needs a WPF Application.");
        Directory.CreateDirectory(outputDirectory);

        var errors = new List<string>();
        var bindingLog = new CollectingTraceListener();
        var bindingSource = PresentationTraceSources.DataBindingSource;
        var previousLevel = bindingSource.Switch.Level;
        bindingSource.Listeners.Add(bindingLog);
        bindingSource.Switch.Level = SourceLevels.Warning;

        if (!ThemeManager.IsInitialized)
            Attempt(errors, "initialise the theme", () => ThemeManager.Initialize(app));
        var previousPreference = ThemeManager.Preference;
        try
        {
            Attempt(errors, "check glyphs", () => CheckGlyphs(errors));
            foreach (var dark in new[] { false, true })
            {
                string name = dark ? "dark" : "light";
                Attempt(errors, $"switch to the {name} theme", () => ThemeManager.SetPreference(dark));
                Attempt(errors, $"{name}: resolve every resource", () => ResolveAllResources(app, errors, name));
                Attempt(errors, $"{name}: gallery sheet", () =>
                {
                    var sheet = BuildSheet(name, errors, out var afterLayout);
                    SaveVisual(sheet, Path.Combine(outputDirectory, $"theme-gallery-{name}.png"), SheetWidth, afterLayout, errors);
                });
                Attempt(errors, $"{name}: window", () => SnapshotWindow(outputDirectory, name, errors));
                Attempt(errors, $"{name}: context menu", () => SnapshotContextMenu(outputDirectory, name, errors));
                Attempt(errors, $"{name}: tooltip", () => SnapshotToolTip(outputDirectory, name, errors));
            }
        }
        finally
        {
            Attempt(errors, "restore the theme preference", () => ThemeManager.SetPreference(previousPreference));
            bindingSource.Listeners.Remove(bindingLog);
            bindingSource.Switch.Level = previousLevel;
        }

        var bindingLines = bindingLog.Lines;
        if (bindingLines.Count > 0)
        {
            Attempt(errors, "write the binding log", () => File.WriteAllLines(Path.Combine(outputDirectory, "theme-gallery-bindings.txt"), bindingLines));
            foreach (var line in bindingLines.Where(l => l.IndexOf("BindingExpression path error", StringComparison.Ordinal) >= 0).Distinct())
                errors.Add("binding: " + line);
        }

        if (errors.Count > 0)
            throw new InvalidOperationException($"Theme gallery found {errors.Count} problem(s):" + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(e => "- " + e)));
    }

    // ----- Checks -----

    private static void CheckGlyphs(List<string> errors)
    {
        bool anyFont = false;
        foreach (var font in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
        {
            var missing = Glyphs.FindMissing(font);
            if (missing is null) continue;
            anyFont = true;
            if (missing.Count > 0) errors.Add($"{font} lacks glyphs: {string.Join(", ", missing)}");
        }
        if (!anyFont) errors.Add("Neither Segoe Fluent Icons nor Segoe MDL2 Assets is installed, so glyphs could not be checked.");
    }

    /// <summary>Inflates every resource (styles resolve their setters and StaticResources here).</summary>
    private static void ResolveAllResources(Application app, List<string> errors, string theme)
    {
        foreach (var dict in Flatten(app.Resources))
        {
            foreach (var key in dict.Keys.Cast<object>().ToArray())
            {
                try
                {
                    _ = dict[key];
                }
                catch (Exception ex)
                {
                    errors.Add($"{theme}: resource {Describe(key)} in {dict.Source}: {Flatten(ex)}");
                }
            }
        }
    }

    private static IEnumerable<ResourceDictionary> Flatten(ResourceDictionary root)
    {
        yield return root;
        foreach (var child in root.MergedDictionaries)
            foreach (var d in Flatten(child))
                yield return d;
    }

    // ----- Real windows and popups -----

    private static void SnapshotWindow(string dir, string theme, List<string> errors)
    {
        var combo = new ComboBox { Width = 180, ItemsSource = new[] { "PNG", "JPEG", "GIF", "MP4" }, SelectedIndex = 0 };
        var body = new StackPanel { Margin = new Thickness(24, 12, 24, 24) };
        body.Children.Add(Text("Capture settings", "SubtitleTextStyle"));
        body.Children.Add(Spacer(12));
        body.Children.Add(Text("A FluentWindow with a toolbar in its title bar, a card and an open combo box.", "BodySecondaryTextStyle"));
        body.Children.Add(Spacer(16));
        var card = new Border { Child = Row(new CheckBox { Content = "Copy to clipboard", IsChecked = true }, combo, new Button { Content = "Save", Style = Res<Style>("AccentButtonStyle") }) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
        body.Children.Add(card);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var glyph in new[] { Glyphs.Undo, Glyphs.Redo, Glyphs.Copy, Glyphs.Save })
            toolbar.Children.Add(new Button { Content = glyph, Style = Res<Style>("IconButtonStyle") });

        var window = new FluentWindow
        {
            Title = "CrispShot gallery",
            Width = 640,
            Height = 360,
            TitleBarHeight = 40,
            TitleBarContent = toolbar,
            Content = body,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 40,
            Top = 40,
        };
        try
        {
            window.Show();
            Pump();
            SaveVisual(window, Path.Combine(dir, $"theme-window-{theme}.png"), null, null, errors);

            combo.IsDropDownOpen = true;
            Pump();
            if (combo.Template?.FindName("PART_Popup", combo) is Popup popup && popup.Child != null)
                SavePopup(popup.Child, Path.Combine(dir, $"theme-combo-{theme}.png"), errors);
            else
                errors.Add($"{theme}: the combo box drop-down did not open.");
            combo.IsDropDownOpen = false;
        }
        finally
        {
            window.Close();
            Pump();
        }
    }

    private static void SnapshotContextMenu(string dir, string theme, List<string> errors)
    {
        var menu = BuildTrayLikeMenu(out var highlighted);
        menu.Placement = PlacementMode.Absolute;
        menu.HorizontalOffset = 80;
        menu.VerticalOffset = 80;
        try
        {
            menu.IsOpen = true;
            Pump();
            Force(highlighted, typeof(MenuItem), "IsHighlightedPropertyKey", true, errors);
            Pump();
            SavePopup(menu, Path.Combine(dir, $"theme-menu-{theme}.png"), errors);
        }
        finally
        {
            menu.IsOpen = false;
            Pump();
        }
    }

    private static void SnapshotToolTip(string dir, string theme, List<string> errors)
    {
        var tip = new ToolTip
        {
            Content = "Capture a region (Ctrl+Shift+S). Drag to select; press Space to switch to window mode.",
            Placement = PlacementMode.Absolute,
            HorizontalOffset = 80,
            VerticalOffset = 80,
        };
        try
        {
            tip.IsOpen = true;
            Pump();
            SavePopup(tip, Path.Combine(dir, $"theme-tooltip-{theme}.png"), errors);
        }
        finally
        {
            tip.IsOpen = false;
            Pump();
        }
    }

    private static ContextMenu BuildTrayLikeMenu(out MenuItem highlighted)
    {
        var menu = new ContextMenu();
        highlighted = new MenuItem { Header = "Capture region", Icon = Glyphs.Region, InputGestureText = "Ctrl+Shift+S" };
        menu.Items.Add(highlighted);
        menu.Items.Add(new MenuItem { Header = "Capture window", Icon = Glyphs.Window, InputGestureText = "Alt+PrtScn" });
        menu.Items.Add(new MenuItem { Header = "Capture full screen", Icon = Glyphs.FullScreen, InputGestureText = "PrtScn" });
        menu.Items.Add(new MenuItem { Header = "Scrolling capture", Icon = Glyphs.Scroll, IsEnabled = false });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Record screen", Icon = Glyphs.Record, InputGestureText = "Ctrl+Shift+R" });
        var more = new MenuItem { Header = "Recent captures", Icon = Glyphs.History };
        more.Items.Add(new MenuItem { Header = "Capture 1" });
        menu.Items.Add(more);
        menu.Items.Add(new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = true });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Settings", Icon = Glyphs.Settings });
        menu.Items.Add(new MenuItem { Header = "Exit", Icon = Glyphs.Exit });
        return menu;
    }

    // ----- The sheet -----

    private static FrameworkElement BuildSheet(string theme, List<string> errors, out List<Action> afterLayout)
    {
        var post = new List<Action>();
        afterLayout = post;
        var root = new StackPanel { Margin = new Thickness(24) };
        var page = new Border { Child = root, Width = SheetWidth };
        page.SetResourceReference(Border.BackgroundProperty, "WindowBackgroundBrush");
        page.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");
        page.SetResourceReference(TextElement.FontFamilyProperty, "UiFontFamily");
        page.SetResourceReference(TextElement.FontSizeProperty, "BodyFontSize");

        root.Children.Add(Text($"CrispShot design system ({theme})", "TitleTextStyle"));
        root.Children.Add(Text($"Accent {ThemeManager.Accent}, rendered {DateTime.Now:yyyy-MM-dd HH:mm}", "CaptionSecondaryTextStyle"));
        root.Children.Add(Spacer(16));

        root.Children.Add(Section("Type ramp", TypeRamp()));
        root.Children.Add(Section("Colour tokens", Swatches()));
        root.Children.Add(Section("Buttons", Buttons(errors)));
        root.Children.Add(Section("Selection controls", Selection(errors)));
        root.Children.Add(Section("Text, combo box, slider, progress", Inputs(errors, post)));
        root.Children.Add(Section("Lists and scrolling", Lists(errors, post)));
        root.Children.Add(Section("Surfaces and status", Surfaces()));
        root.Children.Add(Section("Glyphs", GlyphGrid()));
        return page;
    }

    private static UIElement TypeRamp()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("Title 28 semibold", "TitleTextStyle"));
        panel.Children.Add(Text("Subtitle 20 semibold", "SubtitleTextStyle"));
        panel.Children.Add(Text("Body strong 14 semibold", "BodyStrongTextStyle"));
        panel.Children.Add(Text("Body 14: the quick brown fox jumps over the lazy dog.", "BodyTextStyle"));
        panel.Children.Add(Text("Body secondary 14", "BodySecondaryTextStyle"));
        panel.Children.Add(Text("Caption 12", "CaptionTextStyle"));
        panel.Children.Add(Text("Caption secondary 12", "CaptionSecondaryTextStyle"));
        var colours = new WrapPanel();
        foreach (var key in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush", "TextDisabledBrush", "AccentTextBrush", "DangerBrush", "SuccessBrush", "WarningBrush" })
        {
            var t = new TextBlock { Text = key.Replace("Brush", ""), Margin = new Thickness(0, 8, 24, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, key);
            colours.Children.Add(t);
        }
        panel.Children.Add(colours);
        return panel;
    }

    private static UIElement Swatches()
    {
        var wrap = new WrapPanel();
        var dict = Application.Current.Resources.MergedDictionaries.FirstOrDefault(d => d.Contains("WindowBackgroundBrush"));
        if (dict is null) return Text("Colour dictionary not found.", "BodyTextStyle");
        foreach (var key in dict.Keys.OfType<string>().OrderBy(k => k, StringComparer.Ordinal))
        {
            var fill = new Border { Height = 28, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1) };
            fill.SetResourceReference(Border.BackgroundProperty, key);
            fill.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
            var label = Text(key.Replace("Brush", ""), "CaptionSecondaryTextStyle");
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            var tile = new StackPanel { Width = 168, Margin = new Thickness(0, 0, 8, 8) };
            tile.Children.Add(fill);
            tile.Children.Add(label);
            wrap.Children.Add(tile);
        }
        return wrap;
    }

    private static UIElement Buttons(List<string> errors)
    {
        var grid = StateGrid("Rest", "Hover", "Pressed", "Disabled", "Focus", "Checked", "Checked hover", "Checked disabled");
        AddStateRow(grid, "Standard", () => new Button { Content = "Button" }, errors, toggle: false);
        AddStateRow(grid, "Accent", () => new Button { Content = "Save", Style = Res<Style>("AccentButtonStyle") }, errors, toggle: false);
        AddStateRow(grid, "Subtle", () => new Button { Content = "Cancel", Style = Res<Style>("SubtleButtonStyle") }, errors, toggle: false);
        AddStateRow(grid, "Icon", () => new Button { Content = Glyphs.Copy, Style = Res<Style>("IconButtonStyle") }, errors, toggle: false);
        AddStateRow(grid, "Link", () => new Button { Content = "Open folder", Style = Res<Style>("LinkButtonStyle") }, errors, toggle: false);
        AddStateRow(grid, "Toggle", () => new ToggleButton { Content = "Toggle" }, errors, toggle: true);
        AddStateRow(grid, "Icon toggle", () => new ToggleButton { Content = Glyphs.Pen, Style = Res<Style>("IconToggleButtonStyle") }, errors, toggle: true);
        AddStateRow(grid, "Segment", () => new RadioButton { Content = "Region", GroupName = Guid.NewGuid().ToString(), Style = Res<Style>("SegmentedRadioButtonStyle") }, errors, toggle: true);
        return grid;
    }

    private static UIElement Selection(List<string> errors)
    {
        var panel = new StackPanel();
        var grid = StateGrid("Rest", "Hover", "Pressed", "Disabled", "Focus", "Checked", "Checked hover", "Checked disabled");
        AddStateRow(grid, "Check box", () => new CheckBox { Content = "Option" }, errors, toggle: true);
        AddStateRow(grid, "Radio", () => new RadioButton { Content = "Option", GroupName = Guid.NewGuid().ToString() }, errors, toggle: true);
        AddStateRow(grid, "Switch", () => new CheckBox { Style = Res<Style>("ToggleSwitchStyle") }, errors, toggle: true);
        AddStateRow(grid, "Switch + label", () => new CheckBox { Content = "Start with Windows", Style = Res<Style>("ToggleSwitchStyle") }, errors, toggle: true);
        panel.Children.Add(grid);

        var segmented = new StackPanel { Orientation = Orientation.Horizontal };
        string group = Guid.NewGuid().ToString();
        foreach (var (label, isChecked) in new[] { ("Region", true), ("Window", false), ("Full screen", false) })
            segmented.Children.Add(new RadioButton { Content = label, GroupName = group, IsChecked = isChecked, Style = Res<Style>("SegmentedRadioButtonStyle") });
        var segmentedBorder = new Border { Child = segmented };
        segmentedBorder.SetResourceReference(FrameworkElement.StyleProperty, "SegmentedPanelStyle");

        var glyphSegments = new StackPanel { Orientation = Orientation.Horizontal };
        string group2 = Guid.NewGuid().ToString();
        foreach (var (glyph, isChecked) in new[] { (Glyphs.Region, false), (Glyphs.Window, true), (Glyphs.FullScreen, false) })
        {
            var rb = new RadioButton { Content = glyph, GroupName = group2, IsChecked = isChecked, Style = Res<Style>("SegmentedRadioButtonStyle") };
            rb.SetResourceReference(Control.FontFamilyProperty, "IconFontFamily");
            glyphSegments.Children.Add(rb);
        }
        var glyphBorder = new Border { Child = glyphSegments, Margin = new Thickness(16, 0, 0, 0) };
        glyphBorder.SetResourceReference(FrameworkElement.StyleProperty, "SegmentedPanelStyle");

        var three = new CheckBox { Content = "Indeterminate", IsThreeState = true, IsChecked = null, Margin = new Thickness(16, 0, 0, 0) };
        var threeDisabled = new CheckBox { Content = "Indeterminate disabled", IsThreeState = true, IsChecked = null, IsEnabled = false, Margin = new Thickness(16, 0, 0, 0) };
        panel.Children.Add(Spacer(12));
        panel.Children.Add(Row(segmentedBorder, glyphBorder, three, threeDisabled));
        return panel;
    }

    private static UIElement Inputs(List<string> errors, List<Action> post)
    {
        var panel = new StackPanel();

        var empty = new TextBox { Width = 220 };
        TextBoxHelper.SetPlaceholder(empty, "Placeholder text");
        var hover = new TextBox { Width = 220, Text = "Hovered" };
        Force(hover, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        var focused = new TextBox { Width = 220, Text = "Keyboard focus" };
        Force(focused, typeof(UIElement), "IsKeyboardFocusedPropertyKey", true, errors);
        var disabled = new TextBox { Width = 220, Text = "Disabled", IsEnabled = false };
        panel.Children.Add(Labeled("Text box: placeholder, hover, focused, disabled", Row(empty, hover, focused, disabled)));

        var multi = new TextBox { Width = 300, Height = 72, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = "Multi-line text box\nsecond line" };
        var password = new PasswordBox { Width = 220, Password = "secret" };
        panel.Children.Add(Labeled("Multi-line text box, password box", Row(multi, password)));

        var combo = new ComboBox { Width = 200, ItemsSource = new[] { "PNG", "JPEG" }, SelectedIndex = 0 };
        var comboHover = new ComboBox { Width = 200, ItemsSource = new[] { "Hovered" }, SelectedIndex = 0 };
        Force(comboHover, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        var comboDisabled = new ComboBox { Width = 200, ItemsSource = new[] { "Disabled" }, SelectedIndex = 0, IsEnabled = false };
        var comboEditable = new ComboBox { Width = 200, IsEditable = true, Text = "Editable", ItemsSource = new[] { "Editable" } };
        var comboFocus = FocusSample(new ComboBox { Width = 200, ItemsSource = new[] { "Focused" }, SelectedIndex = 0 }, "FocusVisualStyle");
        panel.Children.Add(Labeled("Combo box: rest, hover, disabled, editable, focus", Row(combo, comboHover, comboDisabled, comboEditable, comboFocus)));

        var slider = new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 40 };
        var sliderTicks = new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 70, TickFrequency = 10, TickPlacement = TickPlacement.BottomRight };
        var sliderDisabled = new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 40, IsEnabled = false };
        var sliderHover = new Slider { Width = 200, Minimum = 0, Maximum = 100, Value = 60 };
        post.Add(() =>
        {
            if (sliderHover.Template?.FindName("Thumb", sliderHover) is Thumb thumb)
                Force(thumb, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
            else errors.Add("slider thumb not found for the hover sample");
        });
        var vertical = new Slider { Height = 96, Orientation = Orientation.Vertical, Minimum = 0, Maximum = 10, Value = 3 };
        panel.Children.Add(Labeled("Slider: rest, ticks, disabled, thumb hover, vertical", Row(slider, sliderTicks, sliderDisabled, sliderHover, vertical)));

        var progress = new ProgressBar { Width = 200, Value = 60, Maximum = 100 };
        var indeterminate = new ProgressBar { Width = 200, IsIndeterminate = true };
        var progressDisabled = new ProgressBar { Width = 200, Value = 30, Maximum = 100, IsEnabled = false };
        panel.Children.Add(Labeled("Progress: determinate, indeterminate, disabled", Row(progress, indeterminate, progressDisabled)));
        return panel;
    }

    private static UIElement Lists(List<string> errors, List<Action> post)
    {
        var list = new ListBox { Width = 260 };
        var items = new[] { "Rest item", "Selected item", "Hovered item", "Disabled item" }.Select(s => new ListBoxItem { Content = s }).ToArray();
        items[1].IsSelected = true;
        Force(items[2], typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        items[3].IsEnabled = false;
        foreach (var item in items) list.Items.Add(item);
        var listFocus = FocusSample(new ListBoxItem { Content = "Focused item", Width = 260, MinHeight = 36 }, "FocusVisualInsetStyle");

        var nav = new ListBox { Width = 260, Style = Res<Style>("NavigationListBoxStyle") };
        foreach (var (glyph, text, selected) in new[] { (Glyphs.Settings, "General", false), (Glyphs.Region, "Capture", true), (Glyphs.Keyboard, "Hotkeys", false), (Glyphs.Record, "Recording", false) })
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = Text(glyph, "IconTextStyle");
            icon.Margin = new Thickness(0, 0, 12, 0);
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            nav.Items.Add(new ListBoxItem { Content = content, IsSelected = selected, Style = Res<Style>("NavigationListBoxItemStyle") });
        }

        var scrollContent = new StackPanel();
        for (int i = 1; i <= 30; i++) scrollContent.Children.Add(new TextBlock { Text = $"Scrollable line {i}", Margin = new Thickness(12, 4, 12, 4) });
        var scroll = new ScrollViewer { Width = 220, Height = 180, Content = scrollContent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var scrollHoverContent = new StackPanel();
        for (int i = 1; i <= 30; i++) scrollHoverContent.Children.Add(new TextBlock { Text = $"Hovered scroll bar {i}", Margin = new Thickness(12, 4, 12, 4) });
        var scrollHover = new ScrollViewer { Width = 220, Height = 180, Content = scrollHoverContent, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        post.Add(() =>
        {
            if (scrollHover.Template?.FindName("PART_VerticalScrollBar", scrollHover) is ScrollBar bar)
                Force(bar, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
            else errors.Add("scroll bar not found for the hover sample");
        });
        var scrollBorder = CardAround(scroll);
        var scrollHoverBorder = CardAround(scrollHover);
        return Row(Labeled("List box", new StackPanel { Children = { list, Spacer(8), listFocus } }),
                   Labeled("Navigation list", nav),
                   Labeled("Scroll viewer", scrollBorder),
                   Labeled("Scroll bar hovered", scrollHoverBorder));
    }

    private static UIElement Surfaces()
    {
        var panel = new StackPanel();
        var cardContent = new StackPanel();
        cardContent.Children.Add(Text("Card title", "BodyStrongTextStyle"));
        cardContent.Children.Add(Text("Cards group related settings. 8 px radius, hairline stroke, 16 px padding.", "BodySecondaryTextStyle"));
        var card = new Border { Child = cardContent, Width = 420 };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");

        var flyoutContent = new StackPanel();
        flyoutContent.Children.Add(Text("Flyout surface", "BodyStrongTextStyle"));
        flyoutContent.Children.Add(Text("Root border of toasts and pins.", "BodySecondaryTextStyle"));
        var flyout = new Border { Child = flyoutContent, Width = 300, Margin = new Thickness(16, 0, 0, 0) };
        flyout.SetResourceReference(FrameworkElement.StyleProperty, "FlyoutStyle");
        panel.Children.Add(Row(card, flyout));
        panel.Children.Add(Spacer(16));

        panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Informational, Title = "Heads up", Message = "PrtScn is still assigned to Snipping Tool. You can change this in Windows Settings.", IsClosable = true, Content = new Button { Content = "Open settings" }, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Success, Title = "Saved", Message = "Capture saved to Pictures\\CrispShot.", Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Warning, Title = "Hotkey conflict", Message = "Ctrl+Shift+S is used by another app.", IsClosable = true, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Error, Title = "Recording failed", Message = "The H.264 encoder is not available. GIF still works.", Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Informational, Message = "Message only, no title.", Margin = new Thickness(0, 0, 0, 16) });

        var keys = new StackPanel { Orientation = Orientation.Horizontal };
        keys.Children.Add(new KeyCaps { Keys = "Ctrl+Shift+S", Margin = new Thickness(0, 0, 24, 0) });
        keys.Children.Add(new KeyCaps { Keys = "PrtScn", Margin = new Thickness(0, 0, 24, 0) });
        keys.Children.Add(new KeyCaps { Keys = "Ctrl++", Margin = new Thickness(0, 0, 24, 0) });
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        text.Inlines.Add(new Run("Inline "));
        text.Inlines.Add(new Hyperlink(new Run("hyperlink")));
        text.Inlines.Add(new Run(" in body text."));
        keys.Children.Add(text);
        panel.Children.Add(Labeled("Key caps, hyperlink", keys));

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(new Button { Content = Glyphs.Undo, Style = Res<Style>("IconButtonStyle") });
        toolbar.Children.Add(new Button { Content = Glyphs.Redo, Style = Res<Style>("IconButtonStyle") });
        toolbar.Children.Add(new Separator { Style = Res<Style>("VerticalSeparatorStyle") });
        toolbar.Children.Add(new ToggleButton { Content = Glyphs.Pen, IsChecked = true, Style = Res<Style>("IconToggleButtonStyle") });
        toolbar.Children.Add(new ToggleButton { Content = Glyphs.Highlight, Style = Res<Style>("IconToggleButtonStyle") });
        toolbar.Children.Add(new ToggleButton { Content = Glyphs.Rectangle, Style = Res<Style>("IconToggleButtonStyle") });
        toolbar.Children.Add(new ToggleButton { Content = Glyphs.Text, Style = Res<Style>("IconToggleButtonStyle") });
        var divided = new StackPanel { Width = 300, Margin = new Thickness(24, 0, 0, 0) };
        divided.Children.Add(new TextBlock { Text = "Above the separator" });
        divided.Children.Add(new Separator());
        divided.Children.Add(new TextBlock { Text = "Below the separator" });
        panel.Children.Add(Labeled("Toolbar with vertical separator, horizontal separator", Row(toolbar, divided)));
        return panel;
    }

    private static UIElement GlyphGrid()
    {
        var wrap = new WrapPanel();
        foreach (var pair in Glyphs.All)
        {
            var cell = new StackPanel { Width = 112, Margin = new Thickness(0, 0, 4, 12) };
            var glyph = Text(pair.Value, "IconTextStyle");
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            var name = Text(pair.Key, "CaptionSecondaryTextStyle");
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.TextWrapping = TextWrapping.NoWrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            cell.Children.Add(glyph);
            cell.Children.Add(name);
            wrap.Children.Add(cell);
        }
        return wrap;
    }

    // ----- State rows -----

    private static Grid StateGrid(params string[] states)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        foreach (var _ in states) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 160 });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < states.Length; i++)
        {
            var header = Text(states[i], "CaptionSecondaryTextStyle");
            Grid.SetColumn(header, i + 1);
            grid.Children.Add(header);
        }
        return grid;
    }

    private static void AddStateRow(Grid grid, string label, Func<Control> create, List<string> errors, bool toggle)
    {
        int row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = Text(label, "BodyTextStyle");
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(title, row);
        grid.Children.Add(title);

        int column = 1;
        void Place(UIElement e)
        {
            var host = new Border { Child = e, Margin = new Thickness(0, 6, 12, 6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(host, row);
            Grid.SetColumn(host, column++);
            grid.Children.Add(host);
        }

        Place(create());
        var hover = create();
        Force(hover, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        Place(hover);
        var pressed = create();
        Force(pressed, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        if (pressed is ButtonBase) Force(pressed, typeof(ButtonBase), "IsPressedPropertyKey", true, errors);
        Place(pressed);
        var disabled = create();
        disabled.IsEnabled = false;
        Place(disabled);
        Place(FocusSample(create(), "FocusVisualStyle"));
        if (!toggle) return;

        var on = create();
        SetChecked(on);
        Place(on);
        var onHover = create();
        SetChecked(onHover);
        Force(onHover, typeof(UIElement), "IsMouseOverPropertyKey", true, errors);
        Place(onHover);
        var onDisabled = create();
        SetChecked(onDisabled);
        onDisabled.IsEnabled = false;
        Place(onDisabled);
    }

    private static void SetChecked(Control c)
    {
        if (c is ToggleButton t) t.IsChecked = true;
    }

    /// <summary>The control with its keyboard focus ring drawn over it, as WPF's adorner would.</summary>
    private static FrameworkElement FocusSample(FrameworkElement control, string focusStyleKey)
    {
        var ring = new Control { IsHitTestVisible = false, Focusable = false, Style = Res<Style>(focusStyleKey) };
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        grid.Children.Add(control);
        grid.Children.Add(ring);
        return grid;
    }

    /// <summary>Sets a read-only dependency property through its internal key (state forcing for snapshots).</summary>
    private static void Force(DependencyObject target, Type owner, string keyField, object value, List<string>? errors)
    {
        var field = owner.GetField(keyField, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        if (field?.GetValue(null) is DependencyPropertyKey key)
            target.SetValue(key, value);
        else
            errors?.Add($"cannot force {owner.Name}.{keyField} (field not found)");
    }

    // ----- Layout helpers -----

    private static UIElement Section(string title, UIElement content)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text(title, "SubtitleTextStyle"));
        panel.Children.Add(Spacer(12));
        panel.Children.Add(content);
        var card = new Border { Child = panel, Margin = new Thickness(0, 0, 0, 16) };
        card.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
        return card;
    }

    private static FrameworkElement Labeled(string label, UIElement content)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 24, 16) };
        var caption = Text(label, "CaptionSecondaryTextStyle");
        caption.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(caption);
        panel.Children.Add(content);
        return panel;
    }

    private static FrameworkElement Row(params UIElement[] children)
    {
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children)
        {
            if (child is FrameworkElement fe && fe.Margin == default) fe.Margin = new Thickness(0, 0, 12, 0);
            if (child is FrameworkElement f) f.VerticalAlignment = VerticalAlignment.Top;
            panel.Children.Add(child);
        }
        return panel;
    }

    private static Border CardAround(UIElement child)
    {
        var border = new Border { Child = child, Padding = new Thickness(0) };
        border.SetResourceReference(FrameworkElement.StyleProperty, "CardStyle");
        border.Padding = new Thickness(0);
        return border;
    }

    private static TextBlock Text(string text, string styleKey)
    {
        var t = new TextBlock { Text = text };
        t.SetResourceReference(FrameworkElement.StyleProperty, styleKey);
        return t;
    }

    private static FrameworkElement Spacer(double height) => new Border { Height = height };

    private static T Res<T>(string key) where T : class
        => Application.Current.FindResource(key) as T ?? throw new InvalidOperationException($"Resource {key} is not a {typeof(T).Name}.");

    // ----- Rendering -----

    private static void SaveVisual(FrameworkElement element, string path, double? width, List<Action>? afterLayout, List<string> errors)
    {
        var size = new Size(width ?? (element.ActualWidth > 0 ? element.ActualWidth : double.PositiveInfinity), double.PositiveInfinity);
        if (element is not Window)
        {
            element.Measure(size);
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
        }
        if (afterLayout != null)
        {
            foreach (var action in afterLayout)
                Attempt(errors, "post-layout state", action);
            element.UpdateLayout();
        }

        double w = element.ActualWidth, h = element.ActualHeight;
        if (w < 1 || h < 1) throw new InvalidOperationException($"{Path.GetFileName(path)}: nothing to render ({w}x{h}).");
        WritePng(Render(element, w, h), path);
    }

    private static void SavePopup(Visual popupChild, string path, List<string> errors)
    {
        var source = PresentationSource.FromVisual(popupChild);
        if (source?.RootVisual is not FrameworkElement root)
        {
            errors.Add($"{Path.GetFileName(path)}: the popup has no presentation source (it did not open).");
            return;
        }
        root.UpdateLayout();
        if (root.ActualWidth < 1 || root.ActualHeight < 1)
        {
            errors.Add($"{Path.GetFileName(path)}: the popup has no size.");
            return;
        }
        WritePng(Render(root, root.ActualWidth, root.ActualHeight), path);
    }

    private static BitmapSource Render(Visual visual, double width, double height)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void WritePng(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,
            new DispatcherOperationCallback(f =>
            {
                ((DispatcherFrame)f).Continue = false;
                return null;
            }), frame);
        Dispatcher.PushFrame(frame);
    }

    private static void Attempt(List<string> errors, string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            errors.Add($"{what}: {Flatten(ex)}");
        }
    }

    private static string Flatten(Exception ex)
    {
        var sb = new StringBuilder();
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (sb.Length > 0) sb.Append(" ---> ");
            sb.Append(e.GetType().Name).Append(": ").Append(e.Message);
        }
        return sb.ToString();
    }

    private static string Describe(object key) => key is string s ? s : key.ToString() ?? "(key)";

    private sealed class CollectingTraceListener : TraceListener
    {
        private readonly StringBuilder _pending = new();

        public List<string> Lines { get; } = new();

        public override void Write(string? message) => _pending.Append(message);

        public override void WriteLine(string? message)
        {
            _pending.Append(message);
            Lines.Add(_pending.ToString());
            _pending.Clear();
        }
    }
}
