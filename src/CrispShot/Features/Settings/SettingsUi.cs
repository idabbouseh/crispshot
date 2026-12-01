using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Settings;

/// <summary>Replaces the shell's settings fallback: one settings window at a time, and the
/// first-run welcome flyout.</summary>
internal sealed class SettingsUi : ISettingsUi
{
    private readonly AppServices _services;

    public SettingsUi(AppServices services) => _services = services;

    /// <summary>The open settings window, if any.</summary>
    public SettingsWindow? Window { get; private set; }

    public WelcomeFlyout? Welcome { get; private set; }

    public void Show(string? page = null)
    {
        if (Window == null)
        {
            var window = new SettingsWindow(_services, page);
            window.Closed += (_, _) =>
            {
                if (Window == window) Window = null;
                Log.Info("Settings window closed.");
            };
            Window = window;
            window.Show();
            Log.Info("Settings window opened" + (page != null ? " on " + page : "") + ".");
        }
        else if (page != null)
        {
            Window.SelectPage(page);
        }
        Window.BringToFront();
    }

    public void ShowWelcome()
    {
        Welcome?.Close();
        var flyout = new WelcomeFlyout(_services, () => Show());
        flyout.Closed += (_, _) =>
        {
            if (Welcome == flyout) Welcome = null;
        };
        Welcome = flyout;
        flyout.ShowNearTray();
    }
}
