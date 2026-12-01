using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CrispShot.Core.Hotkeys;
using CrispShot.Core.Settings;
using CrispShot.Platform;
using CrispShot.SelfTest;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>Opens the settings window, checks the pages against the schema and the single-window
/// rule, and snapshots every page in both themes.</summary>
[SelfTestTimeout(240)]
internal sealed class SettingsPagesSelfTest : ISelfTest
{
    public string Name => "Settings.Pages";

    public void Run(SelfTestContext ctx)
    {
        var ui = ctx.Services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module replaced the settings fallback");
        try
        {
            ui!.Show();
            ctx.DoEvents();
            var window = ui.Window;
            ctx.Require(window != null && window.IsVisible, "Show opens the settings window");
            window!.Width = 1040;
            window.Height = 720;

            var expected = SettingsSchema.Sections
                .Where(s => s.SectionType == typeof(HotkeySettings) || s.Settings.Any(v => v.Kind != SettingKind.Hidden))
                .Select(s => s.Name).Concat(new[] { PageCatalog.AboutKey }).ToList();
            var actual = window.Pages.Select(p => p.Key).ToList();
            ctx.Check(expected.SequenceEqual(actual),
                "the page list matches the schema sections (expected " + string.Join(", ", expected) + "; got " + string.Join(", ", actual) + ")");
            ctx.Check(window.Navigation.Items.Count == window.Pages.Count, "every page has a navigation entry");
            foreach (var hidden in SettingsSchema.Sections.Where(s => !expected.Contains(s.Name)))
                ctx.Note("Section " + hidden.Name + " has only hidden settings and no page.");

            ui.Show("Capture");
            ctx.DoEvents();
            ctx.Check(ui.Window == window, "a second Show reuses the open window");
            ctx.Check(Application.Current.Windows.OfType<SettingsWindow>().Count() == 1, "only one settings window exists");
            ctx.Check(window.CurrentPage?.Key == "Capture", "Show(\"Capture\") selects the Capture page");
            ui.Show("about");
            ctx.DoEvents();
            ctx.Check(window.CurrentPage?.Key == PageCatalog.AboutKey, "page names match case-insensitively");

            foreach (var page in window.Pages.OfType<SectionPage>())
            {
                window.SelectPage(page.Key);
                ctx.DoEvents();
                int visible = page.Section.Settings.Count(s => s.Kind != SettingKind.Hidden);
                ctx.Check(page.Controls.Count == visible, page.Key + ": one control per visible setting (" + page.Controls.Count + " of " + visible + ")");
                foreach (var editor in page.Section.Settings.Where(s => s.Kind != SettingKind.Hidden).Select(s => page.FindEditor(s.Name)))
                {
                    if (editor is FallbackEditor) ctx.Note(page.Key + "." + editor.Setting.Name + " uses the text fallback (kind " + editor.Setting.Kind + ").");
                }
            }
            var hotkeys = window.FindPage<HotkeysPage>();
            if (hotkeys != null)
            {
                window.SelectPage(hotkeys.Key);
                ctx.DoEvents();
                int expectedRows = ctx.Services.Actions.Count(a => a.AllowHotkey);
                ctx.Check(hotkeys.Rows.Count == expectedRows, "the hotkeys page lists every action that allows a hotkey");
            }
            var about = window.FindPage<AboutPage>();
            if (about != null)
            {
                window.SelectPage(about.Key);
                ctx.DoEvents();
                ctx.Check(ContainsText(about.Content, AboutPage.OfflineLine), "the About page states that it works offline");
                ctx.Check(ContainsText(about.Content, AppInfo.Version), "the About page shows the version");
            }

            SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
            {
                foreach (var page in window.Pages)
                {
                    window.SelectPage(page.Key);
                    ctx.DoEvents();
                    string key = page.Key.ToLowerInvariant();
                    ctx.SaveSnapshot("settings-" + key + "-" + theme, window);
                    var host = window.PageHost;
                    if (host.ActualHeight > window.ActualHeight - 120)
                        ctx.SaveSnapshot("settings-" + key + "-" + theme + "-full", SettingsSelfTestSupport.RenderElement(host));
                }
            });
        }
        finally
        {
            ui?.Window?.Close();
            ctx.DoEvents();
        }
        ctx.Check(ui!.Window == null, "closing the window clears it, so the next Show opens a new one");
    }

    private static bool ContainsText(DependencyObject root, string text)
    {
        if (root is TextBlock tb && tb.Text.Contains(text)) return true;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (ContainsText(child, text)) return true;
        }
        return false;
    }
}

