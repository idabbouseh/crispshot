using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CrispShot.Core.Geometry;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Ocr;

/// <summary>
/// The small window shown near the selection after a text grab: the recognised text (editable),
/// Copy, and a language picker when more than one OCR language is installed. Esc closes.
/// </summary>
internal sealed class OcrResultWindow : Window
{
    private const double CardWidth = 440;
    private readonly TextBox _text;
    private readonly TextBlock _status;
    private readonly ComboBox _languages;
    private readonly Button _copy;
    private bool _updatingLanguages;

    public OcrResultWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Transparent;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "Grab text";

        var icon = new TextBlock { Text = Glyphs.Text, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        icon.Style = (Style)FindResource("IconTextStyle");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
        var title = new TextBlock { Text = "Grabbed text", VerticalAlignment = VerticalAlignment.Center };
        title.Style = (Style)FindResource("BodyStrongTextStyle");

        _languages = new ComboBox { Width = 170, Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 4, 0), ToolTip = "Recognition language" };
        System.Windows.Automation.AutomationProperties.SetName(_languages, "Recognition language");
        _languages.SelectionChanged += (_, _) =>
        {
            if (_updatingLanguages || !(_languages.SelectedItem is OcrLanguage language)) return;
            LanguageChosen?.Invoke(language.Tag);
        };

        var close = new Button { Content = Glyphs.Close, ToolTip = "Close (Esc)" };
        close.Style = (Style)FindResource("IconButtonStyle");
        System.Windows.Automation.AutomationProperties.SetName(close, "Close");
        close.Click += (_, _) => Close();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(title, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_languages, Dock.Right);
        header.Children.Add(icon);
        header.Children.Add(title);
        header.Children.Add(close);
        header.Children.Add(_languages);

        _text = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 180,
            Margin = new Thickness(0, 0, 0, 8),
        };
        System.Windows.Automation.AutomationProperties.SetName(_text, "Recognised text");

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) };
        _status.Style = (Style)FindResource("CaptionSecondaryTextStyle");

        _copy = new Button { Content = "Copy", IsDefault = false, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        _copy.Style = (Style)FindResource("AccentButtonStyle");
        _copy.Click += (_, _) => CopyText();
        var closeButton = new Button { Content = "Close", MinWidth = 96 };
        closeButton.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_copy);
        buttons.Children.Add(closeButton);

        var body = new StackPanel { Width = CardWidth };
        body.Children.Add(header);
        body.Children.Add(_text);
        body.Children.Add(_status);
        body.Children.Add(buttons);

        var card = new Border { Child = body };
        card.Style = (Style)FindResource("FlyoutStyle");
        Content = card;

        PreviewKeyDown += OnPreviewKeyDown;
        ThemeManager.ApplyWindowChrome(this, isFlyout: true);
    }

    /// <summary>Raised when the user picks another language (its tag).</summary>
    public event Action<string>? LanguageChosen;

    public FrameworkElement Card => (FrameworkElement)Content;

    public string Text => _text.Text;

    public void SetText(string text, string status)
    {
        _text.Text = text;
        _text.IsReadOnly = false;
        _copy.IsEnabled = text.Length > 0;
        _languages.IsEnabled = true;
        _status.Text = status;
    }

    public void SetBusy(string status)
    {
        _status.Text = status;
        _copy.IsEnabled = false;
        _languages.IsEnabled = false;
    }

    public void SetLanguages(IReadOnlyList<OcrLanguage> languages, string selectedTag)
    {
        _updatingLanguages = true;
        try
        {
            _languages.ItemsSource = languages;
            _languages.SelectedItem = languages.FirstOrDefault(l => string.Equals(l.Tag, selectedTag, StringComparison.OrdinalIgnoreCase));
            _languages.Visibility = languages.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updatingLanguages = false;
        }
    }

    /// <summary>Shows the window next to the selection (physical pixels) and focuses the text.</summary>
    public void ShowNear(RectI selection)
    {
        FlyoutPositioning.PlaceNear(this, Card, selection);
        Show();
        // SizeToContent settles after the first layout at the window's real DPI; place again with it.
        FlyoutPositioning.PlaceNear(this, Card, selection);
        Activate();
        _text.Focus();
        _text.CaretIndex = 0;
    }

    private void CopyText()
    {
        if (_text.Text.Length == 0) return;
        try
        {
            ClipboardService.SetText(_text.Text);
            _status.Text = "Copied to the clipboard.";
        }
        catch (Exception ex)
        {
            Log.Warn("Copying the grabbed text failed.", ex);
            _status.Text = "Could not copy: " + ex.Message;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            CopyText();
        }
    }
}
