using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>The settings window: navigation on the left, a generated card page on the right,
/// like Windows 11 Settings. Every change applies and saves immediately.</summary>
internal sealed class SettingsWindow : FluentWindow
{
    private const double ContentMaxWidth = 1000;
    private const double ScrollGutter = 12;

    private readonly AppServices _services;
    private readonly List<SettingsPage> _pages;
    private readonly ListBox _nav;
    private readonly TextBlock _title;
    private readonly Button _reset;
    private readonly InfoBar _confirmReset;
    private readonly ScrollViewer _scroll;
    private readonly Border _pageHost;

    public SettingsWindow(AppServices services, string? page)
    {
        _services = services;
        _pages = PageCatalog.Create(services);
        Title = AppInfo.Name + " settings";
        Width = 1040;
        Height = 720;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Navigation.
        _nav = new ListBox { Margin = new Thickness(8, 4, 8, 12) };
        _nav.SetResourceReference(StyleProperty, "NavigationListBoxStyle");
        AutomationProperties.SetName(_nav, "Settings pages");
        KeyboardNavigation.SetTabNavigation(_nav, KeyboardNavigationMode.Once);
        foreach (var p in _pages) _nav.Items.Add(NavItem(p));
        _nav.SelectionChanged += (_, _) => ShowSelected();
        root.Children.Add(_nav);

        // Page area: title row, reset confirmation, scrolling content.
        var area = new Grid();
        area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        area.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        area.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(area, 1);
        root.Children.Add(area);

        // Right margins add the content's scroll-bar gutter so the reset button lines up with the cards.
        var header = new Grid { Margin = new Thickness(32, 4, 32 + ScrollGutter, 20) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _title = Ui.Text("", "TitleTextStyle");
        header.Children.Add(_title);
        _reset = Ui.Button("Reset to defaults", Glyphs.Refresh, "SubtleButtonStyle");
        _reset.VerticalAlignment = VerticalAlignment.Center;
        _reset.Click += (_, _) => AskReset();
        Grid.SetColumn(_reset, 1);
        header.Children.Add(_reset);
        area.Children.Add(LeftColumn(header, ScrollGutter));

        _confirmReset = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Reset to defaults?",
            IsClosable = true,
            IsOpen = false,
            Margin = new Thickness(32, 0, 32 + ScrollGutter, 16),
        };
        var confirm = Ui.Button("Reset", null, "AccentButtonStyle");
        confirm.Click += (_, _) => DoReset();
        _confirmReset.Content = confirm;
        var confirmColumn = LeftColumn(_confirmReset, ScrollGutter);
        Grid.SetRow(confirmColumn, 1);
        area.Children.Add(confirmColumn);

        _pageHost = new Border
        {
            Margin = new Thickness(32, 0, 32, 32),
            RenderTransform = new TranslateTransform(),
        };
        _scroll = new ScrollViewer
        {
            Content = LeftColumn(_pageHost, 0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            // Keeps the right-aligned controls clear of the overlay scroll bar.
            Padding = new Thickness(0, 0, ScrollGutter, 0),
        };
        Grid.SetRow(_scroll, 2);
        area.Children.Add(_scroll);

        Content = root;

        _services.Store.Changed += OnSettingsChanged;
        Closed += (_, _) =>
        {
            _services.Store.Changed -= OnSettingsChanged;
            foreach (var p in _pages) p.Detach();
        };
        Loaded += (_, _) => FocusNavigation();

        if (!SelectPage(page)) _nav.SelectedIndex = 0;
    }

    public IReadOnlyList<SettingsPage> Pages => _pages;

    public SettingsPage? CurrentPage => (_nav.SelectedItem as ListBoxItem)?.Tag as SettingsPage;

    /// <summary>The scrolling page content (self-test snapshots of whole pages).</summary>
    internal FrameworkElement PageHost => _pageHost;

    internal ListBox Navigation => _nav;

    /// <summary>Selects the page named by section key, title or "About". False when not found.</summary>
    public bool SelectPage(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        for (int i = 0; i < _pages.Count; i++)
        {
            if (!_pages[i].Matches(name!.Trim())) continue;
            _nav.SelectedIndex = i;
            return true;
        }
        Log.Info("Settings page '" + name + "' does not exist; showing the current page.");
        return false;
    }

    internal T? FindPage<T>() where T : SettingsPage => _pages.OfType<T>().FirstOrDefault();

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        // Bubbling, so a hotkey box or an open drop-down that used Esc has already handled it.
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            Close();
        }
    }

    private void FocusNavigation()
    {
        if (_nav.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, _nav.SelectedIndex)) is ListBoxItem item) item.Focus();
    }

    /// <summary>Header, confirmation and page share one left-aligned column that grows with the
    /// window up to the maximum content width, so their right edges always line up.</summary>
    private static Grid LeftColumn(UIElement child, double gutter)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = ContentMaxWidth + 64 + gutter });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(child);
        return grid;
    }

    private static ListBoxItem NavItem(SettingsPage page)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Ui.Icon(page.Glyph);
        icon.Margin = new Thickness(0, 0, 14, 0);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = page.Title, VerticalAlignment = VerticalAlignment.Center });
        var item = new ListBoxItem { Content = row, Tag = page };
        AutomationProperties.SetName(item, page.Title);
        return item;
    }

    private void ShowSelected()
    {
        var page = CurrentPage;
        if (page == null) return;
        _confirmReset.IsOpen = false;
        _title.Text = page.Title;
        _reset.Visibility = page.ResetSubject != null ? Visibility.Visible : Visibility.Collapsed;
        FrameworkElement content;
        try
        {
            content = page.Content;
            page.Refresh();
        }
        catch (Exception ex)
        {
            Log.Error("Could not build the settings page " + page.Key + ".", ex);
            content = Ui.Text("This page could not be shown. Details are in the log.", "BodySecondaryTextStyle");
        }
        _pageHost.Child = content;
        _scroll.ScrollToTop();
        AnimateIn();
    }

    private void AnimateIn()
    {
        if (_services.IsSelfTest || !SystemParameters.ClientAreaAnimation) return;
        var duration = TryFindResource("NormalDuration") is Duration d ? d : new Duration(TimeSpan.FromMilliseconds(160));
        var ease = TryFindResource("StandardEase") as IEasingFunction;
        _pageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        ((TranslateTransform)_pageHost.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(12, 0, duration) { EasingFunction = ease });
    }

    private void AskReset()
    {
        var page = CurrentPage;
        if (page?.ResetSubject == null) return;
        _confirmReset.Message = "This changes " + page.ResetSubject + " back to how " + AppInfo.Name + " came.";
        _confirmReset.IsOpen = true;
    }

    private void DoReset()
    {
        _confirmReset.IsOpen = false;
        var page = CurrentPage;
        if (page == null) return;
        _services.Guard("Resetting settings", page.Reset);
        page.Refresh();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        foreach (var page in _pages.Where(p => p.IsBuilt))
        {
            try
            {
                page.Refresh();
            }
            catch (Exception ex)
            {
                Log.Warn("Could not refresh the settings page " + page.Key + ".", ex);
            }
        }
    }

    /// <summary>Brings the window to the front even when another app has the foreground.</summary>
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
        Focus();
    }
}