/// <summary>Drives the generated controls like a user and checks each change reaches the live
/// settings and the settings file.</summary>
internal sealed class SettingsControlsSelfTest : ISelfTest
{
    public string Name => "Settings.GeneratedControls";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module replaced the settings fallback");
        var backup = services.Settings.Clone();
        int changes = 0;
        EventHandler onChanged = (_, _) => changes++;
        services.Store.Changed += onChanged;
        try
        {
            ui!.Show("Capture");
            ctx.DoEvents();
            var window = ui.Window!;

            // Toggle: prefer Capture.ShowMagnifier, else the first toggle that is not autostart.
            var (togglePage, toggleEditor) = FindEditor<ToggleEditor>(window, "Capture", nameof(CaptureSettings.ShowMagnifier));
            ctx.Require(toggleEditor != null, "a generated toggle exists");
            window.SelectPage(togglePage!.Key);
            ctx.DoEvents();
            var toggle = (CheckBox)toggleEditor!.Control;
            var setting = toggleEditor.Setting;
            bool before = (bool)setting.GetValue(togglePage.Section.GetSection(services.Settings))!;
            ctx.Check(toggle.IsChecked == before, "the toggle shows the stored value");
            changes = 0;
            toggle.IsChecked = !before;
            ctx.DoEvents();
            ctx.Check((bool)setting.GetValue(togglePage.Section.GetSection(services.Settings))! == !before,
                "flipping the toggle changes " + togglePage.Key + "." + setting.Name);
            ctx.Check(changes >= 1, "flipping the toggle saves (Store.Changed raised)");
            services.Store.Flush();
            ctx.Check(ReadFromFile(services, togglePage.Section, setting) is bool saved && saved == !before, "the new value is in the settings file");
            toggle.IsChecked = before;
            ctx.DoEvents();
            ctx.Check((bool)setting.GetValue(togglePage.Section.GetSection(services.Settings))! == before, "flipping back restores the value");

            // Choice.
            var (choicePage, choice) = FindEditor<ChoiceEditor>(window, "Capture", nameof(CaptureSettings.ImageFormat));
            if (choice != null)
            {
                window.SelectPage(choicePage!.Key);
                ctx.DoEvents();
                var combo = (ComboBox)choice.Control;
                var oldValue = choice.Setting.GetValue(choicePage.Section.GetSection(services.Settings));
                int next = (combo.SelectedIndex + 1) % Math.Max(1, combo.Items.Count);
                combo.SelectedIndex = next;
                ctx.DoEvents();
                var newValue = choice.Setting.GetValue(choicePage.Section.GetSection(services.Settings));
                ctx.Check(Equals(newValue, ((ComboBoxItem)combo.Items[next]).Tag), "choosing an item changes " + choicePage.Key + "." + choice.Setting.Name);
                ctx.Check(combo.Items.Count < 2 || !Equals(newValue, oldValue), "the combo box offers more than the current value");
            }

            // Slider: the value is converted to the property type and clamped.
            var (sliderPage, slider) = FindEditor<SliderEditor>(window, "Capture", nameof(CaptureSettings.JpegQuality));
            if (slider != null)
            {
                window.SelectPage(sliderPage!.Key);
                ctx.DoEvents();
                slider.Slider.Value = slider.Slider.Maximum;
                ctx.DoEvents();
                var value = slider.Setting.GetValue(sliderPage.Section.GetSection(services.Settings));
                ctx.Check(value != null && value.GetType() == slider.Setting.Property.PropertyType && Numbers.ToDouble(value) == slider.Setting.Attribute.Max,
                    "moving the slider to the end stores the maximum as " + slider.Setting.Property.PropertyType.Name);
            }

            // Reset on a section that the self-test host does not depend on.
            var resetPage = window.Pages.OfType<SectionPage>().FirstOrDefault(p => p.Section.SectionType == typeof(ToastSettings))
                            ?? window.Pages.OfType<SectionPage>().LastOrDefault();
            if (resetPage != null)
            {
                window.SelectPage(resetPage.Key);
                ctx.DoEvents();
                resetPage.Reset();
                ctx.DoEvents();
                var defaults = Activator.CreateInstance(resetPage.Section.SectionType)!;
                var live = resetPage.Section.GetSection(services.Settings);
                bool allDefault = resetPage.Section.Settings.Where(s => s.Kind != SettingKind.Hidden)
                    .All(s => Equals(s.GetValue(live), s.GetValue(defaults)));
                ctx.Check(allDefault, "Reset to defaults restores every " + resetPage.Key + " setting");
            }
        }
        finally
        {
            services.Store.Changed -= onChanged;
            foreach (var section in SettingsSchema.Sections) section.Property.SetValue(services.Settings, section.GetSection(backup), null);
            services.Store.Save();
            ui?.Window?.Close();
            ctx.DoEvents();
        }
    }

    private static (SectionPage? Page, T? Editor) FindEditor<T>(SettingsWindow window, string preferredPage, string preferredSetting) where T : SettingEditor
    {
        var pages = window.Pages.OfType<SectionPage>().ToList();
        foreach (var page in pages) _ = page.Content;
        var preferred = pages.FirstOrDefault(p => p.Key == preferredPage)?.FindEditor(preferredSetting) as T;
        if (preferred != null) return (pages.First(p => p.Key == preferredPage), preferred);
        foreach (var page in pages)
        {
            foreach (var s in page.Section.Settings)
            {
                if (page.FindEditor(s.Name) is T editor && !(page.Section.SectionType == typeof(GeneralSettings) &&
                                                                (s.Name == nameof(GeneralSettings.StartWithWindows) || s.Name == nameof(GeneralSettings.ShowInStartMenu))))
                    return (page, editor);
            }
        }
        return (null, null);
    }

    private static object? ReadFromFile(AppServices services, SettingsSectionInfo section, SettingInfo setting)
    {
        if (!File.Exists(services.Store.FilePath)) return null;
        var saved = SettingsSerializer.FromJson(File.ReadAllText(services.Store.FilePath));
        return setting.GetValue(section.GetSection(saved));
    }
}

