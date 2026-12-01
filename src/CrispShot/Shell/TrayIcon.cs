using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using CrispShot.Core.Hotkeys;
using CrispShot.Native;
using CrispShot.Platform;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace CrispShot.Shell;

/// <summary>
/// The notification-area icon. Left-click runs the configured action (or stops a recording);
/// right-click opens a WPF ContextMenu built from <see cref="AppServices.Actions"/>, which the
/// design system styles. Dispose on exit or a ghost icon stays in the tray.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private static readonly string[] GroupOrder = { ActionGroups.Capture, ActionGroups.Tools, ActionGroups.App };
    private const int MenuCloseDelayMs = 150;

    private readonly AppServices _services;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly HwndSource _helper;
    private readonly Drawing.Icon _normalIcon;
    private Drawing.Icon? _recordingIcon;
    private Action? _stopRecording;
    private Action? _balloonClick;
    private ContextMenu? _openMenu;
    private bool _disposed;

    internal TrayIcon(AppServices services)
    {
        _services = services;
        // Hidden, never-shown popup window owned by us. Making it foreground before opening the
        // menu is what lets the menu close on a click outside it.
        _helper = new HwndSource(new HwndSourceParameters(AppInfo.Name + ".TrayHelper")
        {
            WindowStyle = NativeConstants.WS_POPUP,
            ExtendedWindowStyle = NativeConstants.WS_EX_TOOLWINDOW,
            Width = 0,
            Height = 0,
        });
        IconSize = WinForms.SystemInformation.SmallIconSize.Width;
        _normalIcon = LoadAppIcon(IconSize);
        _notifyIcon = new WinForms.NotifyIcon { Icon = _normalIcon, Text = AppInfo.Name, Visible = false };
        _notifyIcon.MouseClick += OnMouseClick;
        _notifyIcon.BalloonTipClicked += (_, _) => RunBalloonClick();
    }

    /// <summary>Pixel size of the tray icon frame in use.</summary>
    public int IconSize { get; }

    public bool IsRecording { get; private set; }

    public void Show() => _notifyIcon.Visible = true;

    /// <summary>Shows the recording state: a red dot on the icon, and a left-click calls
    /// <paramref name="onClick"/> (typically "stop recording"). Pass false to restore.</summary>
    public void SetRecording(bool recording, Action? onClick)
    {
        if (_disposed) return;
        if (recording)
        {
            _recordingIcon ??= CreateRecordingIcon(_normalIcon, IconSize);
            _notifyIcon.Icon = _recordingIcon;
            _notifyIcon.Text = TrimTip(AppInfo.Name + ": recording. Click to stop.");
            _stopRecording = onClick;
            IsRecording = true;
        }
        else
        {
            _notifyIcon.Icon = _normalIcon;
            _notifyIcon.Text = AppInfo.Name;
            _stopRecording = null;
            IsRecording = false;
        }
    }

    /// <summary>A Windows notification from the tray icon (the toast fallback).</summary>
    public void ShowBalloon(string title, string text, ToastKind kind, Action? onClick)
    {
        if (_disposed) return;
        _balloonClick = onClick;
        var icon = kind switch
        {
            ToastKind.Error => WinForms.ToolTipIcon.Error,
            ToastKind.Warning => WinForms.ToolTipIcon.Warning,
            _ => WinForms.ToolTipIcon.Info,
        };
        _notifyIcon.ShowBalloonTip(5000, title, string.IsNullOrEmpty(text) ? " " : text, icon);
    }

    /// <summary>Builds the tray menu from the current actions and hotkeys. Public so the
    /// self-test can snapshot it.</summary>
    public ContextMenu CreateMenu()
    {
        var menu = new ContextMenu();
        // "Open CrispShot" leads the menu, like the main entry of other tray apps.
        var open = _services.FindAction(ActionIds.OpenMainWindow);
        if (open != null && open.ShowInTray) AddItem(menu, open);
        var groups = _services.Actions.Where(a => a.ShowInTray && a.Id != ActionIds.OpenMainWindow)
            .GroupBy(a => a.Group)
            .OrderBy(g => Array.IndexOf(GroupOrder, g.Key) is int i && i >= 0 ? i : GroupOrder.Length);
        foreach (var group in groups)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            foreach (var action in group.OrderBy(a => a.Order)) AddItem(menu, action);
        }
        return menu;
    }

    private void AddItem(ContextMenu menu, AppAction action)
    {
        var item = new MenuItem { Header = action.CurrentTitle, Icon = action.Glyph, Tag = action.Id };
        if (_services.GetHotkeyStatus(action.Id) == HotkeyStatus.Registered)
            item.InputGestureText = _services.Hotkeys.GetGesture(action.Id)?.ToDisplayString() ?? "";
        string id = action.Id;
        item.Click += (_, _) => RunAfterMenuClosed(id);
        menu.Items.Add(item);
    }

    /// <summary>Opens the tray menu at the pointer.</summary>
    public void OpenMenu()
    {
        if (_disposed) return;
        if (_openMenu != null) _openMenu.IsOpen = false;
        var menu = CreateMenu();
        menu.Placement = PlacementMode.MousePoint;
        menu.Closed += (_, _) =>
        {
            if (_openMenu == menu) _openMenu = null;
            // Per KB135788: lets the menu close properly the next time focus moves.
            User32.PostMessage(_helper.Handle, NativeConstants.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        };
        if (!User32.SetForegroundWindow(_helper.Handle))
            Log.Warn("SetForegroundWindow for the tray menu failed.");
        _openMenu = menu;
        menu.IsOpen = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_openMenu != null) _openMenu.IsOpen = false;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _normalIcon.Dispose();
        DestroyRecordingIcon();
        _helper.Dispose();
    }

    private void OnMouseClick(object? sender, WinForms.MouseEventArgs e)
    {
        if (e.Button == WinForms.MouseButtons.Right)
        {
            _services.Guard("Opening the tray menu", OpenMenu);
            return;
        }
        if (e.Button != WinForms.MouseButtons.Left) return;
        var stop = _stopRecording;
        if (stop != null)
        {
            _services.Guard("Stopping the recording", stop);
            return;
        }
        _services.Execute(BuiltInActions.ForTrayClick(_services.Settings.General.TrayLeftClick));
    }

    // Wait until the menu has faded out, or it would be in the frozen screenshot.
    private async void RunAfterMenuClosed(string actionId)
    {
        try
        {
            await Task.Delay(MenuCloseDelayMs);
            _services.Execute(actionId);
        }
        catch (Exception ex)
        {
            ErrorGuard.Report("A tray menu action", ex);
        }
    }

    private void RunBalloonClick()
    {
        var click = _balloonClick;
        _balloonClick = null;
        if (click != null) _services.Guard("Opening the notification", click);
    }

    private static string TrimTip(string text) => text.Length <= 63 ? text : text.Substring(0, 63);

    /// <summary>The app icon frame closest to <paramref name="size"/> from the embedded .ico.</summary>
    public static Drawing.Icon LoadAppIcon(int size)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri("pack://application:,,,/" + typeof(TrayIcon).Assembly.GetName().Name + ";component/Assets/app.ico"));
            if (info != null)
            {
                using var stream = info.Stream;
                return new Drawing.Icon(stream, size, size);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the embedded icon; using the exe icon.", ex);
        }
        return Drawing.Icon.ExtractAssociatedIcon(Paths.ExePath) ?? Drawing.SystemIcons.Application;
    }

    private Drawing.Icon CreateRecordingIcon(Drawing.Icon baseIcon, int size)
    {
        using var bitmap = new Drawing.Bitmap(size, size, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Drawing.Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.DrawIcon(baseIcon, new Drawing.Rectangle(0, 0, size, size));
            float d = size * 0.55f;
            var dot = new Drawing.RectangleF(size - d, size - d, d - 0.5f, d - 0.5f);
            using var ring = new Drawing.SolidBrush(Drawing.Color.White);
            using var red = new Drawing.SolidBrush(Drawing.Color.FromArgb(0xE5, 0x48, 0x4D));
            g.FillEllipse(ring, dot);
            float inset = Math.Max(1f, size / 16f);
            g.FillEllipse(red, dot.X + inset, dot.Y + inset, dot.Width - 2 * inset, dot.Height - 2 * inset);
        }
        IntPtr hicon = bitmap.GetHicon();
        // Clone so the managed Icon owns its handle; the GetHicon handle is destroyed right away.
        try
        {
            using var temp = Drawing.Icon.FromHandle(hicon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            User32.DestroyIcon(hicon);
        }
    }

    private void DestroyRecordingIcon()
    {
        _recordingIcon?.Dispose();
        _recordingIcon = null;
    }
}
