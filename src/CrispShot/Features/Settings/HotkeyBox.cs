using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using CrispShot.Core.Hotkeys;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>
/// Records a global hotkey from ordinary key events while focused (no hooks, PLAN rule 3).
/// Click, Enter, Space or F2 starts recording; the next non-modifier key with its modifiers is the
/// new gesture. Esc cancels, Backspace or Delete clears. PrtScn only raises key-up, so it is taken
/// on key-up. The app's own hotkeys are suspended while recording so a bound combination reaches
/// this box instead of firing; every way out of recording resumes them.
/// </summary>
internal sealed class HotkeyBox : ContentControl
{
    private readonly HotkeyManager? _hotkeys;
    private readonly Border _frame;
    private readonly Border _accentLine;
    private readonly KeyCaps _caps;
    private readonly TextBlock _hint;
    private readonly TextBlock _side;
    private readonly Button _clear;
    private HotkeyGesture? _gesture;
    private HotkeyStatus _status = HotkeyStatus.Unassigned;
    private string? _problem;

    /// <param name="hotkeys">Suspended while recording; null for a box that only displays.</param>
    public HotkeyBox(HotkeyManager? hotkeys)
    {
        _hotkeys = hotkeys;
        Focusable = true;
        IsTabStop = true;
        MinWidth = 216;
        SetResourceReference(FocusVisualStyleProperty, "FocusVisualStyle");
        SetResourceReference(HeightProperty, "ControlHeight");
        AutomationProperties.SetHelpText(this, "Press Enter, then the new shortcut. Backspace clears it.");

        _caps = new KeyCaps { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _hint = new TextBlock { Margin = new Thickness(10, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _side = new TextBlock { Margin = new Thickness(8, 0, 10, 1), VerticalAlignment = VerticalAlignment.Center };
        _side.SetResourceReference(TextBlock.FontSizeProperty, "CaptionFontSize");
        _side.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        _clear = new Button
        {
            Content = Glyphs.Close,
            Width = 24,
            Height = 24,
            Margin = new Thickness(0, 0, 4, 0),
            IsTabStop = false,
            Focusable = false,
            ToolTip = "Remove shortcut (Backspace)",
        };
        _clear.SetResourceReference(StyleProperty, "IconButtonStyle");
        _clear.SetResourceReference(FontSizeProperty, "SmallIconFontSize");
        AutomationProperties.SetName(_clear, "Remove shortcut");
        _clear.Click += (_, _) => Choose(null);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new Grid();
        left.Children.Add(_caps);
        left.Children.Add(_hint);
        grid.Children.Add(left);
        Grid.SetColumn(_side, 1);
        grid.Children.Add(_side);
        Grid.SetColumn(_clear, 2);
        grid.Children.Add(_clear);

        _accentLine = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
        _accentLine.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _accentLine.SetResourceReference(Border.CornerRadiusProperty, "ControlCornerRadius");
        var layers = new Grid();
        layers.Children.Add(grid);
        layers.Children.Add(_accentLine);

        _frame = new Border { BorderThickness = new Thickness(1), Child = layers, SnapsToDevicePixels = true };
        _frame.SetResourceReference(Border.CornerRadiusProperty, "ControlCornerRadius");
        Content = _frame;

        LostKeyboardFocus += (_, _) => CancelRecording();
        Unloaded += (_, _) => CancelRecording();
        IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) CancelRecording(); };
        MouseEnter += (_, _) => UpdateVisuals();
        MouseLeave += (_, _) => UpdateVisuals();
        UpdateVisuals();
    }

    /// <summary>A new gesture was recorded (null = cleared). The box already shows it.</summary>
    public event EventHandler<HotkeyGesture?>? GestureChosen;

    public bool IsRecording { get; private set; }

    public HotkeyGesture? Gesture
    {
        get => _gesture;
        set
        {
            _gesture = value;
            UpdateVisuals();
        }
    }

    /// <summary>Conflict and Invalid draw a warning outline.</summary>
    public HotkeyStatus Status
    {
        get => _status;
        set
        {
            _status = value;
            UpdateVisuals();
        }
    }

    public void StartRecording()
    {
        if (IsRecording) return;
        if (!IsKeyboardFocused) Keyboard.Focus(this);
        IsRecording = true;
        _problem = null;
        try
        {
            _hotkeys?.Suspend();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not suspend hotkeys for recording.", ex);
        }
        UpdateVisuals();
    }

    public void CancelRecording() => EndRecording();

    /// <summary>The recording logic, separate from the event plumbing so the self-test can drive it
    /// with exact modifiers. Returns true when the key was consumed.</summary>
    internal bool HandleKey(Key key, ModifierKeys modifiers, bool isKeyUp)
    {
        if (!IsRecording) return false;
        var mods = HotkeyRules.FromWpf(modifiers);
        if (HotkeyRules.IsModifier(key))
        {
            _problem = null;
            UpdateVisuals(mods);
            return true;
        }
        // Only PrtScn is taken on key-up; any other key-up is just the end of a press.
        if (isKeyUp && key != Key.Snapshot) return true;
        if (mods == HotkeyModifiers.None)
        {
            switch (key)
            {
                case Key.Escape:
                    EndRecording();
                    return true;
                case Key.Back:
                case Key.Delete:
                    Choose(null);
                    return true;
                case Key.Tab:
                    // Plain Tab keeps working as navigation so keyboard users are never trapped.
                    EndRecording();
                    return false;
            }
        }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        string? problem = HotkeyRules.Check(mods, vk);
        if (problem != null)
        {
            _problem = problem;
            UpdateVisuals(mods);
            return true;
        }
        Choose(new HotkeyGesture(mods, vk));
        return true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var key = HotkeyRules.RealKey(e);
        if (!IsRecording)
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (key is Key.Enter or Key.Space or Key.F2)
            {
                StartRecording();
                e.Handled = true;
            }
            else if (key is Key.Back or Key.Delete)
            {
                Choose(null);
                e.Handled = true;
            }
            return;
        }
        if (e.IsRepeat)
        {
            e.Handled = true;
            return;
        }
        e.Handled = HandleKey(key, Keyboard.Modifiers, isKeyUp: false);
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (e.Handled || !IsRecording) return;
        e.Handled = HandleKey(HotkeyRules.RealKey(e), Keyboard.Modifiers, isKeyUp: true);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.Handled) return;
        Focus();
        StartRecording();
        e.Handled = true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        UpdateVisuals();
    }

    private void Choose(HotkeyGesture? gesture)
    {
        // Resume first, so the registration that follows sees the real Windows state.
        EndRecording();
        _gesture = gesture;
        UpdateVisuals();
        GestureChosen?.Invoke(this, gesture);
    }

    private void EndRecording()
    {
        if (!IsRecording) return;
        IsRecording = false;
        _problem = null;
        try
        {
            _hotkeys?.Resume();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not resume hotkeys after recording.", ex);
        }
        UpdateVisuals();
    }

    private void UpdateVisuals(HotkeyModifiers held = HotkeyModifiers.None)
    {
        _accentLine.Visibility = IsRecording ? Visibility.Visible : Visibility.Collapsed;
        bool warn = !IsRecording && (_status == HotkeyStatus.Conflict || _status == HotkeyStatus.Invalid);
        _frame.SetResourceReference(Border.BackgroundProperty,
            IsRecording ? "ControlFillInputActiveBrush" : IsMouseOver ? "ControlFillHoverBrush" : "ControlFillBrush");
        _frame.SetResourceReference(Border.BorderBrushProperty, warn ? "WarningBrush" : "ControlElevationBorderBrush");

        string capsText;
        string hint;
        string hintBrush = "TextTertiaryBrush";
        if (IsRecording)
        {
            capsText = HotkeyRules.ModifierText(held);
            hint = _problem ?? (capsText.Length > 0 ? "" : "Press a shortcut");
            if (_problem != null) hintBrush = "WarningBrush";
            _side.Text = "Esc to cancel";
        }
        else
        {
            capsText = _gesture?.ToDisplayString() ?? "";
            hint = capsText.Length > 0 ? "" : "Select to add a shortcut";
            _side.Text = "";
        }
        // A problem message replaces the caps so the two never overlap.
        if (_problem != null) capsText = "";
        _caps.Keys = capsText;
        _caps.Visibility = capsText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = hint;
        _hint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _hint.SetResourceReference(TextBlock.ForegroundProperty, hintBrush);
        _side.Visibility = _side.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = !IsRecording && _gesture != null ? Visibility.Visible : Visibility.Collapsed;

        string state = IsRecording ? "Recording a new shortcut" : _gesture?.ToDisplayString() ?? "Not set";
        AutomationProperties.SetItemStatus(this, state);
    }
}
