using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>The control for one generated setting. <see cref="Load"/> shows a value without
/// committing it; user edits call the commit callback with a value of the property's type.</summary>
internal abstract class SettingEditor
{
    private bool _loading;

    protected SettingEditor(SettingInfo setting, Action<object?> commit)
    {
        Setting = setting;
        Commit = commit;
    }

    public SettingInfo Setting { get; }
    public abstract FrameworkElement Control { get; }
    protected Action<object?> Commit { get; }
    protected Type ValueType => Setting.Property.PropertyType;

    public void Load(object? value)
    {
        _loading = true;
        try
        {
            Show(value);
        }
        finally
        {
            _loading = false;
        }
    }

    protected abstract void Show(object? value);

    protected void Changed(object? value)
    {
        if (!_loading) Commit(value);
    }

    protected void Label(FrameworkElement element)
    {
        AutomationProperties.SetName(element, Setting.Attribute.Title);
        if (!string.IsNullOrEmpty(Setting.Attribute.Description))
            AutomationProperties.SetHelpText(element, Setting.Attribute.Description);
        AutomationProperties.SetAutomationId(element, Setting.Property.DeclaringType?.Name + "." + Setting.Name);
    }

    /// <summary>Picks the editor for the setting's kind, checking the property type too, so a
    /// mismatched or unknown kind falls back to a text box instead of failing.</summary>
    public static SettingEditor Create(SettingInfo setting, Action<object?> commit, string? folderPlaceholder)
    {
        var type = setting.Property.PropertyType;
        switch (setting.Kind)
        {
            case SettingKind.Toggle when type == typeof(bool):
                return new ToggleEditor(setting, commit);
            case SettingKind.Choice when type.IsEnum:
                return new ChoiceEditor(setting, commit);
            case SettingKind.Slider when Numbers.IsNumeric(type) && setting.Attribute.HasRange:
                return new SliderEditor(setting, commit);
            case SettingKind.Slider when Numbers.IsNumeric(type):
            case SettingKind.Number when Numbers.IsNumeric(type):
                return new NumberEditor(setting, commit);
            case SettingKind.FolderPath when type == typeof(string):
                return new FolderEditor(setting, commit, folderPlaceholder);
            case SettingKind.Text when type == typeof(string):
                return new TextEditor(setting, commit);
            case SettingKind.MultilineText when type == typeof(string):
                return new MultilineTextEditor(setting, commit);
            default:
                return new FallbackEditor(setting, commit);
        }
    }
}

internal static class Numbers
{
    public static bool IsNumeric(Type t) =>
        t == typeof(int) || t == typeof(long) || t == typeof(double) || t == typeof(float) || t == typeof(decimal) ||
        t == typeof(short) || t == typeof(byte);

    public static double ToDouble(object? value) =>
        value == null ? 0 : Convert.ToDouble(value, CultureInfo.InvariantCulture);

    public static object FromDouble(double value, Type type)
    {
        if (type == typeof(double)) return value;
        if (type == typeof(float)) return (float)value;
        if (type == typeof(decimal)) return (decimal)value;
        return Convert.ChangeType(Math.Round(value), type, CultureInfo.InvariantCulture);
    }

    public static bool TryParse(string text, out double value) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value) ||
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public static string Format(double value, double step)
    {
        bool whole = double.IsNaN(step) || Math.Abs(step - Math.Round(step)) < 1e-9;
        return value.ToString(whole ? "#,0" : "#,0.##", CultureInfo.CurrentCulture);
    }

    public static string WithUnit(string number, string unit)
    {
        if (string.IsNullOrEmpty(unit)) return number;
        return unit == "%" ? number + unit : number + " " + unit;
    }
}

internal sealed class ToggleEditor : SettingEditor
{
    private readonly CheckBox _toggle;

    public ToggleEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        _toggle = Ui.Switch(setting.Attribute.Title);
        Label(_toggle);
        _toggle.Checked += (_, _) => Changed(true);
        _toggle.Unchecked += (_, _) => Changed(false);
    }

    public override FrameworkElement Control => _toggle;

    protected override void Show(object? value) => _toggle.IsChecked = value is true;
}

internal sealed class ChoiceEditor : SettingEditor
{
    private readonly ComboBox _combo;