/// <summary>The hotkey box: recording logic, suspend and resume on every way out, applying a
/// gesture through the hotkeys page, and snapshots of the idle, recording and conflict states.</summary>
[SelfTestTimeout(180)]
internal sealed class HotkeyBoxSelfTest : ISelfTest
{
    public string Name => "Settings.HotkeyBox";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var hotkeys = services.Hotkeys;
        var region = services.FindAction(ActionIds.CaptureRegion) ?? services.Actions.First(a => a.AllowHotkey);
        var bindings = new Dictionary<string, string>(services.Settings.Hotkeys.Bindings);
        try
        {
            CheckRecordingLogic(ctx, services, region);
            CheckApplyThroughPage(ctx, services);
            SnapshotStates(ctx, services, region);
        }
        finally
        {
            if (hotkeys.IsSuspended) hotkeys.Resume();
            services.Store.Update(s =>
            {
                s.Hotkeys.Bindings.Clear();
                foreach (var pair in bindings) s.Hotkeys.Bindings[pair.Key] = pair.Value;
            });
            (services.SettingsUi as SettingsUi)?.Window?.Close();
            ctx.DoEvents();
        }
    }

    private static void CheckRecordingLogic(SelfTestContext ctx, AppServices services, AppAction action)
    {
        var hotkeys = services.Hotkeys;
        var row = new HotkeyRow(services, action);
        var host = HostWindow(row.Card, 120);
        HotkeyGesture? chosen = null;
        int chosenCount = 0;
        row.Box.GestureChosen += (_, g) =>
        {
            chosen = g;
            chosenCount++;
        };
        try
        {
            host.Show();
            ctx.DoEvents();
            row.Box.Gesture = HotkeyGesture.Parse("Ctrl+PrintScreen");

            row.Box.StartRecording();
            ctx.Check(row.Box.IsRecording && hotkeys.IsSuspended, "recording suspends the global hotkeys");
            ctx.Check(row.Box.HandleKey(Key.LeftCtrl, ModifierKeys.Control, false) && row.Box.IsRecording, "a lone modifier does not end recording");
            row.Box.HandleKey(Key.K, ModifierKeys.Control | ModifierKeys.Shift, false);
            ctx.Check(chosen != null && chosen.ToString() == "Ctrl+Shift+K", "Ctrl+Shift+K is recorded (got " + chosen + ")");
            ctx.Check(!row.Box.IsRecording && !hotkeys.IsSuspended, "recording a gesture resumes the hotkeys");

            row.Box.StartRecording();
            row.Box.HandleKey(Key.F, ModifierKeys.Alt, false);
            ctx.Check(chosen?.ToString() == "Alt+F", "an Alt combination is recorded from its real key (got " + chosen + ")");

            chosenCount = 0;
            row.Box.StartRecording();
            row.Box.HandleKey(Key.Escape, ModifierKeys.None, false);
            ctx.Check(chosenCount == 0 && !row.Box.IsRecording && !hotkeys.IsSuspended, "Esc cancels and resumes the hotkeys");

            row.Box.StartRecording();
            row.Box.HandleKey(Key.Snapshot, ModifierKeys.Control, false);
            ctx.Check(chosenCount == 1 && chosen?.ToString() == "Ctrl+PrintScreen", "PrtScn is taken on key-down when Windows sends one");
            row.Box.StartRecording();
            row.Box.HandleKey(Key.Snapshot, ModifierKeys.None, true);
            ctx.Check(chosen?.ToString() == "PrintScreen" && !hotkeys.IsSuspended, "PrtScn is recorded on key-up (got " + chosen + ")");

            row.Box.StartRecording();
            row.Box.HandleKey(Key.A, ModifierKeys.None, false);
            ctx.Check(row.Box.IsRecording, "a plain letter is refused and recording continues");
            row.Box.HandleKey(Key.A, ModifierKeys.None, true);
            ctx.Check(row.Box.IsRecording, "a key-up other than PrtScn is ignored");
            row.Box.HandleKey(Key.Back, ModifierKeys.None, false);
            ctx.Check(chosen == null && row.Box.Gesture == null && !hotkeys.IsSuspended, "Backspace clears the shortcut");

            row.Box.StartRecording();
            ctx.Check(!row.Box.HandleKey(Key.Tab, ModifierKeys.None, false) && !row.Box.IsRecording && !hotkeys.IsSuspended,
                "plain Tab leaves recording so focus can move on");

            row.Box.StartRecording();
            host.Close();
            ctx.DoEvents();
            ctx.Check(!row.Box.IsRecording && !hotkeys.IsSuspended, "closing the window while recording resumes the hotkeys");
        }
        finally
        {
            if (host.IsLoaded) host.Close();
        }
    }

    private static void CheckApplyThroughPage(SelfTestContext ctx, AppServices services)
    {
        var ui = (SettingsUi)services.SettingsUi;
        ui.Show("Hotkeys");
        ctx.DoEvents();
        var page = ui.Window?.FindPage<HotkeysPage>();
        ctx.Require(page != null && page.Rows.Count > 0, "the hotkeys page has rows");
        var target = page!.Rows.FirstOrDefault(r => string.IsNullOrEmpty(r.Action.DefaultHotkey)) ?? page.Rows.Last();
        var gesture = HotkeyGesture.Parse("Ctrl+Alt+Shift+F9");
        target.Box.StartRecording();
        target.Box.HandleKey(Key.F9, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, false);
        ctx.DoEvents();
        ctx.Check(services.Settings.Hotkeys.Bindings.TryGetValue(target.Action.Id, out var stored) && stored == gesture.ToString(),
            "a recorded gesture is stored for " + target.Action.Id);
        var status = services.GetHotkeyStatus(target.Action.Id);
        ctx.Check(status == HotkeyStatus.Registered || status == HotkeyStatus.Conflict, "the new hotkey is registered or reported as a conflict (" + status + ")");
        ctx.Check(target.Status == status && target.Chip.Text.Length > 0, "the status chip follows the hotkey status");
        ctx.Note("Ctrl+Alt+Shift+F9 status on this machine: " + status + ".");

        var other = page.Rows.FirstOrDefault(r => r != target && services.GetHotkey(r.Action.Id) != null);
        if (other != null)
        {
            var taken = services.GetHotkey(other.Action.Id)!;
            page.Apply(target.Action, taken);
            ctx.DoEvents();
            ctx.Check(taken.Equals(services.GetHotkey(target.Action.Id)) && services.GetHotkey(other.Action.Id) == null,
                "a gesture used by another action moves to the new one");
        }
    }

    private static void SnapshotStates(SelfTestContext ctx, AppServices services, AppAction action)
    {
        var idle = new HotkeyRow(services, action);
        var recording = new HotkeyRow(services, action);
        var conflict = new HotkeyRow(services, action);
        var panel = new StackPanel { Margin = new Thickness(24) };
        foreach (var row in new[] { idle, recording, conflict })
        {
            row.Card.Margin = Ui.CardGap;
            panel.Children.Add(row.Card);
        }
        var host = HostWindow(panel, 560);
        try
        {
            host.Show();
            ctx.DoEvents();
            idle.ShowState(HotkeyGesture.Parse("Ctrl+PrintScreen"), HotkeyStatus.Registered);
            conflict.ShowState(HotkeyGesture.Parse("PrintScreen"), HotkeyStatus.Conflict);
            ctx.Check(conflict.ShowsPrintScreenNote, "a bare PrtScn conflict explains the Windows setting");
            recording.ShowState(HotkeyGesture.Parse("Ctrl+Shift+PrintScreen"), HotkeyStatus.Registered);
            recording.Box.Focus();
            recording.Box.StartRecording();
            recording.Box.HandleKey(Key.LeftCtrl, ModifierKeys.Control | ModifierKeys.Shift, false);
            SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
            {
                ctx.SaveSnapshot("settings-hotkeybox-idle-" + theme, SettingsSelfTestSupport.RenderElement(idle.Card));
                ctx.SaveSnapshot("settings-hotkeybox-recording-" + theme, SettingsSelfTestSupport.RenderElement(recording.Card));
                ctx.SaveSnapshot("settings-hotkeybox-conflict-" + theme, SettingsSelfTestSupport.RenderElement(conflict.Card));
            });
            ctx.Check(recording.Box.IsRecording, "the recording state survives a theme switch");
            recording.Box.CancelRecording();
            ctx.Check(!services.Hotkeys.IsSuspended, "cancel resumes the hotkeys");
        }
        finally
        {
            host.Close();
            ctx.DoEvents();
        }
    }

    private static FluentWindow HostWindow(UIElement content, double height) => new FluentWindow
    {
        Title = "Hotkey box test",
        Width = 900,
        Height = height + 80,
        Content = new ScrollViewer { Content = content, Padding = new Thickness(24, 0, 24, 24) },
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = 60,
        Top = 60,
    };
}

