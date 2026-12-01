using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CrispShot.Core.Hotkeys;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>Every action that allows a hotkey, grouped like the tray menu, each with a hotkey box
/// and a status chip.</summary>
internal sealed class HotkeysPage : SettingsPage
{
    internal const string PrintScreenSettingName = "Use the Print screen key to open screen capture";

    private readonly AppServices _services;
    private readonly List<HotkeyRow> _rows = new List<HotkeyRow>();
    private InfoBar? _message;
    private InfoBar? _conflicts;

    public HotkeysPage(AppServices services, SettingsSectionInfo section)
        : base(section.Name, section.Attribute.Title, section.Attribute.Glyph)
    {
        _services = services;
        _services.HotkeysChanged += OnHotkeysChanged;
        _services.Hotkeys.StatusChanged += OnHotkeysChanged;
    }

    public override string? ResetSubject => "every shortcut";

    internal IReadOnlyList<HotkeyRow> Rows => _rows;

    internal HotkeyRow? FindRow(string actionId) => _rows.FirstOrDefault(r => r.Action.Id == actionId);

    protected override FrameworkElement Build()
    {
        var panel = new StackPanel();
        var intro = Ui.Text("Shortcuts work in every app. Select a shortcut and press the new keys; Backspace removes it.",
            "BodySecondaryTextStyle");
        intro.Margin = new Thickness(0, 0, 0, 16);
        panel.Children.Add(intro);

        _conflicts = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Some shortcuts are not working",
            IsOpen = false,
            Margin = new Thickness(0, 0, 0, 12),
        };
        var retry = Ui.Button("Try again", Glyphs.Refresh);
        retry.Click += (_, _) => _services.Guard("Registering hotkeys", _services.Hotkeys.RetryConflicts);
        _conflicts.Content = retry;
        panel.Children.Add(_conflicts);

        _message = new InfoBar { Severity = InfoBarSeverity.Informational, IsClosable = true, IsOpen = false, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(_message);

        var groups = new[] { ActionGroups.Capture, ActionGroups.Tools, ActionGroups.App };
        var actions = _services.Actions.Where(a => a.AllowHotkey).ToList();
        foreach (var group in groups.Concat(actions.Select(a => a.Group).Where(g => !groups.Contains(g)).Distinct()))
        {
            var inGroup = actions.Where(a => a.Group == group).OrderBy(a => a.Order).ToList();
            if (inGroup.Count == 0) continue;
            var header = Ui.Text(group == ActionGroups.App ? "Other" : group, "BodyStrongTextStyle");
            header.Margin = new Thickness(0, _rows.Count == 0 ? 0 : 20, 0, 8);
            panel.Children.Add(header);
            foreach (var action in inGroup)
            {
                var row = new HotkeyRow(_services, action);
                row.Box.GestureChosen += (_, gesture) => Apply(action, gesture);
                row.Retry.Click += (_, _) => _services.Guard("Registering hotkeys", _services.Hotkeys.RetryConflicts);
                _rows.Add(row);
                row.Card.Margin = Ui.CardGap;
                panel.Children.Add(row.Card);
            }
        }
        Refresh();
        return panel;
    }

    public override void Refresh()
    {
        if (_conflicts == null) return;
        foreach (var row in _rows) row.Refresh();
        var broken = _rows.Where(r => r.Status == HotkeyStatus.Conflict || r.Status == HotkeyStatus.Invalid).ToList();
        _conflicts.IsOpen = broken.Count > 0;
        if (broken.Count > 0)
        {
            _conflicts.Message = broken.Count == 1
                ? broken[0].Action.Title + " has a shortcut that another app is using, or that Windows reserves. Choose other keys, or close the other app and try again."
                : broken.Count + " shortcuts are used by other apps or reserved by Windows. Choose other keys, or close the other apps and try again.";
        }
    }

    public override void Reset()
    {
        _services.ResetHotkeys();
        ShowMessage("Shortcuts restored", "Every shortcut is back to its default.");
    }

    public override void Detach()
    {
        _services.HotkeysChanged -= OnHotkeysChanged;
        _services.Hotkeys.StatusChanged -= OnHotkeysChanged;
        foreach (var row in _rows) row.Box.CancelRecording();
    }

    private void OnHotkeysChanged(object? sender, EventArgs e)
    {
        // Suspend and resume also raise StatusChanged; a recording box reads the state at its end.
        if (_rows.Any(r => r.Box.IsRecording)) return;
        Refresh();
    }

    /// <summary>Assigns the gesture. A combination already used by another action moves here,
    /// because Windows accepts each combination once per app.</summary>
    internal void Apply(AppAction action, HotkeyGesture? gesture)
    {
        _services.Guard("Changing the shortcut", () =>
        {
            string? moved = null;
            if (gesture != null)
            {
                foreach (var other in _services.Actions.Where(a => a.AllowHotkey && a.Id != action.Id))
                {
                    if (!gesture.Equals(_services.GetHotkey(other.Id))) continue;
                    _services.SetHotkey(other.Id, null);
                    moved = other.Title;
                }
            }
            var status = _services.SetHotkey(action.Id, gesture);
            Log.Info("Hotkey for " + action.Id + " set to " + (gesture?.ToString() ?? "none") + ", status " + status + ".");
            if (moved != null)
                ShowMessage("Shortcut moved", gesture!.ToDisplayString() + " now runs " + action.Title.ToLowerInvariant() +
                                              ". " + moved + " no longer has a shortcut.");
            else if (_message != null) _message.IsOpen = false;
            Refresh();
        });
    }

