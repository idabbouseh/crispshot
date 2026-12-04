using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using CrispShot.Core.Imaging;
using CrispShot.Platform;

namespace CrispShot.SelfTest;

/// <summary>
/// Neutral sample content for the Store listing screenshots (<see cref="StoreScreenshotsSelfTest"/>):
/// a generic "Reports" app window and a "New report" dialog, drawn with WPF in code, so the
/// screenshots never show a real product, company or person. Element bounds are available by
/// name, so annotations and click markers land on the right controls.
/// </summary>
internal sealed class SampleScene
{
    private readonly Dictionary<string, FrameworkElement> _parts;

    public SampleScene(FrameworkElement root, Dictionary<string, FrameworkElement> parts)
    {
        Root = root;
        _parts = parts;
    }

    public FrameworkElement Root { get; }

    /// <summary>A named element's bounds in the scene, in device-independent pixels.</summary>
    public Rect Bounds(string name) =>
        _parts[name].TransformToAncestor(Root).TransformBounds(new Rect(_parts[name].RenderSize));

    /// <summary>The scene as a bitmap at <paramref name="scale"/> (1.25 looks like a 125% display).</summary>
    public BitmapSource Render(double scale = 1.0)
    {
        Layout();
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(Root.ActualWidth * scale), (int)Math.Ceiling(Root.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(Root);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>The scene as an opaque image, the way a capture of it would arrive.</summary>
    public PixelBuffer Capture(double scale = 1.0)
    {
        var buffer = ImageCodec.FromBitmapSource(Render(scale));
        ImageOps.MakeOpaque(buffer);
        return buffer;
    }

    public void Layout()
    {
        Root.Measure(new Size(Root.Width, Root.Height));
        Root.Arrange(new Rect(0, 0, Root.Width, Root.Height));
        Root.UpdateLayout();
    }
}

/// <summary>State of the sample "New report" dialog for one guide step.</summary>
internal sealed class SampleDialogState
{
    public string Name { get; set; } = "";
    public bool NameFocused { get; set; }
    public string? Period { get; set; }
    public bool PeriodOpen { get; set; }
    public bool Charts { get; set; }
}

internal static class StoreSamples
{
    public static readonly Brush Text = Solid(0x1F2328), Secondary = Solid(0x5F6B7A), Stroke = Solid(0xDDE1E6),
        Surface = Solid(0xFFFFFF), Page = Solid(0xF6F7F9), Accent = Solid(0x2F6FEB), AccentSoft = Solid(0xE7EEFD);

    private static readonly FontFamily Ui = new FontFamily("Segoe UI");
    private static readonly FontFamily Icons = new FontFamily("Segoe MDL2 Assets");
    private static readonly FontFamily Mono = new FontFamily("Consolas");

    public static readonly string[][] Rows =
    {
        new[] { "Update onboarding checklist", "Design", "In progress", "Dec 12" },
        new[] { "Review release notes", "Product", "Review", "Dec 9" },
        new[] { "Prepare budget summary", "Finance", "Done", "Dec 5" },
        new[] { "Plan team workshop", "Operations", "In progress", "Dec 15" },
        new[] { "Archive old tickets", "Support", "Blocked", "Dec 18" },
        new[] { "Refresh help articles", "Support", "Done", "Dec 3" },
    };

    // ------------------------------------------------------------------ the Reports window

    /// <summary>The sample app's main window. <paramref name="rounded"/> draws it as a window on a
    /// desktop (rounded corners, outline); otherwise it is square, as a window capture is.</summary>
    public static SampleScene Reports(double width, double height, bool rounded)
    {
        var parts = new Dictionary<string, FrameworkElement>();
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(TitleBar("Reports \u2013 Sample workspace", rounded, minMax: true));

        var sidebar = new StackPanel { Margin = new Thickness(10, 14, 10, 10) };
        sidebar.Children.Add(new TextBlock { Text = "SAMPLE WORKSPACE", FontFamily = Ui, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Secondary, Margin = new Thickness(12, 0, 0, 10) });
        foreach (var (glyph, label, selected) in new[]
                 {
                     ("\uE80F", "Overview", false), ("\uE9D2", "Reports", true), ("\uE9D5", "Tasks", false),
                     ("\uE787", "Calendar", false), ("\uE716", "Team", false), ("\uE713", "Settings", false),
                 })
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Icon(glyph, 16, selected ? Accent : Secondary, new Thickness(0, 0, 12, 0)));
            row.Children.Add(Label(label, 14, selected ? FontWeights.SemiBold : FontWeights.Normal, selected ? Accent : Text));
            sidebar.Children.Add(new Border
            {
                Child = row,
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 0, 0, 2),
                CornerRadius = new CornerRadius(6),
                Background = selected ? AccentSoft : Brushes.Transparent,
            });
        }
        var side = new Border { Width = 220, Background = Page, BorderBrush = Stroke, BorderThickness = new Thickness(0, 0, 1, 0), Child = sidebar };
        if (rounded) side.CornerRadius = new CornerRadius(0, 0, 0, 8);
        DockPanel.SetDock(side, Dock.Left);
        dock.Children.Add(side);