    public ChoiceEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        _combo = new ComboBox { MinWidth = 220 };
        Label(_combo);
        foreach (var value in Enum.GetValues(setting.Property.PropertyType))
            _combo.Items.Add(new ComboBoxItem { Content = EnumNames.Get(value), Tag = value });
        _combo.SelectionChanged += (_, _) =>
        {
            if (_combo.SelectedItem is ComboBoxItem item) Changed(item.Tag);
        };
    }

    public override FrameworkElement Control => _combo;

    protected override void Show(object? value)
    {
        foreach (ComboBoxItem item in _combo.Items)
        {
            if (Equals(item.Tag, value))
            {
                _combo.SelectedItem = item;
                return;
            }
        }
        _combo.SelectedIndex = -1;
    }
}

internal sealed class SliderEditor : SettingEditor
{
    private readonly StackPanel _panel;
    private readonly Slider _slider;
    private readonly TextBlock _value;

    public SliderEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        var a = setting.Attribute;
        double step = double.IsNaN(a.Step) || a.Step <= 0 ? DefaultStep(setting) : a.Step;
        _slider = new Slider
        {
            Minimum = a.Min,
            Maximum = a.Max,
            SmallChange = step,
            LargeChange = Math.Max(step, Math.Round((a.Max - a.Min) / 10 / step) * step),
            TickFrequency = step,
            IsSnapToTickEnabled = true,
            Width = 200,
            VerticalAlignment = VerticalAlignment.Center,
            AutoToolTipPlacement = System.Windows.Controls.Primitives.AutoToolTipPlacement.None,
        };
        Label(_slider);
        _value = Ui.Text("", "BodySecondaryTextStyle");
        _value.MinWidth = 64;
        _value.TextAlignment = TextAlignment.Right;
        _value.VerticalAlignment = VerticalAlignment.Center;
        _value.Margin = new Thickness(0, 0, 12, 0);
        _panel = new StackPanel { Orientation = Orientation.Horizontal };
        _panel.Children.Add(_value);
        _panel.Children.Add(_slider);
        _slider.ValueChanged += (_, e) =>
        {
            UpdateLabel(e.NewValue);
            Changed(Numbers.FromDouble(e.NewValue, ValueType));
        };
    }

    public override FrameworkElement Control => _panel;

    internal Slider Slider => _slider;

    protected override void Show(object? value)
    {
        double v = Numbers.ToDouble(value);
        _slider.Value = v;
        UpdateLabel(v);
    }

    private void UpdateLabel(double v)
    {
        string text = Numbers.WithUnit(Numbers.Format(v, _slider.TickFrequency), Setting.Attribute.Unit);
        _value.Text = text;
        AutomationProperties.SetItemStatus(_slider, text);
    }

    private static double DefaultStep(SettingInfo s)
    {
        var t = s.Property.PropertyType;
        if (t == typeof(double) || t == typeof(float) || t == typeof(decimal)) return (s.Attribute.Max - s.Attribute.Min) / 100;
        return 1;
    }
}

/// <summary>Text-entry editors commit on Enter or when focus leaves, and revert what does not parse.</summary>
internal abstract class CommitOnLeaveEditor : SettingEditor
{
    protected CommitOnLeaveEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        Box = new TextBox { VerticalAlignment = VerticalAlignment.Center };
        Label(Box);
        Box.LostKeyboardFocus += (_, _) => CommitText();
        Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            CommitText();
            e.Handled = true;
        };
    }

    protected TextBox Box { get; }
    protected object? Last { get; private set; }

    protected override void Show(object? value)
    {
        Last = value;
        // Never rewrite a box the user is typing in.
        if (Box.IsKeyboardFocusWithin) return;
        Box.Text = Format(value);
    }

    protected abstract string Format(object? value);

    protected abstract bool TryParse(string text, out object? value);

    private void CommitText()
    {
        if (TryParse(Box.Text, out var value))
        {
            if (!Equals(value, Last)) Changed(value);
        }
        else
        {
            Box.Text = Format(Last);
        }
    }
}

internal sealed class NumberEditor : CommitOnLeaveEditor
{
    private readonly StackPanel _panel;

