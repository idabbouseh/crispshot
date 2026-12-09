using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Core.Imaging;
using CrispShot.Core.Naming;
using CrispShot.Core.Settings;
using CrispShot.Features.Editor;
using CrispShot.Features.Guides;
using CrispShot.Features.Settings;
using CrispShot.Features.Toast;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Home;

/// <summary>One thumbnail in the Recent row: an item of this run, or a file from the captures folder.</summary>
internal sealed class RecentEntry
{
    public RecentEntry(WorkspaceItem? item, string? path, BitmapSource? thumbnail, bool isRecording, bool isGuide = false)
    {
        IsGuide = isGuide;
        Item = item;
        Path = path;
        Thumbnail = thumbnail;
        IsRecording = isRecording;
    }

    public WorkspaceItem? Item { get; }
    public string? Path { get; }
    public BitmapSource? Thumbnail { get; }
    public bool IsRecording { get; }
    /// <summary>The open guide (shown first while one is open).</summary>
    public bool IsGuide { get; }
    public string Name => Item?.Name ?? System.IO.Path.GetFileName(Path ?? "");
}

/// <summary>
/// The main window (0.3): large action buttons on the left, the current screenshot with its
/// editing tools on the right, and the recent captures along the bottom. Every capture opens
/// here (unless "After a capture" says otherwise). A button that starts a capture hides the
/// window and waits until it is off the screen, so the window is never in a capture.
/// </summary>
internal sealed class HomeWindow : FluentWindow
{
    public const double DefaultWidth = 1100, DefaultHeight = 720, MinimumWidth = 860, MinimumHeight = 560;
    private const string HotkeysPage = "Hotkeys";
    // Large enough to recognise a screenshot at a glance; the width follows the image within limits.
    // In a short window (near the minimum height) they shrink so the screenshot keeps its room.
    private const double ThumbHeight = 116, ShortThumbHeight = 80, ShortWindowHeight = 680, MinThumbWidth = 88, MaxThumbWidth = 232;
    private static readonly TimeSpan HideTimeout = TimeSpan.FromMilliseconds(500);

    private readonly AppServices _services;
    private readonly Workspace _workspace;
    private readonly HomeSidebar _sidebar;
    private readonly InfoBar _whatsNew;
    private readonly InfoBar _startMenuOffer;
    private readonly InfoBar _recoverOffer;
    private readonly GuideHost? _guides;
    private readonly GuideView? _guideView;
    private readonly Border _recentFrame;
    private readonly EditorView _editor;
    private readonly FrameworkElement _empty;
    private readonly TextBlock _emptyText;
    private readonly ContentControl _emptyKeys = new ContentControl { Focusable = false, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Grid _recording;
    private readonly StackPanel _recentRow = new StackPanel { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _recentScroll;
    private readonly TextBlock _recentEmpty;
    private IReadOnlyList<RecentCapture> _folderItems = new RecentCapture[0];
    private int _recentGeneration;
    private double _thumbHeight = ThumbHeight;
    /// <summary>Where the wheel is taking the Recent row before the next layout pass applies it.</summary>
    private double? _wheelTarget;
    /// <summary>The height of the theme's horizontal scroll bar (Controls.Base.xaml).</summary>
    private const double RecentScrollBarHeight = 12;

    public HomeWindow(AppServices services, Workspace workspace)
    {
        _services = services;
        _workspace = workspace;
        Title = AppInfo.Name;
        Width = DefaultWidth;
        Height = DefaultHeight;
        MinWidth = MinimumWidth;
        MinHeight = MinimumHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowDrop = true;
        UseLayoutRounding = true;
        ActionRunner = id => _services.Execute(id);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _sidebar = new HomeSidebar(services, RunAction,
            () => _services.Guard("Opening the hotkeys", () => _services.SettingsUi.Show(HotkeysPage)));
        var sidebarFrame = new Border { Child = _sidebar, BorderThickness = new Thickness(0, 0, 1, 0) };
        sidebarFrame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        root.Children.Add(sidebarFrame);

        var pane = new Grid();
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(pane, 1);
        root.Children.Add(pane);

        _whatsNew = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            IsClosable = true,
            IsOpen = false,
            Margin = new Thickness(12, 12, 12, 0),
        };
        var gotIt = Ui.Button("Got it");
        gotIt.Click += (_, _) => _services.Guard("Closing the note", DismissWhatsNew);
        _whatsNew.Content = gotIt;
        _whatsNew.Closed += (_, _) => _services.Guard("Closing the note", DismissWhatsNew);
        AutomationProperties.SetName(_whatsNew, "What's new");
        _startMenuOffer = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            Title = "Add " + AppInfo.Name + " to the Start menu?",
            Message = "Find it in Start like your other apps. You can change this later in Settings.",
            IsClosable = true,
            Margin = new Thickness(12, 12, 12, 0),
        };
        var add = Ui.Button("Add to Start menu");
        add.Click += (_, _) => AcceptStartMenuOffer();
        _startMenuOffer.Content = add;
        _startMenuOffer.Closed += (_, _) => DismissStartMenuOffer();
        _recoverOffer = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Recover your guide?",
            Message = "A guide was still open when " + AppInfo.Name + " last closed. Its working copy has your latest changes.",
            IsClosable = false,
            Margin = new Thickness(12, 12, 12, 0),
        };
        var recoverButtons = new StackPanel { Orientation = Orientation.Horizontal };
        var recover = Ui.Button("Recover", null, "AccentButtonStyle");
        recover.Click += (_, _) => _services.Guard("Recovering the guide", RecoverGuide);
        var discard = Ui.Button("Discard");
        discard.Margin = new Thickness(8, 0, 0, 0);
        discard.Click += (_, _) => _services.Guard("Discarding the guide", () =>
        {
            _guides?.DiscardRecoverable();
            UpdateRecoverOffer();
        });
        recoverButtons.Children.Add(recover);
        recoverButtons.Children.Add(discard);
        _recoverOffer.Content = recoverButtons;
        var offers = new StackPanel();
        offers.Children.Add(_whatsNew);
        offers.Children.Add(_startMenuOffer);
        offers.Children.Add(_recoverOffer);
        pane.Children.Add(offers);