/// <summary>The first-run flyout: placement near the tray, its switch, snapshots in both themes.</summary>
internal sealed class WelcomeSelfTest : ISelfTest
{
    public string Name => "Settings.Welcome";

    public void Run(SelfTestContext ctx)
    {
        var services = ctx.Services;
        var ui = services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module replaced the settings fallback");
        bool autostart = services.Settings.General.StartWithWindows;
        try
        {
            ui!.ShowWelcome();
            ctx.DoEvents();
            var shown = ui.Welcome;
            ctx.Require(shown != null && shown.IsVisible, "ShowWelcome shows the flyout");
            var flyout = shown!;

            var bounds = WindowUtil.GetBoundsPhysical(flyout);
            var work = Monitors.Primary.WorkArea;
            ctx.Note("Flyout " + bounds + " in work area " + work + ".");
            ctx.Check(work.Contains(bounds), "the flyout is inside the primary work area");
            ctx.Check(work.Right - bounds.Right <= 64 && work.Bottom - bounds.Bottom <= 64, "the flyout sits at the bottom-right, near the tray");

            int defaults = services.Actions.Count(a => a.AllowHotkey && !string.IsNullOrEmpty(a.DefaultHotkey));
            int caps = Descendants<KeyCaps>(flyout).Count();
            ctx.Check(defaults > 0 && caps == defaults, "the flyout shows every default shortcut (" + caps + " of " + defaults + ")");

            flyout.AutostartSwitch.IsChecked = !autostart;
            ctx.DoEvents();
            ctx.Check(services.Settings.General.StartWithWindows == !autostart, "the Start with Windows switch changes the setting");
            flyout.AutostartSwitch.IsChecked = autostart;
            ctx.DoEvents();

            SettingsSelfTestSupport.ForEachTheme(ctx, theme => ctx.SaveSnapshot("settings-welcome-" + theme, flyout));
            flyout.Close();
            ctx.DoEvents();
            ctx.Check(ui.Welcome == null, "closing the flyout clears it");
        }
        finally
        {
            ui?.Welcome?.Close();
            services.Store.Update(s => s.General.StartWithWindows = autostart);
            ctx.DoEvents();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var inner in Descendants<T>(child)) yield return inner;
        }
    }
}

