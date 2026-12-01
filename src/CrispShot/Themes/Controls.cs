using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CrispShot.Themes;

public enum InfoBarSeverity { Informational, Success, Warning, Error }

/// <summary>Inline status message (Windows 11 InfoBar). Content, if any, is shown as an action on the
/// right (typically a Button). Styled in Controls.Surfaces.xaml.</summary>
[TemplatePart(Name = "PART_CloseButton", Type = typeof(ButtonBase))]
public class InfoBar : ContentControl
{
    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity), typeof(InfoBarSeverity), typeof(InfoBar), new FrameworkPropertyMetadata(InfoBarSeverity.Informational));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(InfoBar), new FrameworkPropertyMetadata(string.Empty, null, CoerceText));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(InfoBar), new FrameworkPropertyMetadata(string.Empty, null, CoerceText));

    public static readonly DependencyProperty IsClosableProperty = DependencyProperty.Register(
        nameof(IsClosable), typeof(bool), typeof(InfoBar), new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IsOpenProperty = DependencyProperty.Register(
        nameof(IsOpen), typeof(bool), typeof(InfoBar), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    private ButtonBase? _closeButton;

    public InfoBarSeverity Severity
    {
        get => (InfoBarSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsClosable
    {
        get => (bool)GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    /// <summary>False hides the bar. The close button sets it to false and raises Closed.</summary>
    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public event EventHandler? Closed;

    public override void OnApplyTemplate()
    {
        if (_closeButton != null) _closeButton.Click -= OnCloseClick;
        base.OnApplyTemplate();
        _closeButton = GetTemplateChild("PART_CloseButton") as ButtonBase;
        if (_closeButton != null) _closeButton.Click += OnCloseClick;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(IsOpenProperty, false);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private static object CoerceText(DependencyObject d, object? value) => value ?? string.Empty;
}

/// <summary>Shows a hotkey such as "Ctrl+Shift+S" as one key-cap chip per key.</summary>
public class KeyCaps : Control
{
    public static readonly DependencyProperty KeysProperty = DependencyProperty.Register(
        nameof(Keys), typeof(string), typeof(KeyCaps), new FrameworkPropertyMetadata(string.Empty, OnKeysChanged));

    private static readonly DependencyPropertyKey PartsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Parts), typeof(IReadOnlyList<string>), typeof(KeyCaps), new FrameworkPropertyMetadata(Array.Empty<string>()));

    public static readonly DependencyProperty PartsProperty = PartsPropertyKey.DependencyProperty;

    public string Keys
    {
        get => (string)GetValue(KeysProperty);
        set => SetValue(KeysProperty, value);
    }

    /// <summary>The individual keys, in order.</summary>
    public IReadOnlyList<string> Parts => (IReadOnlyList<string>)GetValue(PartsProperty);

    /// <summary>Splits "Ctrl+Shift+S" into keys; a "+" key is kept ("Ctrl++" gives Ctrl and +).</summary>
    public static string[] Split(string? keys)
    {
        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(keys)) return parts.ToArray();
        var text = keys!.Trim();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '+' || i == start) continue; // a '+' at the start of a token is the key itself
            parts.Add(text.Substring(start, i - start).Trim());
            start = i + 1;
        }
        if (start < text.Length) parts.Add(text.Substring(start).Trim());
        parts.RemoveAll(string.IsNullOrEmpty);
        return parts.ToArray();
    }

    private static void OnKeysChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        d.SetValue(PartsPropertyKey, Split(e.NewValue as string));
    }
}

/// <summary>Attached helpers for the TextBox template.</summary>
public static class TextBoxHelper
{
    /// <summary>Hint text shown in the tertiary colour while the text box is empty.</summary>
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(TextBoxHelper), new FrameworkPropertyMetadata(string.Empty));

    public static string GetPlaceholder(DependencyObject element) => (string)element.GetValue(PlaceholderProperty);

    public static void SetPlaceholder(DependencyObject element, string value) => element.SetValue(PlaceholderProperty, value);
}