    private void ShowMessage(string title, string message)
    {
        if (_message == null) return;
        _message.Title = title;
        _message.Message = message;
        _message.IsOpen = true;
    }

    internal static void OpenWindowsKeyboardSettings()
    {
        try
        {
            // A local Windows Settings page, not a web address.
            Process.Start(new ProcessStartInfo("ms-settings:easeofaccess-keyboard") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Warn("Could not open the Windows keyboard settings.", ex);
        }
    }
}

/// <summary>One action on the hotkeys page.</summary>
internal sealed class HotkeyRow
{
    private readonly AppServices _services;
    private readonly HotkeyStatusChip _chip = new HotkeyStatusChip();
    private readonly InfoBar _printScreenNote;

    public HotkeyRow(AppServices services, AppAction action)
    {
        _services = services;
        Action = action;
        Box = new HotkeyBox(services.Hotkeys);
        AutomationProperties.SetName(Box, "Shortcut for " + action.Title.ToLowerInvariant());
        AutomationProperties.SetAutomationId(Box, "Hotkey." + action.Id);

        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        _chip.Margin = new Thickness(0, 0, 16, 0);
        controls.Children.Add(_chip);
        controls.Children.Add(Box);

        Retry = Ui.Button("Try again", Glyphs.Refresh);
        var openSettings = Ui.Button("Open keyboard settings", Glyphs.Settings);
        openSettings.Margin = new Thickness(8, 0, 0, 0);
        openSettings.Click += (_, _) => HotkeysPage.OpenWindowsKeyboardSettings();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(Retry);
        buttons.Children.Add(openSettings);
        _printScreenNote = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Windows is using the Print Screen key",
            Message = "Windows opens its own screen capture when you press Print Screen. To use the key here, turn off “" +
                      HotkeysPage.PrintScreenSettingName + "” in Windows Settings, Accessibility, Keyboard, then select Try again. " +
                      AppInfo.Name + " does not change this setting for you.",
            Content = buttons,
            IsOpen = false,
            Margin = new Thickness(0, 12, 0, 0),
        };

        var stack = new StackPanel();
        stack.Children.Add(Ui.Row(action.Title, Description(action), controls, string.IsNullOrEmpty(action.Glyph) ? null : action.Glyph));
        stack.Children.Add(_printScreenNote);
        Card = Ui.Card(stack);
    }

    public AppAction Action { get; }
    public HotkeyBox Box { get; }
    public Button Retry { get; }
    public Border Card { get; }
    public HotkeyStatus Status { get; private set; }
    internal HotkeyStatusChip Chip => _chip;
    internal bool ShowsPrintScreenNote => _printScreenNote.IsOpen;

    public void Refresh()
    {
        Status = _services.GetHotkeyStatus(Action.Id);
        var gesture = _services.GetHotkey(Action.Id);
        if (!Box.IsRecording) Box.Gesture = gesture;
        Box.Status = Status;
        _chip.Show(Status);
        _printScreenNote.IsOpen = Status == HotkeyStatus.Conflict && HotkeyRules.IsBarePrintScreen(gesture);
    }

    /// <summary>Shows the state for a snapshot without touching Windows (self-test).</summary>
    internal void ShowState(HotkeyGesture? gesture, HotkeyStatus status)
    {
        Status = status;
        Box.Gesture = gesture;
        Box.Status = status;
        _chip.Show(status);
        _printScreenNote.IsOpen = status == HotkeyStatus.Conflict && HotkeyRules.IsBarePrintScreen(gesture);
    }

    private static string Description(AppAction action)
    {
        string defaults = !string.IsNullOrEmpty(action.DefaultHotkey) && HotkeyGesture.TryParse(action.DefaultHotkey, out var g)
            ? "Default: " + g.ToDisplayString() : "";
        if (string.IsNullOrEmpty(action.Description)) return defaults;
        return defaults.Length == 0 ? action.Description : action.Description + " " + defaults + ".";
    }
}

/// <summary>Status of one hotkey: a coloured glyph and a short phrase.</summary>
internal sealed class HotkeyStatusChip : StackPanel
{
    private readonly TextBlock _icon;
    private readonly TextBlock _text;

    public HotkeyStatusChip()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        _icon = Ui.Icon(Glyphs.Check);
        _icon.SetResourceReference(TextBlock.FontSizeProperty, "SmallIconFontSize");
        _icon.Margin = new Thickness(0, 1, 6, 0);
        _icon.VerticalAlignment = VerticalAlignment.Center;
        _text = Ui.Text("", "CaptionSecondaryTextStyle");
        _text.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_icon);
        Children.Add(_text);
    }

    public string Text => _text.Text;

    public void Show(HotkeyStatus status)
    {
        (string glyph, string brush, string text) = status switch
        {
            HotkeyStatus.Registered => (Glyphs.Completed, "SuccessBrush", "Active"),
            HotkeyStatus.Conflict => (Glyphs.Warning, "WarningBrush", "In use by another app"),
            HotkeyStatus.Invalid => (Glyphs.Error, "DangerBrush", "Not a valid shortcut"),
            _ => (Glyphs.Remove, "TextTertiaryBrush", "Not set"),
        };
        _icon.Text = glyph;
        _icon.SetResourceReference(TextBlock.ForegroundProperty, brush);
        _text.Text = text;
        AutomationProperties.SetName(this, text);
    }
}