/// <summary>The IFileOpenDialog interop: configuration slots read back what was set, and the
/// dialog really opens (snapshot) and cancels promptly.</summary>
[SelfTestTimeout(60)]
internal sealed class FolderPickerSelfTest : ISelfTest
{
    public string Name => "Settings.FolderPicker";

    public void Run(SelfTestContext ctx)
    {
        ShellInterop.IFileOpenDialog? dialog = null;
        try
        {
            dialog = ShellInterop.CreateFileOpenDialog();
        }
        catch (Exception ex)
        {
            ctx.Note("FileOpenDialog could not be created (" + ex.Message + "); the classic picker is used.");
            ctx.Skip("The modern folder picker is not available here.");
        }
        try
        {
            FolderPicker.Configure(dialog!, ctx.WorkDir, "Self-test folder");
            ctx.Check(dialog!.GetOptions(out uint options) >= 0 && (options & ShellInterop.FOS_PICKFOLDERS) != 0,
                "the dialog is in folder mode (GetOptions returns FOS_PICKFOLDERS)");
            int hr = dialog.GetFolder(out var folder);
            ctx.Check(hr >= 0 && folder != null, "GetFolder returns the folder set before showing");
            if (hr >= 0 && folder != null)
            {
                string path = ShellInterop.GetFileSystemPath(folder);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(folder);
                ctx.Check(string.Equals(path.TrimEnd('\\'), ctx.WorkDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
                    "SetFolder and IShellItem.GetDisplayName round-trip the folder path");
            }
        }
        finally
        {
            if (dialog != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(dialog);
        }

        // Show it for real, snapshot it, and cancel it from a timer that runs inside the dialog's
        // modal loop. IFileDialog.Close only takes effect inside a dialog event callback (it returns
        // S_OK from a timer and does nothing), so the test posts WM_CLOSE to the dialog window,
        // which is what the Cancel button does. A background closer guards against a hang.
        IntPtr dialogWindow = IntPtr.Zero;
        var closeRequested = System.Diagnostics.Stopwatch.StartNew();
        bool posted = false;
        string? result = "not run";
        var total = System.Diagnostics.Stopwatch.StartNew();
        using (SettingsSelfTestSupport.CloseDialogsAfter(TimeSpan.FromSeconds(15)))
        {
            result = FolderPicker.PickModern(IntPtr.Zero, ctx.WorkDir, "Self-test folder", d =>
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                int ticks = 0;
                timer.Tick += (_, _) =>
                {
                    ticks++;
                    if (dialogWindow == IntPtr.Zero && d is IOleWindow ole && ole.GetWindow(out IntPtr hwnd) >= 0) dialogWindow = hwnd;
                    // Wait until the dialog is on screen and has painted (about a second), or give up after 5 s.
                    if ((dialogWindow == IntPtr.Zero || !SettingsSelfTestSupport.IsWindowVisible(dialogWindow) || ticks < 4) && ticks < 20) return;
                    timer.Stop();
                    if (dialogWindow == IntPtr.Zero) return;
                    try
                    {
                        ctx.SaveSnapshot("settings-folder-picker", ScreenCapturer.Capture(WindowFinder.GetBounds(dialogWindow)));
                    }
                    catch (Exception ex)
                    {
                        ctx.Note("Folder picker snapshot failed: " + ex.Message);
                    }
                    closeRequested.Restart();
                    posted = SettingsSelfTestSupport.PostClose(dialogWindow);
                };
                timer.Start();
            });
        }
        long closeMs = closeRequested.ElapsedMilliseconds;
        ctx.Note("Folder picker: shown and cancelled in " + total.ElapsedMilliseconds + " ms; closed " + closeMs + " ms after WM_CLOSE.");
        ctx.Check(dialogWindow != IntPtr.Zero, "the dialog exposes its window (IOleWindow.GetWindow)");
        ctx.Check(posted, "WM_CLOSE was posted to the dialog");
        ctx.Check(posted && closeMs < 3000, "the dialog closes promptly when cancelled (" + closeMs + " ms)");
        ctx.Check(total.ElapsedMilliseconds < 10000, "the dialog opened and closed well before the guard closer");
        ctx.Check(result == null, "a cancelled picker returns no folder");
    }
}

/// <summary>What users really see: the settings window and the welcome flyout captured from the
/// screen (frame, caption buttons, backdrop, transparency) over a solid backdrop, in both themes.
/// The runner renders in software, so rounded corners and acrylic are noted, not checked.</summary>
[SelfTestTimeout(120)]
internal sealed class SettingsScreenSelfTest : ISelfTest
{
    private static readonly System.Windows.Media.Color Backdrop = System.Windows.Media.Color.FromRgb(0x9A, 0xB4, 0xC8);

