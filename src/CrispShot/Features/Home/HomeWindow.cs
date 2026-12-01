using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CrispShot.Core.Hotkeys;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Home;

/// <summary>
/// The main window: a tile per capture and tool action with its shortcut, the newest captures,
/// and the way to settings and shortcuts. A tile hides the window and waits until it is off the
/// screen before the action runs, so the window is never in a capture.
/// </summary>
internal sealed class HomeWindow : FluentWindow
{
    private const string HotkeysPage = "Hotkeys";
    private const double ThumbWidth = 120, ThumbHeight = 68;
    private static readonly TimeSpan HideTimeout = TimeSpan.FromMilliseconds(500);

    private readonly AppServices _services;
    private readonly InfoBar _startMenuOffer;
    private readonly StackPanel _captureTiles = new StackPanel();
    private readonly StackPanel _toolTiles = new StackPanel();
    private readonly StackPanel _recentRow = new StackPanel { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _recentScroll;
    private readonly TextBlock _recentEmpty;
    private int _recentGeneration;

    public HomeWindow(AppServices services)
    {
        _services = services;
        Title = AppInfo.Name;
        // Wide enough for the longest title beside three key caps; tall enough for the tiles and
        // the recent captures without scrolling.
        Width = 760;
        Height = 540;
        MinWidth = 680;
        MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ActionRunner = id => _services.Execute(id);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var body = new StackPanel { Margin = new Thickness(24, 8, 24, 16) };
        _startMenuOffer = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            Title = "Add " + AppInfo.Name + " to the Start menu?",
            Message = "Find it in Start like your other apps. You can change this later in Settings.",
            IsClosable = true,
            Margin = new Thickness(0, 0, 0, 16),
        };
        var add = Ui.Button("Add to Start menu");
        add.Click += (_, _) => AcceptStartMenuOffer();
        _startMenuOffer.Content = add;
        _startMenuOffer.Closed += (_, _) => DismissStartMenuOffer();
        body.Children.Add(_startMenuOffer);

        var groups = new Grid { Margin = new Thickness(0, 0, 0, 24) };
        groups.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        groups.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        groups.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        groups.Children.Add(Group("Capture", _captureTiles));
        var tools = Group("Tools", _toolTiles);
        Grid.SetColumn(tools, 2);
        groups.Children.Add(tools);
        body.Children.Add(groups);

        body.Children.Add(Header("Recent captures"));
        _recentScroll = new ScrollViewer
        {
            Content = _recentRow,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(0, 0, 0, 8),
            Focusable = false,
        };
        AutomationProperties.SetName(_recentRow, "Recent captures");
        body.Children.Add(_recentScroll);
        _recentEmpty = Ui.Text("No captures yet. Pictures you capture and save appear here.", "BodySecondaryTextStyle");
        _recentEmpty.Visibility = Visibility.Collapsed;
        _recentEmpty.Margin = new Thickness(0, 4, 0, 8);
        body.Children.Add(_recentEmpty);

        var scroll = new ScrollViewer
        {
            Content = body,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        root.Children.Add(scroll);

        var footer = Footer();
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        Content = root;

        BuildTiles();
        UpdateStartMenuOffer();
        _services.HotkeysChanged += OnHotkeysChanged;
        _services.Store.Changed += OnSettingsChanged;
        SourceInitialized += (_, _) => HomeNative.DisableTransitions(new WindowInteropHelper(this).Handle);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RefreshRecent();
        };
        Loaded += (_, _) => Tiles.FirstOrDefault()?.Focus();
        Closed += (_, _) =>
        {
            _services.HotkeysChanged -= OnHotkeysChanged;
            _services.Store.Changed -= OnSettingsChanged;
        };
    }

    /// <summary>Runs an action by id after a tile hid the window. The self-test swaps it to see
    /// the window state at the moment the action would start.</summary>
    internal Action<string> ActionRunner { get; set; }

    /// <summary>Every action tile, Capture first, then Tools.</summary>
    internal IReadOnlyList<Button> Tiles =>
        _captureTiles.Children.OfType<Button>().Concat(_toolTiles.Children.OfType<Button>()).ToList();

    /// <summary>The recent capture buttons; their Tag is the file path.</summary>
    internal IReadOnlyList<Button> RecentItems => _recentRow.Children.OfType<Button>().ToList();

    internal bool RecentEmptyShown => _recentEmpty.Visibility == Visibility.Visible;

    /// <summary>Set once a refresh of the recent captures has been shown (self-test).</summary>
    internal int RecentLoads { get; private set; }

    internal InfoBar StartMenuOffer => _startMenuOffer;

