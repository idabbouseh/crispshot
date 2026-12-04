using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Settings;

/// <summary>Version, build, the offline promise, and where settings and logs live. No web links.</summary>
internal sealed class AboutPage : SettingsPage
{
    public const string OfflineLine = "Works fully offline. No network access by design.";

    private readonly AppServices _services;

    public AboutPage(AppServices services) : base(PageCatalog.AboutKey, "About", PageCatalog.AboutGlyph) => _services = services;

    protected override FrameworkElement Build()
    {
        var panel = new StackPanel();

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Image { Source = LargeAppIcon(), Width = 64, Height = 64, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        header.Children.Add(icon);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Ui.Text(AppInfo.Name, "SubtitleTextStyle"));
        string? edition = PackageInfo.Edition.EditionLabel;
        names.Children.Add(Ui.Text("Version " + AppInfo.Version + (edition != null ? " \u00B7 " + edition : ""), "BodySecondaryTextStyle"));
        names.Children.Add(Ui.Text("Screenshots, annotations and screen recordings for Windows.", "CaptionSecondaryTextStyle"));
        Grid.SetColumn(names, 1);
        header.Children.Add(names);
        var headerCard = Ui.Card(header);
        headerCard.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(headerCard);

        var offline = Ui.Card(Ui.Row(OfflineLine,
            "No uploads, no update checks and no telemetry. Captures stay on this computer.", null, Glyphs.Lock));
        offline.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(offline);

        AddInfo(panel, "Build", BuildText(), Glyphs.Document);

        var showSettings = Ui.Button("Show file", Glyphs.FolderOpen);
        showSettings.Click += (_, _) => _services.Guard("Showing the settings file", () => Paths.RevealInExplorer(_services.Store.FilePath));
        var settingsFile = Ui.Card(Ui.Row(Paths.IsPortable ? "Settings file (portable mode)" : "Settings file", _services.Store.FilePath, showSettings, Glyphs.Settings));
        settingsFile.Margin = Ui.CardGap;
        panel.Children.Add(settingsFile);

        var openLogs = Ui.Button("Open log folder", Glyphs.FolderOpen);
        openLogs.Click += (_, _) => _services.Guard("Opening the log folder", () => Paths.RevealInExplorer(Paths.LogDir));
        var logs = Ui.Card(Ui.Row("Logs", Paths.LogDir, openLogs, Glyphs.Page));
        logs.Margin = Ui.CardGap;
        panel.Children.Add(logs);
        return panel;
    }

    private static void AddInfo(Panel panel, string title, string value, string glyph)
    {
        var card = Ui.Card(Ui.Row(title, value, null, glyph));
        card.Margin = Ui.CardGap;
        panel.Children.Add(card);
    }

    /// <summary>The commit the exe was built from (when the SDK stamped one) and the runtime.</summary>
    private static string BuildText()
    {
        string? info = typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        int plus = info?.IndexOf('+') ?? -1;
        string commit = plus > 0 ? info!.Substring(plus + 1) : "";
        if (commit.Length > 12) commit = commit.Substring(0, 12);
        string runtime = ".NET Framework " + Environment.Version + ", " + (Environment.Is64BitProcess ? "64-bit" : "32-bit");
        return commit.Length > 0 ? "Commit " + commit + " · " + runtime : runtime;
    }

    private static ImageSource? LargeAppIcon()
    {
        try
        {
            var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute),
                BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not load the app icon for the About page.", ex);
            return null;
        }
    }
}