    public string Name => "Settings.Screen";

    public void Run(SelfTestContext ctx)
    {
        var ui = ctx.Services.SettingsUi as SettingsUi;
        ctx.Require(ui != null, "the settings module replaced the settings fallback");
        SettingsSelfTestSupport.ForEachTheme(ctx, theme =>
        {
            SettingsWindowOnScreen(ctx, ui!, theme);
            WelcomeOnScreen(ctx, ui!, theme);
        });
    }

    private static void SettingsWindowOnScreen(SelfTestContext ctx, SettingsUi ui, string theme)
    {
        var area = SelfTest.Foundation.TestWindows.CentredRect(1100, 780);
        var backdrop = SelfTest.Foundation.TestWindows.ShowSolid(ctx, area, Backdrop, topmost: false);
        try
        {
            ui.Show("Capture");
            var window = ui.Window!;
            var requested = new Core.Geometry.RectI(area.X + 30, area.Y + 30, 1040, 720);
            WindowUtil.SetBoundsPhysical(window, requested);
            ctx.DoEvents();
            var bounds = WindowUtil.GetBoundsPhysical(window);
            // A blank area of the window under the navigation list shows the window background
            // once WPF has presented its first frame.
            var probe = new Core.Geometry.RectI(bounds.X + 140, bounds.Bottom - 40, 1, 1);
            var background = ThemeManager.GetColor("WindowBackgroundBrush");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool painted = ctx.WaitUntil(() => SelfTest.Foundation.TestWindows.Near(ScreenCapturer.Capture(probe).GetPixel(0, 0), background, 10),
                TimeSpan.FromSeconds(5));
            ctx.Check(painted, theme + ": the settings window paints its background on screen");
            ctx.Note(theme + ": settings window " + bounds + ", first frame after " + sw.ElapsedMilliseconds + " ms.");
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            ctx.SaveSnapshot("settings-screen-" + theme, ScreenCapturer.Capture(bounds.Inflate(24, 24)));
        }
        finally
        {
            ui.Window?.Close();
            backdrop.Close();
            ctx.DoEvents();
        }
    }