        var content = new Grid();
        Grid.SetRow(content, 1);
        pane.Children.Add(content);
        _editor = new EditorView { Services = services, Visibility = Visibility.Collapsed };
        _editor.MinimizeRequested += (_, _) => Minimize();
        _editor.Copied += (_, _) => _workspace.FlushCurrent();
        _editor.Saved += (_, _) => OnEditorSaved();
        _editor.ImageMenuProvider = CaptureMenu;
        content.Children.Add(_editor);
        (_empty, _emptyText) = EmptyState();
        content.Children.Add(_empty);
        _recording = new Grid { Visibility = Visibility.Collapsed, Margin = new Thickness(24) };
        content.Children.Add(_recording);
        _guides = services.GuideWorkspace as GuideHost;
        if (_guides != null)
        {
            _guideView = new GuideView(services, _guides) { Visibility = Visibility.Collapsed };
            content.Children.Add(_guideView);
        }

        var recent = new StackPanel { Margin = new Thickness(12, 8, 12, 4) };
        var header = Ui.Text("Recent", "CaptionSecondaryTextStyle");
        header.Margin = new Thickness(4, 0, 0, 4);
        recent.Children.Add(header);
        _recentScroll = new ScrollViewer
        {
            Content = _recentRow,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // The theme's scroll bar floats over the content; this row gives it a strip of its own
            // under the thumbnails so it never covers them and is never cut off.
            Padding = new Thickness(0, 0, 0, RecentScrollBarHeight),
            Focusable = false,
        };
        _recentScroll.PreviewMouseWheel += OnRecentWheel;
        _recentScroll.ScrollChanged += (_, _) =>
        {
            _wheelTarget = null;
            ThickenRecentBar();
        };
        _recentScroll.Loaded += (_, _) => ThickenRecentBar();
        AutomationProperties.SetName(_recentRow, "Recent captures");
        recent.Children.Add(_recentScroll);
        _recentEmpty = Ui.Text("No captures yet. Screenshots and recordings you take appear here.", "BodySecondaryTextStyle");
        _recentEmpty.Visibility = Visibility.Collapsed;
        _recentEmpty.Margin = new Thickness(4, 4, 0, 4);
        _recentEmpty.Height = ThumbHeight + 8;
        recent.Children.Add(_recentEmpty);
        _recentFrame = new Border { Child = recent, BorderThickness = new Thickness(0, 1, 0, 0) };
        _recentFrame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        _recentFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceAltBrush");
        Grid.SetRow(_recentFrame, 2);
        pane.Children.Add(_recentFrame);
        Content = root;

