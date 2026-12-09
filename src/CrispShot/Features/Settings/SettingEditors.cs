using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using CrispShot.Core.Annotations;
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
            case SettingKind.Color when type == typeof(string):
                return new ColorEditor(setting, commit);
            case SettingKind.Preset when type == typeof(EditorStylePreset):
                return new PresetEditor(setting, commit);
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

/// <summary>The editor's eight swatches, a hex box and a clear button, as one control. The value
/// is "#RRGGBB" or "" (not set); <see cref="Picked"/> reports each change the user makes.</summary>
internal sealed class ColorField
{
    private readonly List<RadioButton> _swatches = new List<RadioButton>();
    private string _value = "";
    private bool _showing;

    public ColorField(string title, string clearToolTip)
    {
        Panel = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "color-" + Guid.NewGuid().ToString("N");
        for (int i = 0; i < AnnotationMetrics.Palette.Length; i++)
        {
            uint color = AnnotationMetrics.Palette[i];
            string hex = AnnotationMetrics.ToHex(color);
            string name = AnnotationMetrics.PaletteNames[i];
            var swatch = new RadioButton
            {
                GroupName = group,
                Tag = hex,
                Width = 24,
                Height = 32,
                Background = Themes.Swatches.Brush(color),
                Template = Themes.Swatches.Template(),
                ToolTip = name + " " + hex,
                Cursor = Cursors.Hand,
            };
            AutomationProperties.SetName(swatch, title + ": " + name);
            swatch.Checked += (_, _) =>
            {
                if (_showing) return;
                Pick(hex);
            };
            _swatches.Add(swatch);
            Panel.Children.Add(swatch);
        }
        Box = new TextBox { Width = 96, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Box, title + " hex code");
        TextBoxHelper.SetPlaceholder(Box, "Tool's last");
        Box.LostKeyboardFocus += (_, _) => CommitText();
        Box.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            CommitText();
            e.Handled = true;
        };
        Panel.Children.Add(Box);
        var clear = Ui.Button("", Glyphs.Close, "SubtleButtonStyle");
        clear.Margin = new Thickness(4, 0, 0, 0);
        clear.ToolTip = clearToolTip;
        AutomationProperties.SetName(clear, "Clear " + title.ToLowerInvariant());
        clear.Click += (_, _) => Pick("");
        Panel.Children.Add(clear);
    }

    public StackPanel Panel { get; }
    public TextBox Box { get; }
    public IReadOnlyList<RadioButton> Swatches => _swatches;

    /// <summary>A new value the user chose (already normalised).</summary>
    public event Action<string>? Picked;

    /// <summary>Shows a value without reporting it.</summary>
    public void Show(string? value)
    {
        _value = value ?? "";
        // Never rewrite a box the user is typing in.
        if (!Box.IsKeyboardFocusWithin) Box.Text = _value;
        _showing = true;
        try
        {
            foreach (var swatch in _swatches)
                swatch.IsChecked = string.Equals((string)swatch.Tag, _value, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            _showing = false;
        }
    }

    private void CommitText()
    {
        if (!EditorStartup.TryNormalizeStartColor(Box.Text, out string normalized))
        {
            Log.Info("Colour setting: \"" + Box.Text.Trim() + "\" is not a hex colour; keeping " + (_value.Length > 0 ? _value : "the tool's last colour") + ".");
            Box.Text = _value;
            return;
        }
        if (!string.Equals(normalized, _value, StringComparison.Ordinal)) Pick(normalized);
        else Box.Text = _value;
    }

    private void Pick(string value)
    {
        Show(value);
        Box.Text = value;
        Picked?.Invoke(value);
    }
}

/// <summary>A colour setting stored as "#RRGGBB" or "" (not set: the tool keeps its last colour).</summary>
internal sealed class ColorEditor : SettingEditor
{
    private readonly ColorField _field;

    public ColorEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        _field = new ColorField(setting.Attribute.Title, "Clear: keep each tool's last colour");
        AutomationProperties.SetAutomationId(_field.Box, setting.Property.DeclaringType?.Name + "." + setting.Name);
        _field.Picked += value => Changed(value);
    }

    public override FrameworkElement Control => _field.Panel;

    internal ColorField Field => _field;

    internal IReadOnlyList<RadioButton> Swatches => _field.Swatches;

    protected override void Show(object? value) => _field.Show(value as string);
}

/// <summary>An editor style preset: tool and size lists over the colour field. Every change
/// commits a new <see cref="EditorStylePreset"/>.</summary>
internal sealed class PresetEditor : SettingEditor
{
    private readonly StackPanel _panel;
    private readonly ComboBox _tool;
    private readonly ComboBox _size;
    private readonly ColorField _color;
    private EditorStylePreset _value = new EditorStylePreset();
    private bool _showing;

    public PresetEditor(SettingInfo setting, Action<object?> commit) : base(setting, commit)
    {
        string title = setting.Attribute.Title;
        _tool = Choices(typeof(EditorPresetTool), title + " tool", 180);
        _size = Choices(typeof(EditorStartSize), title + " size", 170);
        _size.Margin = new Thickness(8, 0, 0, 0);
        _tool.SelectionChanged += (_, _) => Edit(p => p.Tool = (EditorPresetTool)((ComboBoxItem)_tool.SelectedItem).Tag);
        _size.SelectionChanged += (_, _) => Edit(p => p.Size = (EditorStartSize)((ComboBoxItem)_size.SelectedItem).Tag);
        _color = new ColorField(title + " colour", "Clear: use the tool's last colour");
        _color.Picked += value => Edit(p => p.Color = value);
        var lists = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        lists.Children.Add(_tool);
        lists.Children.Add(_size);
        _color.Panel.HorizontalAlignment = HorizontalAlignment.Right;
        _color.Panel.Margin = new Thickness(0, 6, 0, 0);
        _panel = new StackPanel();
        _panel.Children.Add(lists);
        _panel.Children.Add(_color.Panel);
        AutomationProperties.SetName(_panel, title);
    }

    public override FrameworkElement Control => _panel;

    internal ComboBox ToolBox => _tool;
    internal ComboBox SizeBox => _size;
    internal ColorField Color => _color;

    protected override void Show(object? value)
    {
        _value = (value as EditorStylePreset)?.Copy() ?? new EditorStylePreset();
        _showing = true;
        try
        {
            Select(_tool, _value.Tool);
            Select(_size, _value.Size);
            _color.Show(_value.Color);
        }
        finally
        {
            _showing = false;
        }
    }

    private void Edit(Action<EditorStylePreset> change)
    {
        if (_showing) return;
        if (_tool.SelectedItem == null || _size.SelectedItem == null) return;
        var next = _value.Copy();
        change(next);
        _value = next;
        Changed(next.Copy());
    }

    private ComboBox Choices(Type enumType, string name, double width)
    {
        var combo = new ComboBox { Width = width };
        AutomationProperties.SetName(combo, name);
        foreach (var value in Enum.GetValues(enumType))
            combo.Items.Add(new ComboBoxItem { Content = EnumNames.Get(value), Tag = value });
        return combo;
    }

    private static void Select(ComboBox combo, object value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (!Equals(item.Tag, value)) continue;
            combo.SelectedItem = item;
            return;
        }
        combo.SelectedIndex = 0;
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