    private static void WelcomeOnScreen(SelfTestContext ctx, SettingsUi ui, string theme)
    {
        Window? backdrop = null;
        try
        {
            ui.ShowWelcome();
            ctx.DoEvents();
            var flyout = ui.Welcome;
            ctx.Require(flyout != null, "the welcome flyout opens");
            var bounds = WindowUtil.GetBoundsPhysical(flyout!);
            var work = Monitors.Primary.WorkArea;
            var behind = bounds.Inflate(48, 48).Intersect(work);
            backdrop = SelfTest.Foundation.TestWindows.ShowSolid(ctx, behind, Backdrop, topmost: false);
            flyout!.Activate();
            ctx.DoEvents();
            // Inside the flyout, left of the buttons row: the flyout background (or its backdrop).
            var probe = new Core.Geometry.RectI(bounds.X + 24, bounds.Bottom - 30, 1, 1);
            bool painted = ctx.WaitUntil(() =>
            {
                uint px = ScreenCapturer.Capture(probe).GetPixel(0, 0);
                return !SelfTest.Foundation.TestWindows.Near(px, Backdrop, 6) && (px & 0xFFFFFF) != 0;
            }, TimeSpan.FromSeconds(5));
            ctx.Check(painted, theme + ": the welcome flyout is painted (not black, not see-through)");
            ctx.PumpFor(TimeSpan.FromMilliseconds(300));
            var shot = ScreenCapturer.Capture(bounds.Inflate(24, 24).Intersect(Monitors.Primary.Bounds));
            ctx.SaveSnapshot("settings-welcome-screen-" + theme, shot);
            ctx.Note(theme + ": welcome flyout " + bounds + ".");
        }
        finally
        {
            ui.Welcome?.Close();
            backdrop?.Close();
            ctx.DoEvents();
        }
    }
}