        UpdateWhatsNew();
        UpdateStartMenuOffer();
        UpdateRecoverOffer();
        UpdateEmptyText();
        ShowCurrent();
        _services.HotkeysChanged += OnHotkeysChanged;
        _services.Store.Changed += OnSettingsChanged;
        _workspace.Changed += OnWorkspaceChanged;
        if (_guides != null) _guides.StateChanged += OnGuideChanged;
        SourceInitialized += (_, _) => HomeNative.DisableTransitions(new WindowInteropHelper(this).Handle);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RefreshRecent();
        };
        StateChanged += (_, _) =>
        {
            // The file should show the markup by the time the user pastes or attaches it.
            if (WindowState == WindowState.Minimized) _services.Guard("Saving your changes", () => _workspace.FlushCurrent());
        };
        KeyDown += OnKeyDown;
        DragOver += (_, e) =>
        {
            e.Effects = DroppedImages(e).Count > 0 ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += OnDrop;
        Loaded += (_, _) =>
        {
            if (GuideShown) _guideView!.Steps.Focus();
            else if (_workspace.Current?.Session != null) _editor.FocusCanvas();
            else Tiles.FirstOrDefault()?.Focus();
        };
        Closing += OnClosingWindow;
        Closed += (_, _) =>
        {
            _editor.Attach(null);
            _guideView?.Detach();
            if (_guides != null) _guides.StateChanged -= OnGuideChanged;
            _services.HotkeysChanged -= OnHotkeysChanged;
            _services.Store.Changed -= OnSettingsChanged;
            _workspace.Changed -= OnWorkspaceChanged;
        };
    }

    /// <summary>Runs an action by id (after hiding the window for a capture). The self-test swaps
    /// it to see the window state at the moment the action would start.</summary>
    internal Action<string> ActionRunner { get; set; }

    /// <summary>Every action button in the sidebar, large ones first; Tag is the action id.</summary>
    internal IReadOnlyList<Button> Tiles => _sidebar.LargeButtons.Concat(_sidebar.CompactButtons).ToList();

    internal HomeSidebar Sidebar => _sidebar;

    internal EditorView Editor => _editor;

    internal bool EmptyStateShown => _empty.Visibility == Visibility.Visible;

    /// <summary>The Guide view, when the Guide module is installed.</summary>
    internal GuideView? GuideView => _guideView;

    /// <summary>The right pane shows the open guide.</summary>
    internal bool GuideShown => _guides?.Shown == true && _guides.Current != null && _guideView != null;

    internal InfoBar RecoverOffer => _recoverOffer;

    internal bool RecordingShown => _recording.Visibility == Visibility.Visible;

    /// <summary>The Recent row's buttons; their Tag is a <see cref="RecentEntry"/>.</summary>
    internal IReadOnlyList<Button> RecentItems => _recentRow.Children.OfType<Button>().ToList();

    /// <summary>The Recent row's scroll viewer and its panel of thumbnails (self-test).</summary>
    internal ScrollViewer RecentScroll => _recentScroll;

    internal Panel RecentRow => _recentRow;

    internal bool RecentEmptyShown => _recentEmpty.Visibility == Visibility.Visible;

    /// <summary>Counts the times the captures folder listing was shown (self-test).</summary>
    internal int RecentLoads { get; private set; }

    internal InfoBar StartMenuOffer => _startMenuOffer;

    /// <summary>The "What's new" note shown once after an update.</summary>
    internal InfoBar WhatsNewNote => _whatsNew;

    /// <summary>The note's "Got it" button (self-test).</summary>
    internal Button WhatsNewGotIt => (Button)_whatsNew.Content;

    internal Button ChangeShortcutsButton => _sidebar.ChangeShortcutsButton;

    /// <summary>Normal (not minimised or maximised) bounds in physical pixels, last seen.</summary>
    internal Core.Geometry.RectI? NormalBounds { get; private set; }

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
        if (!GuideShown && _workspace.Current?.Session != null) _editor.FocusCanvas();
    }

    /// <summary>Minimises the window (Esc, or Enter with "Minimise after copy").</summary>
    public void Minimize() => WindowState = WindowState.Minimized;

    /// <summary>Hides the window and returns once it is gone from the screen: not visible, and
    /// DWM has composed frames without it (its fade animation is turned off).</summary>
    internal async Task HideCompletelyAsync()
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        _workspace.FlushCurrent();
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

    internal void RememberBounds()
    {
        if (WindowState != WindowState.Normal || !IsVisible) return;
        NormalBounds = WindowUtil.GetBoundsPhysical(this);
    }

    // ------------------------------------------------------------------ actions

    /// <summary>Captures and screen tools hide the window first; the others run in place.</summary>
    internal static bool HidesWindow(AppAction? action) =>
        action != null && (action.Group == ActionGroups.Capture || action.Id == ActionIds.Record || action.Id == ActionIds.GrabText);

    private async void RunAction(string actionId)
    {
        try
        {
            if (!HidesWindow(_services.FindAction(actionId)))
            {
                ActionRunner(actionId);
                return;
            }
            await HideCompletelyAsync();
            // The overlay is modal, so a region capture is finished (or cancelled) when this returns.
            ActionRunner(actionId);
            // Come back when the flow ends without opening the window (cancelled, a preview, text grab).
            while (_services.Capture.IsBusy && !IsVisible) await Task.Delay(250);
            if (!IsVisible && IsLoaded) BringToFront();
        }
        catch (Exception ex)
        {
            ErrorGuard.Report("Running an action from the main window", ex);
        }
    }

    // ------------------------------------------------------------------ current item

    private void OnWorkspaceChanged(object? sender, EventArgs e) => _services.Guard("Updating the main window", () =>
    {
        ShowCurrent();
        ShowRecent();
    });

    private void OnGuideChanged(object? sender, EventArgs e) => _services.Guard("Updating the main window", () =>
    {
        ShowCurrent();
        ShowRecent();
        UpdateRecoverOffer();
    });

    private void ShowCurrent()
    {
        bool guide = GuideShown;
        if (_guideView != null) _guideView.Visibility = guide ? Visibility.Visible : Visibility.Collapsed;
        // The guide has its own list of steps; the Recent row (with the guide first) comes back with an image.
        _recentFrame.Visibility = guide ? Visibility.Collapsed : Visibility.Visible;
        var item = guide ? null : _workspace.Current;
        bool image = item?.Session != null;
        bool recording = item?.IsRecording == true;
        _editor.Attach(image ? item!.Session : null);
        _editor.Visibility = image ? Visibility.Visible : Visibility.Collapsed;
        _recording.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = !image && !recording && !guide ? Visibility.Visible : Visibility.Collapsed;
        if (recording) BuildRecordingPanel(item!);
    }

    private void OnEditorSaved()
    {
        var item = _workspace.Current;
        if (item?.Session != null && item.FilePath != item.Session.FilePath)
        {
            // Save as: the new file holds the markup. Whether it may be written automatically
            // from now on depends on where it is.
            item.FilePath = item.Session.FilePath;
            item.OwnsFile = item.FilePath != null && _workspace.IsCaptureFile(item.FilePath);
            item.Session.ChangedSinceWrite = false;
        }
        if (item?.Session != null) _workspace.FlushCurrent();
        ShowRecent();
    }

    private (FrameworkElement, TextBlock) EmptyState()
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 440, Margin = new Thickness(24) };
        var icon = Ui.Icon(Glyphs.Region, "AccentTextBrush");
        icon.FontSize = 48;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(icon);
        var title = Ui.Text("Take a screenshot", "SubtitleTextStyle");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(title);
        var text = Ui.Text("", "BodySecondaryTextStyle");
        text.TextAlignment = TextAlignment.Center;
        text.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(text);
        panel.Children.Add(_emptyKeys);
        var drop = Ui.Text("You can also drop an image here, or press Ctrl+V to paste one.", "CaptionSecondaryTextStyle");
        drop.TextAlignment = TextAlignment.Center;
        drop.Margin = new Thickness(0, 16, 0, 0);
        panel.Children.Add(drop);
        // Transparent, not null: the empty area must take part in hit testing to accept a drop.
        var host = new Border { Child = panel, Background = Brushes.Transparent };
        AutomationProperties.SetName(host, "No screenshot open");
        return (host, text);
    }

    private void UpdateEmptyText()
    {
        var gesture = _services.GetHotkey(ActionIds.CaptureRegion);
        if (gesture != null)
        {
            _emptyText.Text = "Press the shortcut below or choose Capture region. Your screenshot opens here, ready to mark up and copy.";
            var caps = Ui.KeyCaps(gesture.ToDisplayString());
            caps.HorizontalAlignment = HorizontalAlignment.Center;
            _emptyKeys.Content = caps;
            _emptyKeys.Visibility = Visibility.Visible;
            AutomationProperties.SetHelpText(_empty, "Press " + gesture.ToDisplayString() + " to capture a region.");
        }
        else
        {
            _emptyText.Text = "Choose Capture region to take one. Your screenshot opens here, ready to mark up and copy.";
            _emptyKeys.Content = null;
            _emptyKeys.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildRecordingPanel(WorkspaceItem item)
    {
        _recording.Children.Clear();
        _recording.RowDefinitions.Clear();
        _recording.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _recording.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _recording.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        FrameworkElement preview;
        if (item.FirstFrame != null)
        {
            var image = new Image { Source = ImageCodec.ToBitmapSource(item.FirstFrame), Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            preview = new Border { Child = image, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            preview.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        }
        else
        {
            var glyph = Ui.Icon(Glyphs.Video, "TextSecondaryBrush");
            glyph.FontSize = 64;
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            preview = glyph;
        }
        _recording.Children.Add(preview);
        string path = item.FilePath ?? "";
        var name = Ui.Text(item.Name, "BodyStrongTextStyle");
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(0, 16, 0, 12);
        Grid.SetRow(name, 1);
        _recording.Children.Add(name);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(buttons, 2);
        _recording.Children.Add(buttons);
        var open = Ui.Button("Open", Glyphs.Play, "AccentButtonStyle");
        open.Click += (_, _) => _services.Guard("Opening the recording", () => Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true }));
        var folder = Ui.Button("Show in folder", Glyphs.FolderOpen);
        folder.Click += (_, _) => _services.Guard("Showing the recording", () => Paths.RevealInExplorer(path));
        var copy = Ui.Button("Copy file", Glyphs.Copy);
        copy.Click += (_, _) => _services.Guard("Copying the recording", () => ClipboardService.SetFiles(new[] { path }));
        var delete = Ui.Button("Delete", Glyphs.Delete);
        delete.Click += (_, _) => Delete(new RecentEntry(item, path, item.Thumbnail, isRecording: true));
        foreach (var b in new[] { open, folder, copy, delete })
        {
            b.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(b);
        }
    }

    // ------------------------------------------------------------------ recent row

    /// <summary>Lists the captures folder again (background decode, newest first).</summary>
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
                _folderItems = items;
                RecentLoads++;
                ShowRecent();
            });
        }, TaskScheduler.Default);
    }

    /// <summary>The items of this run first, then the newest files not already among them.</summary>
    internal IReadOnlyList<RecentEntry> RecentEntries()
    {
        var list = _workspace.Items.Select(i => new RecentEntry(i, i.FilePath, i.Thumbnail, i.IsRecording)).ToList();
        if (_guides?.Current is GuideDocument doc) list.Insert(0, new RecentEntry(null, doc.FilePath, null, isRecording: false, isGuide: true));
        foreach (var f in _folderItems)
        {
            if (_workspace.Find(f.Path) != null) continue;
            list.Add(new RecentEntry(null, f.Path, f.Thumbnail, f.IsRecording));
        }
        return list;
    }

    private void ShowRecent()
    {
        bool hadFocus = _recentRow.IsKeyboardFocusWithin;
        _recentRow.Children.Clear();
        var entries = RecentEntries();
        foreach (var entry in entries) _recentRow.Children.Add(RecentButton(entry));
        _recentScroll.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _recentEmpty.Visibility = entries.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        if (hadFocus) RecentItems.FirstOrDefault(b => IsCurrent((RecentEntry)b.Tag))?.Focus();
    }

    /// <summary>The wheel, with or without Shift, scrolls the Recent row sideways about one
    /// thumbnail per notch (wheel down moves right). A row that fits leaves the wheel alone.</summary>
    private void OnRecentWheel(object sender, MouseWheelEventArgs e)
    {
        var scroll = _recentScroll;
        if (e.Delta == 0 || scroll.ScrollableWidth <= 0) return;
        int count = _recentRow.Children.Count;
        double step = count > 0 && _recentRow.ActualWidth > 0 ? _recentRow.ActualWidth / count : _thumbHeight * 16 / 9;
        double from = _wheelTarget ?? scroll.HorizontalOffset;
        double to = Math.Max(0, Math.Min(scroll.ScrollableWidth, from - step * e.Delta / Mouse.MouseWheelDeltaForOneLine));
        _wheelTarget = to;
        scroll.ScrollToHorizontalOffset(to);
        e.Handled = true;
    }

    /// <summary>Thumb thickness of the Recent row's scroll bar, at rest as well as on hover.</summary>
    internal const double RecentThumbThickness = 8;

    /// <summary>
    /// The theme's scroll bar rests as a 2 px line, which reads as no scroll bar under a row of
    /// thumbnails. For this row only, the thumb keeps a full thickness whenever the bar shows:
    /// local values on the template's own Thumb part, which outrank its hover trigger, so the
    /// theme's ScrollBar style elsewhere is unchanged. Re-applied after a template change.
    /// </summary>
    private void ThickenRecentBar()
    {
        if (_recentScroll.Template?.FindName("PART_HorizontalScrollBar", _recentScroll) is not System.Windows.Controls.Primitives.ScrollBar bar) return;
        bar.ApplyTemplate();
        if (bar.Template?.FindName("Thumb", bar) is not System.Windows.Controls.Primitives.Thumb thumb || thumb.Height == RecentThumbThickness) return;
        thumb.Height = RecentThumbThickness;
        thumb.Margin = new Thickness(0);
    }

    private bool IsCurrent(RecentEntry entry) => entry.Item != null && ReferenceEquals(entry.Item, _workspace.Current);

    private Button RecentButton(RecentEntry entry)
    {
        if (entry.IsGuide) return GuideButton();
        double height = _thumbHeight, k = height / ThumbHeight;
        double width = height * 16 / 9;
        if (entry.Thumbnail != null && entry.Thumbnail.PixelHeight > 0)
            width = Math.Max(MinThumbWidth * k, Math.Min(MaxThumbWidth * k, height * entry.Thumbnail.PixelWidth / entry.Thumbnail.PixelHeight));
        width = Math.Round(width);
        var box = new Grid { Width = width, Height = height };
        if (entry.Thumbnail != null)
        {
            var image = new Image { Source = entry.Thumbnail, Stretch = Stretch.UniformToFill, Width = width, Height = height };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            box.Children.Add(image);
        }
        else
        {
            var glyph = Ui.Icon(entry.IsRecording ? Glyphs.Video : Glyphs.Picture, "TextSecondaryBrush");
            glyph.FontSize = 24;
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            box.Children.Add(glyph);
        }
        if (entry.IsRecording)
        {
            var badgeIcon = Ui.Icon(Glyphs.Video);
            badgeIcon.SetResourceReference(TextBlock.StyleProperty, "SmallIconTextStyle");
            var badge = new Border
            {
                Child = badgeIcon,
                Padding = new Thickness(4, 2, 4, 2),
                CornerRadius = new CornerRadius(3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4),
                BorderThickness = new Thickness(1),
            };
            badge.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            badge.SetResourceReference(Border.BorderBrushProperty, "StrongStrokeBrush");
            AutomationProperties.SetName(badge, "Recording");
            box.Children.Add(badge);
        }
        bool current = IsCurrent(entry);
        var frame = new Border
        {
            Child = box,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(current ? 2 : 1),
            Padding = new Thickness(current ? 0 : 1),
            ClipToBounds = true,
        };
        frame.SetResourceReference(Border.BorderBrushProperty, current ? "AccentBrush" : "StrokeBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");

        string name = entry.Name;
        var button = new Button { Content = frame, Tag = entry, Padding = new Thickness(3), Margin = new Thickness(0, 0, 6, 0), ToolTip = name };
        button.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        AutomationProperties.SetName(button, name + (entry.IsRecording ? ", recording" : "") + (current ? ", open" : ""));
        AutomationProperties.SetHelpText(button, "Opens it here. More options in the context menu.");
        button.Click += (_, _) => _services.Guard("Opening the capture", () => Open(entry));

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Copy", Glyphs.Copy, () => CopyEntry(entry)));
        if (!entry.IsRecording) menu.Items.Add(MenuItem("Pin", Glyphs.Pin, () => WithImage(entry, "Pinning the capture", img => _services.Pins.Pin(img))));
        if (entry.Path != null)
        {
            string path = entry.Path;
            menu.Items.Add(MenuItem("Show in folder", Glyphs.FolderOpen, () => Paths.RevealInExplorer(path)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Delete", Glyphs.Delete, () => Delete(entry)));
        button.ContextMenu = menu;
        return button;
    }

    /// <summary>The open guide in the Recent row: a document tile with its title.</summary>
    private Button GuideButton()
    {
        var doc = _guides!.Current!;
        string title = doc.Guide.Title.Trim().Length > 0 ? doc.Guide.Title.Trim() : "Untitled guide";
        double height = _thumbHeight;
        var box = new StackPanel { Width = Math.Round(height * 4 / 3), Height = height, VerticalAlignment = VerticalAlignment.Center };
        var glyph = Ui.Icon(Glyphs.Document, "AccentTextBrush");
        glyph.FontSize = 28;
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.Margin = new Thickness(0, height / 2 - 30, 0, 6);
        box.Children.Add(glyph);
        var name = Ui.Text(title, "CaptionTextStyle");
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(6, 0, 6, 0);
        box.Children.Add(name);
        var frame = new Border { Child = box, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(1) };
        frame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
        frame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        var button = new Button { Content = frame, Padding = new Thickness(3), Margin = new Thickness(0, 0, 6, 0), ToolTip = "Guide: " + title, Tag = new RecentEntry(null, doc.FilePath, null, false, isGuide: true) };
        button.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        AutomationProperties.SetName(button, "Guide: " + title + ", open");
        AutomationProperties.SetHelpText(button, "Shows the guide.");
        button.Click += (_, _) => _services.Guard("Showing the guide", () => _guides.Show());
        return button;
    }

    private void UpdateRecoverOffer()
    {
        _recoverOffer.IsOpen = _guides != null && _guides.Current == null && _guides.Recoverable().Count > 0;
    }

    private void RecoverGuide()
    {
        var files = _guides?.Recoverable();
        if (files == null || files.Count == 0) return;
        _recoverOffer.IsOpen = false;
        _ = _guides!.RecoverAsync(files[0]);
    }

    private void Open(RecentEntry entry)
    {
        if (entry.Item != null)
        {
            _workspace.Select(entry.Item);
        }
        else if (entry.Path != null)
        {
            if (entry.IsRecording) _workspace.AddRecording(entry.Path, null);
            else _services.Editor.OpenFile(entry.Path);
        }
        if (_workspace.Current?.Session != null) _editor.FocusCanvas();
    }

    private void CopyEntry(RecentEntry entry)
    {
        if (entry.IsRecording)
        {
            if (entry.Path != null) ClipboardService.SetFiles(new[] { entry.Path });
            return;
        }
        WithImage(entry, "Copying the capture", ClipboardService.SetImage);
    }

    /// <summary>Uses the image as shown: the flattened markup for an editable item, else the file
    /// (decoded off the UI thread).</summary>
    private void WithImage(RecentEntry entry, string what, Action<PixelBuffer> use)
    {
        if (entry.Item?.Session is EditorSession session)
        {
            _services.Guard(what, () => use(session.Export()));
            return;
        }
        string? path = entry.Path;
        if (path == null) return;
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

    /// <summary>Moves the file to the Recycle Bin (as the preview's Delete does) and removes the item.</summary>
    internal void Delete(RecentEntry entry)
    {
        _services.Guard("Deleting the capture", () =>
        {
            if (entry.Item != null)
            {
                // A write of the marked-up image may still be running; let it finish first.
                entry.Item.Writing.Wait(TimeSpan.FromSeconds(10));
                _workspace.Remove(entry.Item);
            }
            if (entry.Path != null && File.Exists(entry.Path)) RecycleBin.Recycle(entry.Path);
            Log.Info("A capture was moved to the Recycle Bin from the main window.");
            RefreshRecent();
        });
    }

    /// <summary>
    /// The menu on the open capture (right-click the image): the toolbar's Copy, Save as and Pin,
    /// then Recent's Show in folder and Delete. Null when no image is open.
    /// </summary>
    internal ContextMenu? CaptureMenu()
    {
        var item = _workspace.Current;
        if (item?.Session == null || GuideShown) return null;
        var entry = new RecentEntry(item, item.FilePath, item.Thumbnail, item.IsRecording);
        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Copy", Glyphs.Copy, () => _editor.Copy(minimizeAfter: false), "Ctrl+C"));
        menu.Items.Add(MenuItem("Save as\u2026", Glyphs.SaveAs, _editor.SaveAs, "Ctrl+Shift+S"));
        menu.Items.Add(MenuItem("Pin", Glyphs.Pin, _editor.Pin));
        string? path = item.FilePath;
        var folder = MenuItem("Show in folder", Glyphs.FolderOpen, () => Paths.RevealInExplorer(path!));
        // An unsaved capture (pasted, saving off, or its file still being written) has no folder.
        folder.IsEnabled = path != null;
        menu.Items.Add(folder);
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Delete", Glyphs.Delete, () => DeleteAndShowNext(entry)));
        return menu;
    }

    /// <summary>Recent's Delete for the open capture, then shows the next one in the Recent row
    /// (else the one before it), or the empty state when none is left.</summary>
    internal void DeleteAndShowNext(RecentEntry entry)
    {
        var entries = RecentEntries().Where(e => !e.IsGuide).ToList();
        int index = entries.FindIndex(e => ReferenceEquals(e.Item, entry.Item));
        RecentEntry? next = index < 0 ? null : index + 1 < entries.Count ? entries[index + 1] : index > 0 ? entries[index - 1] : null;
        Delete(entry);
        if (next == null || _workspace.Current != null || (entry.Item != null && _workspace.Items.Contains(entry.Item))) return;
        _services.Guard("Opening the capture", () => Open(next));
    }

    private MenuItem MenuItem(string header, string glyph, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = header, Icon = glyph, InputGestureText = gesture ?? "" };
        item.Click += (_, _) => _services.Guard(header, action);
        return item;
    }

    // ------------------------------------------------------------------ keys, drop, closing

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None && e.Key == Key.Escape)
        {
            Minimize();
            e.Handled = true;
        }
        else if (mods == ModifierKeys.Control && e.Key == Key.V && ClipboardService.GetImage() is PixelBuffer pasted)
        {
            _services.Guard("Pasting the image", () => _services.Editor.Open(new CaptureResult(pasted, CaptureKind.Region, Core.Geometry.RectI.Empty)));
            e.Handled = true;
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var files = DroppedImages(e);
        if (files.Count == 0) return;
        e.Handled = true;
        foreach (var f in files) _services.Guard("Opening the file", () => _services.Editor.OpenFile(f));
    }

    private static List<string> DroppedImages(DragEventArgs e)
    {
        var list = new List<string>();
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return list;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (var f in files)
            {
                bool guide = string.Equals(Path.GetExtension(f), Core.Guides.GuidePackage.Extension, StringComparison.OrdinalIgnoreCase);
                if ((guide || ImageCodec.IsSupportedImageFile(f)) && File.Exists(f)) list.Add(f);
            }
        }
        return list;
    }

    private void OnClosingWindow(object? sender, CancelEventArgs e)
    {
        RememberBounds();
        _services.Guard("Saving your changes", () => _workspace.FlushCurrent());
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        RememberBounds();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        RememberBounds();
        double thumb = ActualHeight < ShortWindowHeight ? ShortThumbHeight : ThumbHeight;
        if (thumb != _thumbHeight)
        {
            _thumbHeight = thumb;
            _recentEmpty.Height = thumb + 8;
            ShowRecent();
        }
    }

    private void OnHotkeysChanged(object? sender, EventArgs e) => _services.Guard("Showing the shortcuts", () =>
    {
        _sidebar.Build();
        UpdateEmptyText();
    });

    private void OnSettingsChanged(object? sender, EventArgs e) => _services.Guard("Updating the main window", UpdateStartMenuOffer);

    /// <summary>Opens the "What's new" note when this version has one that was not closed yet. It
    /// shows each time the main window opens until Got it or its close button puts it away.</summary>
    internal void UpdateWhatsNew()
    {
        var general = _services.Settings.General;
        var release = WhatsNew.ToShow(AppInfo.Version, general.WhatsNewSeenVersion, general.FirstRunDone);
        if (release == null)
        {
            _whatsNew.IsOpen = false;
            return;
        }
        _whatsNew.Title = "What's new in " + AppInfo.Name + " " + release.Version;
        _whatsNew.Message = release.Text;
        _whatsNew.IsOpen = true;
    }

    /// <summary>Closes the note for good: it comes back only with a later version's note.</summary>
    internal void DismissWhatsNew()
    {
        _whatsNew.IsOpen = false;
        if (_services.Settings.General.WhatsNewSeenVersion == AppInfo.Version) return;
        // No listener reacts to this value, so the shell need not re-apply its settings.
        _services.Store.UpdateQuietly(s => s.General.WhatsNewSeenVersion = AppInfo.Version);
        Log.Info("What's new note closed for " + AppInfo.Version + ".");
    }

    private void UpdateStartMenuOffer()
    {
        var general = _services.Settings.General;
        // Windows gives the Store package its Start entry: no offer.
        _startMenuOffer.IsOpen = PackageInfo.Edition.OffersStartMenuShortcut && !general.ShowInStartMenu && !general.StartMenuOfferDone;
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