    public NumberEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        Box.Width = 120;
        _panel = new StackPanel { Orientation = Orientation.Horizontal };
        _panel.Children.Add(Box);
        if (!string.IsNullOrEmpty(setting.Attribute.Unit))
        {
            var unit = Ui.Text(setting.Attribute.Unit, "BodySecondaryTextStyle");
            unit.VerticalAlignment = VerticalAlignment.Center;
            unit.Margin = new Thickness(8, 0, 0, 0);
            _panel.Children.Add(unit);
        }
    }

    public override FrameworkElement Control => _panel;

    protected override string Format(object? value) => Numbers.Format(Numbers.ToDouble(value), Setting.Attribute.Step);

    protected override bool TryParse(string text, out object? value)
    {
        value = null;
        if (!Numbers.TryParse(text, out double d) || double.IsNaN(d) || double.IsInfinity(d)) return false;
        var a = Setting.Attribute;
        if (!double.IsNaN(a.Min)) d = Math.Max(a.Min, d);
        if (!double.IsNaN(a.Max)) d = Math.Min(a.Max, d);
        try
        {
            value = Numbers.FromDouble(d, ValueType);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}

/// <summary>Free text applies as you type; the store debounces the file write.</summary>
internal sealed class TextEditor : SettingEditor
{
    private readonly TextBox _box;

    public TextEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        _box = new TextBox { Width = 300 };
        Label(_box);
        _box.TextChanged += (_, _) => Changed(_box.Text);
    }

    public override FrameworkElement Control => _box;

    protected override void Show(object? value)
    {
        string text = value as string ?? "";
        if (_box.IsKeyboardFocusWithin || _box.Text == text) return;
        _box.Text = text;
    }
}

/// <summary>A list, one item per line; applies as you type like <see cref="TextEditor"/>.</summary>
internal sealed class MultilineTextEditor : SettingEditor
{
    private readonly TextBox _box;

    public MultilineTextEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        _box = new TextBox
        {
            Width = 300,
            Height = 112,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        Label(_box);
        _box.TextChanged += (_, _) => Changed(_box.Text);
    }

    public override FrameworkElement Control => _box;

    protected override void Show(object? value)
    {
        string text = value as string ?? "";
        if (_box.IsKeyboardFocusWithin || _box.Text == text) return;
        _box.Text = text;
    }
}

internal sealed class FolderEditor : SettingEditor
{
    private readonly StackPanel _panel;
    private readonly TextBox _box;

    public FolderEditor(SettingInfo setting, Action<object?> commit, string? placeholder) : base(setting, commit)
    {
        _box = new TextBox { Width = 300 };
        Label(_box);
        if (!string.IsNullOrEmpty(placeholder)) TextBoxHelper.SetPlaceholder(_box, placeholder!);
        _box.TextChanged += (_, _) => Changed(_box.Text.Trim());
        var browse = Ui.Button("Browse", Glyphs.FolderOpen);
        browse.Margin = new Thickness(8, 0, 0, 0);
        AutomationProperties.SetName(browse, "Browse for " + setting.Attribute.Title.ToLowerInvariant());
        browse.Click += (_, _) => Browse(placeholder);
        _panel = new StackPanel { Orientation = Orientation.Horizontal };
        _panel.Children.Add(_box);
        _panel.Children.Add(browse);
    }

    public override FrameworkElement Control => _panel;

    protected override void Show(object? value)
    {
        string text = value as string ?? "";
        if (_box.IsKeyboardFocusWithin || _box.Text == text) return;
        _box.Text = text;
    }

    private void Browse(string? placeholder)
    {
        var window = Window.GetWindow(_box);
        IntPtr owner = window != null ? new WindowInteropHelper(window).Handle : IntPtr.Zero;
        string start = _box.Text.Trim().Length > 0 ? _box.Text.Trim() : placeholder ?? "";
        string? picked = FolderPicker.Pick(owner, start, "Choose the " + Setting.Attribute.Title.ToLowerInvariant());
        if (picked != null) _box.Text = picked;
    }
}

/// <summary>For a kind or type the window does not know: edit the value as invariant text.</summary>
internal sealed class FallbackEditor : CommitOnLeaveEditor
{
    public FallbackEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        Box.Width = 240;
        bool convertible = setting.Property.PropertyType == typeof(string) || setting.Property.PropertyType.IsEnum ||
                           typeof(IConvertible).IsAssignableFrom(setting.Property.PropertyType);
        Box.IsReadOnly = !convertible;
    }

    public override FrameworkElement Control => Box;

    protected override string Format(object? value) => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";

    protected override bool TryParse(string text, out object? value)
    {
        value = null;
        var type = ValueType;
        try
        {
            if (type == typeof(string)) value = text;
            else if (type.IsEnum) value = Enum.Parse(type, text.Trim(), ignoreCase: true);
            else value = Convert.ChangeType(text.Trim(), type, CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException || ex is ArgumentException)
        {
            Log.Info("Setting " + Setting.Name + ": the entered text is not a valid value.");
            return false;
        }
    }
}