    internal Button ChangeShortcutsButton { get; private set; } = null!;

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!IsVisible) Show();
        if (!Activate())
        {
            // Windows refuses SetForegroundWindow from a background process; a topmost toggle
            // still raises the window above the others.
            Topmost = true;
            Topmost = false;
        }
    }

    /// <summary>Hides the window and returns once it is gone from the screen: not visible, and
    /// DWM has composed frames without it (its fade animation is turned off).</summary>
    internal async Task HideCompletelyAsync()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        Hide();
        var sw = Stopwatch.StartNew();
        while (hwnd != IntPtr.Zero && HomeNative.IsWindowVisible(hwnd) && sw.Elapsed < HideTimeout)
            await Task.Delay(10);
        await Task.Run(() =>
        {
            HomeNative.WaitForComposition();
            HomeNative.WaitForComposition();
        });
        // Software rendering and remote sessions can present one frame late.
        await Task.Delay(50);
    }

    /// <summary>Lists the recent captures again (background decode, newest first).</summary>
    internal void RefreshRecent()
    {
        int generation = ++_recentGeneration;
        string folder = Paths.ResolveCaptureFolder(_services.Settings.Capture);
        Task.Run(() => RecentCaptureLoader.Load(folder)).ContinueWith(t =>
        {
            if (t.IsFaulted) Log.Warn("Could not list the recent captures.", t.Exception?.GetBaseException());
            var items = t.IsFaulted ? new RecentCapture[0] : t.Result;
            _services.RunOnUi(() =>
            {
                if (generation != _recentGeneration) return;
                ShowRecent(items);
            });
        }, TaskScheduler.Default);
    }

    private void ShowRecent(IReadOnlyList<RecentCapture> items)
    {
        _recentRow.Children.Clear();
        foreach (var item in items) _recentRow.Children.Add(RecentItem(item));
        _recentScroll.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _recentEmpty.Visibility = items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentLoads++;
    }

    private Button RecentItem(RecentCapture item)
    {
        var image = new Image
        {
            Source = item.Thumbnail,
            Stretch = Stretch.UniformToFill,
            Width = ThumbWidth,
            Height = ThumbHeight,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            Child = image,
            Width = ThumbWidth,
            Height = ThumbHeight,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
        };
        frame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");

        string path = item.Path;
        string name = System.IO.Path.GetFileName(path);
        var button = new Button { Content = frame, Tag = path, Padding = new Thickness(4), Margin = new Thickness(0, 0, 8, 0), ToolTip = name };
        button.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        AutomationProperties.SetName(button, name);
        AutomationProperties.SetHelpText(button, "Opens the capture in the editor. More options in the context menu.");
        button.Click += (_, _) => _services.Guard("Opening the capture", () => _services.Editor.OpenFile(path));

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Copy", Glyphs.Copy, () => WithImage(path, "Copying the capture", ClipboardService.SetImage)));
        menu.Items.Add(MenuItem("Pin", Glyphs.Pin, () => WithImage(path, "Pinning the capture", img => _services.Pins.Pin(img))));
        menu.Items.Add(MenuItem("Show in folder", Glyphs.FolderOpen, () => Paths.RevealInExplorer(path)));
        button.ContextMenu = menu;
        return button;
    }

    private MenuItem MenuItem(string header, string glyph, Action action)
    {
        var item = new MenuItem { Header = header, Icon = glyph };
        item.Click += (_, _) => _services.Guard(header, action);
        return item;
    }

    /// <summary>Loads the full image off the UI thread, then uses it on the UI thread.</summary>
    private void WithImage(string path, string what, Action<Core.Imaging.PixelBuffer> use)
    {
        Task.Run(() => ImageCodec.Load(path)).ContinueWith(t =>
        {
            if (t.IsFaulted)
            {
                var ex = t.Exception?.GetBaseException();
                Log.Warn(what + " failed (" + ex?.GetType().Name + ").");
                _services.RunOnUi(() => _services.Toasts.ShowMessage("Could not open the capture",
                    "The file may have been moved or deleted.", ToastKind.Warning));
                return;
            }
            _services.RunOnUi(() => _services.Guard(what, () => use(t.Result)));
        }, TaskScheduler.Default);
    }

    private void BuildTiles()
    {
        Fill(_captureTiles, ActionGroups.Capture);
        Fill(_toolTiles, ActionGroups.Tools);
    }

    private void Fill(StackPanel panel, string group)
    {
        bool hadFocus = panel.IsKeyboardFocusWithin;
        int focused = panel.Children.OfType<Button>().ToList().FindIndex(b => b.IsKeyboardFocused);
        panel.Children.Clear();
        foreach (var action in _services.Actions.Where(a => a.Group == group).OrderBy(a => a.Order))
            panel.Children.Add(Tile(action));
        if (hadFocus && focused >= 0 && focused < panel.Children.Count) ((UIElement)panel.Children[focused]).Focus();
    }

    private Button Tile(AppAction action)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Ui.Icon(action.Glyph);
        icon.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(icon);
        var title = new TextBlock { Text = action.CurrentTitle, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        var (shortcut, spoken) = Shortcut(action);
        shortcut.Margin = new Thickness(12, 0, 0, 0);
        shortcut.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(shortcut, 2);
        grid.Children.Add(shortcut);

        var tile = new Button
        {
            Content = grid,
            Tag = action.Id,
            Height = 36,
            ToolTip = action.CurrentTitle,
            Padding = new Thickness(12, 0, 8, 0),
            Margin = new Thickness(0, 0, 0, 4),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(tile, action.CurrentTitle);
        AutomationProperties.SetHelpText(tile, spoken);
        string id = action.Id;
        tile.Click += (_, _) => RunTile(id);
        return tile;
    }

    /// <summary>The shortcut cell: key caps, a warning when Windows refused the combination, or
    /// "No shortcut". Returns the element and its text for screen readers.</summary>
    private (FrameworkElement Element, string Spoken) Shortcut(AppAction action)
    {
        var gesture = action.AllowHotkey ? _services.GetHotkey(action.Id) : null;
        if (gesture == null)
        {
            var none = Ui.Text("No shortcut", "CaptionSecondaryTextStyle");
            none.TextWrapping = TextWrapping.NoWrap;
            return (none, "No shortcut");
        }
        string keys = gesture.ToDisplayString();
        var caps = Ui.KeyCaps(keys);
        if (_services.GetHotkeyStatus(action.Id) == HotkeyStatus.Registered) return (caps, "Shortcut " + keys);

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var warning = Ui.Icon(Glyphs.Warning, "WarningBrush");
        warning.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(warning);
        row.Children.Add(caps);
        row.ToolTip = "Another app is using " + keys + ". Choose a different shortcut with Change shortcuts.";
        return (row, "Shortcut " + keys + " is not available");
    }

    private async void RunTile(string actionId)
    {
        try
        {
            await HideCompletelyAsync();
            ActionRunner(actionId);
        }
        catch (Exception ex)
        {
            ErrorGuard.Report("Running an action from the main window", ex);
        }
    }

    private Border Footer()
    {
        var bar = new Grid();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // The way to rebind shortcuts is easy to miss in Settings, so it is the primary button here.
        ChangeShortcutsButton = Ui.Button("Change shortcuts", Glyphs.Keyboard, "AccentButtonStyle");
        AutomationProperties.SetHelpText(ChangeShortcutsButton, "Opens Settings on the Hotkeys page, where every shortcut can be changed.");
        ChangeShortcutsButton.Click += (_, _) => _services.Guard("Opening the hotkeys", () => _services.SettingsUi.Show(HotkeysPage));
        bar.Children.Add(ChangeShortcutsButton);

        var links = new StackPanel { Orientation = Orientation.Horizontal };
        var folder = Ui.Button("Open captures folder", Glyphs.Folder, "SubtleButtonStyle");
        folder.Click += (_, _) => _services.Execute(ActionIds.OpenCapturesFolder);
        folder.Margin = new Thickness(0, 0, 4, 0);
        links.Children.Add(folder);
        var settings = Ui.Button("Settings", Glyphs.Settings, "SubtleButtonStyle");
        settings.Click += (_, _) => _services.Guard("Opening settings", () => _services.SettingsUi.Show());
        links.Children.Add(settings);
        Grid.SetColumn(links, 2);
        bar.Children.Add(links);

        var border = new Border { Child = bar, Padding = new Thickness(24, 12, 24, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        border.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
        return border;
    }

    private static FrameworkElement Group(string title, StackPanel tiles)
    {
        var panel = new StackPanel();
        panel.Children.Add(Header(title));
        AutomationProperties.SetName(tiles, title);
        panel.Children.Add(tiles);
        return panel;
    }

    private static TextBlock Header(string text)
    {
        var header = Ui.Text(text, "BodyStrongTextStyle");
        header.Margin = new Thickness(0, 0, 0, 8);
        return header;
    }

    private void OnHotkeysChanged(object? sender, EventArgs e) => _services.Guard("Showing the shortcuts", BuildTiles);

    private void OnSettingsChanged(object? sender, EventArgs e) => _services.Guard("Updating the main window", UpdateStartMenuOffer);

    private void UpdateStartMenuOffer()
    {
        var general = _services.Settings.General;
        _startMenuOffer.IsOpen = !general.ShowInStartMenu && !general.StartMenuOfferDone;
    }

    private void AcceptStartMenuOffer()
    {
        // The shell creates the shortcut on the settings change and puts the setting back (with
        // a message) if Windows refuses.
        _services.Store.Update(s =>
        {
            s.General.ShowInStartMenu = true;
            s.General.StartMenuOfferDone = true;
        });
        Log.Info("Start menu offer accepted.");
    }

    internal void DismissStartMenuOffer()
    {
        if (_services.Settings.General.StartMenuOfferDone) return;
        _services.Store.Update(s => s.General.StartMenuOfferDone = true);
    }
}