        var main = new Grid { Margin = new Thickness(28, 22, 28, 24) };
        for (int i = 0; i < 3; i++) main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new DockPanel { LastChildFill = false };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(Named(parts, "newReport", Button("New report", "\uE710", accent: false)));
        buttons.Children.Add(Named(parts, "share", Button("Share", "\uE72D", accent: false)));
        buttons.Children.Add(Named(parts, "export", Button("Export", "\uE896", accent: true)));
        DockPanel.SetDock(buttons, Dock.Right);
        header.Children.Add(buttons);
        header.Children.Add(Label("Quarterly report", 26, FontWeights.SemiBold, Text));
        main.Children.Add(header);

        var subtitle = Label("Q3 overview \u00B7 Updated 2 hours ago", 13, FontWeights.Normal, Secondary);
        subtitle.Margin = new Thickness(0, 4, 0, 18);
        Grid.SetRow(subtitle, 1);
        main.Children.Add(subtitle);

        var cards = new UniformGrid { Columns = 3, Rows = 1, Margin = new Thickness(0, 0, 0, 16) };
        cards.Children.Add(StatCard("Open tasks", "24", "+3 this week", Secondary, new Thickness(0, 0, 8, 0)));
        cards.Children.Add(StatCard("Completed", "128", "\u25B2 18% vs. Q2", Solid(0x1C7C44), new Thickness(8, 0, 8, 0)));
        cards.Children.Add(Named(parts, "onSchedule", StatCard("On schedule", "92%", "Target 90%", Secondary, new Thickness(8, 0, 0, 0))));
        Named(parts, "cards", cards);
        Grid.SetRow(cards, 2);
        main.Children.Add(cards);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(286) });
        body.Children.Add(Named(parts, "table", Table(parts)));
        var details = Named(parts, "details", Details(parts));
        Grid.SetColumn(details, 1);
        body.Children.Add(details);
        Grid.SetRow(body, 3);
        main.Children.Add(body);

        dock.Children.Add(new Border { Background = Surface, Child = main });
        return new SampleScene(Window(dock, width, height, rounded), parts);
    }

    private static FrameworkElement StatCard(string label, string value, string note, Brush noteBrush, Thickness margin)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(label, 13, FontWeights.Normal, Secondary));
        panel.Children.Add(Label(value, 28, FontWeights.SemiBold, Text));
        panel.Children.Add(Label(note, 12, FontWeights.Normal, noteBrush));
        return Card(panel, margin, new Thickness(16, 12, 16, 12));
    }

    private static FrameworkElement Table(Dictionary<string, FrameworkElement> parts)
    {
        var grid = new Grid();
        foreach (double w in new[] { 2.3, 1.1, 1.2, 0.7 })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
        string[] heads = { "Task", "Team", "Status", "Due" };
        var headBack = new Border { Background = Page, BorderBrush = Stroke, BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(8, 8, 0, 0) };
        Grid.SetColumnSpan(headBack, 4);
        grid.Children.Add(headBack);
        for (int c = 0; c < heads.Length; c++)
        {
            var h = Label(heads[c], 12, FontWeights.SemiBold, Secondary);
            h.Margin = new Thickness(c == 0 ? 16 : 8, 0, 8, 0);
            h.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(h, c);
            grid.Children.Add(h);
        }
        for (int r = 0; r < Rows.Length; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            var line = new Border { BorderBrush = Solid(0xEEF0F3), BorderThickness = new Thickness(0, 0, 0, r == Rows.Length - 1 ? 0 : 1) };
            Grid.SetRow(line, r + 1);
            Grid.SetColumnSpan(line, 4);
            grid.Children.Add(Named(parts, "row" + r, line));
            for (int c = 0; c < 4; c++)
            {
                FrameworkElement cell = c == 2
                    ? Named(parts, "status" + r, Pill(Rows[r][2]))
                    : Label(Rows[r][c], 14, c == 0 ? FontWeights.SemiBold : FontWeights.Normal, c == 0 ? Text : Secondary);
                cell.Margin = new Thickness(c == 0 ? 16 : 8, 0, 8, 0);
                cell.VerticalAlignment = VerticalAlignment.Center;
                cell.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }
        var card = Card(grid, new Thickness(0), new Thickness(0));
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    private static FrameworkElement Pill(string status)
    {
        var (back, fore) = status switch
        {
            "Done" => (0xE5F6EC, 0x1C7C44),
            "Review" => (0xFFF4E0, 0xA15C00),
            "Blocked" => (0xFDE8E8, 0xB42318),
            _ => (0xE6F0FF, 0x1F5BD8),
        };
        return new Border
        {
            Background = Solid(back),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 2, 10, 3),
            Child = Label(status, 12, FontWeights.SemiBold, Solid(fore)),
        };
    }

    private static FrameworkElement Details(Dictionary<string, FrameworkElement> parts)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label("Workspace details", 15, FontWeights.SemiBold, Text));
        foreach (var (key, value) in new[] { ("Plan", "Business"), ("Region", "Europe (West)"), ("Members", "18"), ("Workspace ID", "WS-20481") })
        {
            var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            var v = Label(value, 13, FontWeights.SemiBold, Text);
            DockPanel.SetDock(v, Dock.Right);
            row.Children.Add(v);
            row.Children.Add(Label(key, 13, FontWeights.Normal, Secondary));
            panel.Children.Add(row);
        }
        var keyLabel = Label("Access key", 13, FontWeights.Normal, Secondary);
        keyLabel.Margin = new Thickness(0, 14, 0, 6);
        panel.Children.Add(keyLabel);
        panel.Children.Add(Named(parts, "accessKey", new Border
        {
            Background = Page,
            BorderBrush = Stroke,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new TextBlock { Text = "ak-4F7A-29C1-88D0-E5B3", FontFamily = Mono, FontSize = 13, Foreground = Text },
        }));

        var chartTitle = Label("Tasks closed per week", 13, FontWeights.Normal, Secondary);
        chartTitle.Margin = new Thickness(0, 18, 0, 8);
        panel.Children.Add(chartTitle);
        var bars = new StackPanel { Orientation = Orientation.Horizontal, Height = 64 };
        int[] values = { 18, 26, 22, 34, 30, 41, 37 };
        for (int i = 0; i < values.Length; i++)
        {
            bars.Children.Add(Named(parts, i == values.Length - 1 ? "lastBar" : "bar" + i, new Border
            {
                Width = 22,
                Height = values[i] * 1.5,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Background = i == values.Length - 1 ? Accent : Solid(0xB9CCF7),
            }));
        }
        panel.Children.Add(bars);
        var card = Card(panel, new Thickness(16, 0, 0, 0), new Thickness(16, 14, 16, 16));
        card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    // ------------------------------------------------------------------ the New report dialog

    public static SampleScene Dialog(SampleDialogState state)
    {
        var parts = new Dictionary<string, FrameworkElement>();
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(TitleBar("New report", rounded: false, minMax: false));

        var body = new StackPanel { Margin = new Thickness(28, 20, 28, 0) };
        body.Children.Add(Label("Create a report from the tasks in this workspace.", 14, FontWeights.Normal, Secondary));

        body.Children.Add(FieldLabel("Report name"));
        body.Children.Add(Named(parts, "name", Field(state.Name.Length > 0 ? state.Name : "Enter a name", state.Name.Length == 0, state.NameFocused, chevron: false)));

        var pair = new Grid();
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        var period = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        period.Children.Add(FieldLabel("Period"));
        period.Children.Add(Named(parts, "period", Field(state.Period ?? "Select a period", state.Period == null, state.PeriodOpen, chevron: true)));
        var team = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        team.Children.Add(FieldLabel("Team"));
        team.Children.Add(Field("All teams", false, false, chevron: true));
        Grid.SetColumn(team, 1);
        pair.Children.Add(period);
        pair.Children.Add(team);
        body.Children.Add(pair);

        body.Children.Add(FieldLabel("Options"));
        body.Children.Add(CheckRow(parts, "charts", "Include charts", state.Charts));
        body.Children.Add(CheckRow(parts, "copy", "Send a copy to the team", false));

        var footer = new Border
        {
            Background = Page,
            BorderBrush = Stroke,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(28, 16, 28, 16),
        };
        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        footerButtons.Children.Add(Button("Cancel", null, accent: false));
        footerButtons.Children.Add(Named(parts, "create", Button("Create", null, accent: true)));
        footer.Child = footerButtons;
        DockPanel.SetDock(footer, Dock.Bottom);
        dock.Children.Add(footer);
        dock.Children.Add(new Border { Background = Surface, Child = body });

        var overlay = new Canvas();
        var root = new Grid();
        root.Children.Add(dock);
        root.Children.Add(overlay);
        var scene = new SampleScene(Window(root, 720, 470, rounded: false), parts);
        if (state.PeriodOpen)
        {
            scene.Layout();
            var anchor = scene.Bounds("period");
            var list = new StackPanel { Margin = new Thickness(4) };
            foreach (string option in new[] { "This month", "Last month", "Last quarter", "This year" })
            {
                bool hot = option == "Last quarter";
                var item = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(10, 7, 10, 7),
                    Background = hot ? AccentSoft : Brushes.Transparent,
                    Child = Label(option, 14, FontWeights.Normal, Text),
                };
                list.Children.Add(hot ? Named(parts, "lastQuarter", item) : item);
            }
            var popup = new Border
            {
                Width = anchor.Width,
                Background = Surface,
                BorderBrush = Stroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = list,
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Direction = 270, Opacity = 0.18, Color = Colors.Black },
            };
            Canvas.SetLeft(popup, anchor.Left);
            Canvas.SetTop(popup, anchor.Bottom + 4);
            overlay.Children.Add(popup);
        }
        scene.Layout();
        return scene;
    }

    private static FrameworkElement FieldLabel(string text)
    {
        var label = Label(text, 13, FontWeights.SemiBold, Text);
        label.Margin = new Thickness(0, 16, 0, 6);
        return label;
    }

    private static FrameworkElement Field(string text, bool placeholder, bool focused, bool chevron)
    {
        var content = new DockPanel { LastChildFill = true };
        if (chevron)
        {
            var c = Icon("\uE70D", 11, Secondary, new Thickness(8, 0, 0, 0));
            DockPanel.SetDock(c, Dock.Right);
            content.Children.Add(c);
        }
        content.Children.Add(Label(text, 14, FontWeights.Normal, placeholder ? Solid(0x8A94A3) : Text));
        return new Border
        {
            Height = 36,
            Background = Surface,
            BorderBrush = focused ? Accent : Solid(0xC9CED6),
            BorderThickness = focused ? new Thickness(1, 1, 1, 2) : new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 0, 10, 0),
            Child = new Border { VerticalAlignment = VerticalAlignment.Center, Child = content },
        };
    }

    private static FrameworkElement CheckRow(Dictionary<string, FrameworkElement> parts, string name, string text, bool on)
    {
        var box = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(4),
            Background = on ? Accent : Surface,
            BorderBrush = on ? Accent : Solid(0x8A94A3),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 10, 0),
        };
        if (on)
        {
            var tick = Icon("\uE73E", 12, Brushes.White, new Thickness(0));
            tick.HorizontalAlignment = HorizontalAlignment.Center;
            box.Child = tick;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
        row.Children.Add(Named(parts, name + "Box", box));
        row.Children.Add(Label(text, 14, FontWeights.Normal, Text));
        return Named(parts, name, row);
    }

    // ------------------------------------------------------------------ building blocks

    private static FrameworkElement Window(UIElement content, double width, double height, bool rounded) => new Border
    {
        Width = width,
        Height = height,
        Background = Surface,
        BorderBrush = rounded ? Solid(0xC4C9D0) : null,
        BorderThickness = new Thickness(rounded ? 1 : 0),
        CornerRadius = new CornerRadius(rounded ? 8 : 0),
        Child = content,
        UseLayoutRounding = true,
        SnapsToDevicePixels = true,
    };

    private static FrameworkElement TitleBar(string title, bool rounded, bool minMax)
    {
        var bar = new DockPanel { Height = 40, LastChildFill = false };
        var caption = new StackPanel { Orientation = Orientation.Horizontal };
        string[] glyphs = minMax ? new[] { "\uE921", "\uE922", "\uE8BB" } : new[] { "\uE8BB" };
        foreach (string g in glyphs)
        {
            var glyph = Icon(g, 10, Text, new Thickness(0));
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            caption.Children.Add(new Border { Width = 46, Child = glyph });
        }
        DockPanel.SetDock(caption, Dock.Right);
        bar.Children.Add(caption);
        var appIcon = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(4),
            Background = Accent,
            Margin = new Thickness(14, 0, 10, 0),
            Child = Icon("\uE9D2", 11, Brushes.White, new Thickness(0)),
        };
        ((TextBlock)appIcon.Child).HorizontalAlignment = HorizontalAlignment.Center;
        bar.Children.Add(appIcon);
        var label = Label(title, 12, FontWeights.Normal, Text);
        label.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(label);
        appIcon.VerticalAlignment = VerticalAlignment.Center;
        var border = new Border
        {
            Background = Solid(0xF0F2F5),
            BorderBrush = Stroke,
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(rounded ? 7 : 0, rounded ? 7 : 0, 0, 0),
            Child = bar,
        };
        DockPanel.SetDock(border, Dock.Top);
        return border;
    }

    private static Border Card(UIElement child, Thickness margin, Thickness padding) => new Border
    {
        Background = Surface,
        BorderBrush = Solid(0xE3E6EA),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Margin = margin,
        Padding = padding,
        Child = child,
    };

    private static FrameworkElement Button(string text, string? glyph, bool accent)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null) row.Children.Add(Icon(glyph, 13, accent ? Brushes.White : Text, new Thickness(0, 0, 8, 0)));
        row.Children.Add(Label(text, 14, FontWeights.SemiBold, accent ? Brushes.White : Text));
        return new Border
        {
            Background = accent ? Accent : Surface,
            BorderBrush = accent ? Accent : Solid(0xC9CED6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(14, 6, 14, 7),
            Margin = new Thickness(8, 0, 0, 0),
            MinWidth = 88,
            Child = new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = row },
        };
    }

    private static TextBlock Label(string text, double size, FontWeight weight, Brush brush) => new TextBlock
    {
        Text = text,
        FontFamily = Ui,
        FontSize = size,
        FontWeight = weight,
        Foreground = brush,
    };

    private static TextBlock Icon(string glyph, double size, Brush brush, Thickness margin) => new TextBlock
    {
        Text = glyph,
        FontFamily = Icons,
        FontSize = size,
        Foreground = brush,
        Margin = margin,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static T Named<T>(Dictionary<string, FrameworkElement> parts, string name, T element) where T : FrameworkElement
    {
        parts[name] = element;
        return element;
    }

    public static SolidColorBrush Solid(int rgb)
    {
        var b = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    // ------------------------------------------------------------------ composition

    public const int CanvasWidth = 1920, CanvasHeight = 1080;

    /// <summary>A soft, light background for the listing screenshots (and the sample desktop).</summary>
    public static UIElement Backdrop()
    {
        var grid = new Grid { Width = CanvasWidth, Height = CanvasHeight };
        grid.Children.Add(new Border
        {
            Background = new LinearGradientBrush(Color.FromRgb(0xEE, 0xF2, 0xF9), Color.FromRgb(0xD8, 0xE1, 0xF1), new Point(0, 0), new Point(1, 1)),
        });
        grid.Children.Add(new Border { Background = Glow(Color.FromArgb(0x38, 0x25, 0x7B, 0xFF), new Point(0.12, 0.1), 0.55) });
        grid.Children.Add(new Border { Background = Glow(Color.FromArgb(0x2C, 0x8E, 0x4E, 0xF0), new Point(0.9, 0.95), 0.6) });
        return grid;
    }

    private static Brush Glow(Color color, Point centre, double radius) => new RadialGradientBrush
    {
        Center = centre,
        GradientOrigin = centre,
        RadiusX = radius,
        RadiusY = radius * CanvasWidth / CanvasHeight,
        GradientStops = { new GradientStop(color, 0), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1) },
    };

    /// <summary>One bitmap placed on the canvas at whole pixels, 1:1, with a window shadow.</summary>
    public sealed class Layer
    {
        public Layer(BitmapSource image, int x, int y, double cornerRadius, bool shadow = true, bool outline = true)
        {
            Image = image;
            X = x;
            Y = y;
            CornerRadius = cornerRadius;
            Shadow = shadow;
            Outline = outline;
        }

        public BitmapSource Image { get; }
        public int X { get; }
        public int Y { get; }
        public double CornerRadius { get; }
        public bool Shadow { get; }
        public bool Outline { get; }
        public int Width => Image.PixelWidth;
        public int Height => Image.PixelHeight;

        /// <summary>Centred on the canvas.</summary>
        public static Layer Centred(BitmapSource image, double cornerRadius) =>
            new Layer(image, (CanvasWidth - image.PixelWidth) / 2, (CanvasHeight - image.PixelHeight) / 2, cornerRadius);
    }

    /// <summary>The backdrop with the layers on it (in order), plus extra elements on top, as an
    /// opaque 1920 x 1080 image.</summary>
    public static BitmapSource Compose(IEnumerable<Layer> layers, params UIElement[] extras)
    {
        var canvas = new Canvas { Width = CanvasWidth, Height = CanvasHeight, UseLayoutRounding = true, SnapsToDevicePixels = true, ClipToBounds = true };
        canvas.Children.Add(Backdrop());
        foreach (var layer in layers)
        {
            var host = new Grid { Width = layer.Width, Height = layer.Height };
            var radius = new CornerRadius(layer.CornerRadius);
            var picture = new Border
            {
                CornerRadius = radius,
                Background = new ImageBrush(layer.Image) { Stretch = Stretch.Fill },
            };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);
            if (layer.Shadow)
                picture.Effect = new DropShadowEffect { BlurRadius = 48, ShadowDepth = 14, Direction = 270, Opacity = 0.26, Color = Color.FromRgb(0x10, 0x18, 0x30) };
            host.Children.Add(picture);
            if (layer.Outline)
                host.Children.Add(new Border { CornerRadius = radius, BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)) });
            Canvas.SetLeft(host, layer.X);
            Canvas.SetTop(host, layer.Y);
            canvas.Children.Add(host);
        }
        foreach (var extra in extras) canvas.Children.Add(extra);
        canvas.Measure(new Size(CanvasWidth, CanvasHeight));
        canvas.Arrange(new Rect(0, 0, CanvasWidth, CanvasHeight));
        canvas.UpdateLayout();
        var rtb = new RenderTargetBitmap(CanvasWidth, CanvasHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(canvas);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>A window as WPF draws it, at <paramref name="scale"/> times its size in
    /// device-independent pixels (vector content stays sharp; use 1 when it shows a bitmap).</summary>
    public static BitmapSource RenderWindow(Window window, double scale)
    {
        window.UpdateLayout();
        int w = (int)Math.Ceiling(window.ActualWidth * scale), h = (int)Math.Ceiling(window.ActualHeight * scale);
        var rtb = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(window);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>An element inside a shown window, at its own size times <paramref name="scale"/>,
    /// on <paramref name="background"/> with rounded corners (a flyout's own background is see-through
    /// where Windows draws an acrylic backdrop behind it, which a rendering does not have).</summary>
    public static BitmapSource RenderElement(FrameworkElement element, double scale, Brush? background = null, double cornerRadius = 0)
    {
        element.UpdateLayout();
        double w = Math.Max(1, element.ActualWidth), h = Math.Max(1, element.ActualHeight);
        var offset = VisualTreeHelper.GetOffset(element);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (background != null) dc.DrawRoundedRectangle(background, null, new Rect(0, 0, w, h), cornerRadius, cornerRadius);
            dc.DrawRectangle(new VisualBrush(element)
            {
                Stretch = Stretch.Fill,
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(offset.X, offset.Y, w, h),
            }, null, new Rect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>Writes an opaque 24-bit PNG (the Store wants no transparency).</summary>
    public static void SavePng(BitmapSource image, string path)
    {
        var opaque = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(opaque));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
