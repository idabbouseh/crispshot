using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>A page generated from one settings section: one card per visible [Setting], in order.
/// Properties other builders add appear here without UI work.</summary>
internal sealed class SectionPage : SettingsPage
{
    private readonly AppServices _services;
    private readonly SettingsSectionInfo _section;
    private readonly List<SettingEditor> _editors = new List<SettingEditor>();
    private InfoBar? _autostartNote;

    public SectionPage(AppServices services, SettingsSectionInfo section)
        : base(section.Name, section.Attribute.Title, section.Attribute.Glyph)
    {
        _services = services;
        _section = section;
    }

    public SettingsSectionInfo Section => _section;

    /// <summary>The generated controls, by property name (self-test access).</summary>
    public IReadOnlyDictionary<string, FrameworkElement> Controls =>
        _editors.ToDictionary(e => e.Setting.Name, e => e.Control);

    internal SettingEditor? FindEditor(string propertyName) => _editors.FirstOrDefault(e => e.Setting.Name == propertyName);

    public override string? ResetSubject => "every " + Title.ToLowerInvariant() + " setting";

    protected override FrameworkElement Build()
    {
        var panel = new StackPanel();
        if (IsGeneral)
        {
            _autostartNote = new InfoBar
            {
                Severity = InfoBarSeverity.Warning,
                Title = "Start with Windows opens another copy",
                IsClosable = true,
                IsOpen = false,
                Margin = new Thickness(0, 0, 0, 12),
            };
            panel.Children.Add(_autostartNote);
        }
        foreach (var setting in _section.Settings)
        {
            if (setting.Kind == SettingKind.Hidden) continue;
            // Windows gives the Store package its Start entry, so there is nothing to switch.
            if (IsStartMenu(setting) && !PackageInfo.Edition.OffersStartMenuShortcut) continue;
            var editor = SettingEditor.Create(setting, value => Write(setting, value), FolderPlaceholder(setting));
            _editors.Add(editor);
            var card = Ui.Card(Ui.Row(setting.Attribute.Title, setting.Attribute.Description, editor.Control));
            card.Margin = Ui.CardGap;
            panel.Children.Add(card);
        }
        if (_editors.Count == 0) panel.Children.Add(Ui.Text("There are no settings here yet.", "BodySecondaryTextStyle"));
        Refresh();
        return panel;
    }

    public override void Refresh()
    {
        if (!IsBuilt && _editors.Count == 0) return;
        foreach (var editor in _editors)
        {
            try
            {
                editor.Load(Read(editor.Setting));
            }
            catch (Exception ex)
            {
                Log.Warn("Could not show the setting " + _section.Name + "." + editor.Setting.Name + ".", ex);
            }
        }
        UpdateAutostartNote();
    }

    public override void Reset()
    {
        var settings = _services.Settings;
        var old = _section.GetSection(settings);
        _section.Reset(settings);
        var fresh = _section.GetSection(settings);
        // Hidden values are app state (first run, tool memory), not preferences: keep them.
        foreach (var s in _section.Settings.Where(s => s.Kind == SettingKind.Hidden))
            s.SetValue(fresh, s.GetValue(old));
        _services.Store.Save();
        Log.Info("Settings section " + _section.Name + " reset to defaults.");
    }

    private bool IsGeneral => _section.SectionType == typeof(GeneralSettings);

    private bool IsAutostart(SettingInfo s) => IsGeneral && s.Name == nameof(GeneralSettings.StartWithWindows);

    private bool IsStartMenu(SettingInfo s) => IsGeneral && s.Name == nameof(GeneralSettings.ShowInStartMenu);

    private object? Read(SettingInfo setting)
    {
        // The registry is the truth for Start with Windows; the stored value can lag behind it
        // (a failed write, or the user removed the Run value elsewhere). The self-test never
        // writes the registry, so it shows the stored value.
        if (IsAutostart(setting) && !_services.IsSelfTest) return Autostart.IsEnabled;
        if (IsStartMenu(setting) && !_services.IsSelfTest) return StartMenuShortcut.Exists(StartMenuShortcut.DefaultPath);
        return setting.GetValue(_section.GetSection(_services.Settings));
    }

    private void Write(SettingInfo setting, object? value)
    {
        try
        {
            setting.SetValue(_section.GetSection(_services.Settings), value);
            // Raises Store.Changed: the shell applies theme, hotkeys and autostart, and the
            // window refreshes every page (clamped values show their final form).
            _services.Store.Save();
        }
        catch (Exception ex)
        {
            Log.Error("Could not change the setting " + _section.Name + "." + setting.Name + ".", ex);
            Refresh();
        }
    }

    private void UpdateAutostartNote()
    {
        if (_autostartNote == null) return;
        if (PackageInfo.Edition.UsesStartupTask)
        {
            // Windows owns the startup task: the user (Settings > Apps > Startup, Task Manager) or
            // policy can lock it, and then the switch is disabled with a one-line reason.
            var toggle = Autostart.Toggle;
            var editor = FindEditor(nameof(GeneralSettings.StartWithWindows));
            if (editor != null) editor.Control.IsEnabled = toggle.CanChange;
            _autostartNote.Severity = InfoBarSeverity.Informational;
            _autostartNote.Title = "Start with Windows is set in Windows";
            _autostartNote.Message = toggle.Explanation ?? "";
            _autostartNote.IsOpen = toggle.Explanation != null;
            return;
        }
        if (_services.IsSelfTest) return;
        bool otherCopy = Autostart.IsEnabled && !Autostart.PointsToThisExe;
        if (otherCopy)
        {
            _autostartNote.Message = "Windows starts " + (Core.CommandLine.AutostartCommand.GetPath(Autostart.RegisteredCommand) ?? "another file") +
                                     ". Turn Start with Windows off and on again to start this copy instead.";
        }
        _autostartNote.IsOpen = otherCopy;
    }

    private string? FolderPlaceholder(SettingInfo setting)
    {
        if (_section.SectionType != typeof(CaptureSettings) || setting.Name != nameof(CaptureSettings.SaveFolder)) return null;
        try
        {
            return Paths.DefaultCaptureDir;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not resolve the default captures folder.", ex);
            return null;
        }
    }
}
