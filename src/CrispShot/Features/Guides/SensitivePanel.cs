using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CrispShot.Core.Guides;
using CrispShot.Core.Settings;
using CrispShot.Features.Ocr;
using CrispShot.Features.Settings;
using CrispShot.Platform;
using CrispShot.Shell;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>
/// "Check for sensitive data" (flow 5): offline text recognition over every step on a background
/// thread, the matches by kind with a preview and a check box each, "Hide selected", and the
/// guide's always-hide list. It says plainly that detection is best effort.
/// </summary>
internal sealed class SensitivePanel : UserControl
{
    public const string BestEffortText = "Detection is best effort: it can miss text and find things that are not sensitive. Review every step yourself before you share the guide.";

    private readonly AppServices _services;
    private readonly GuideHost _host;
    private readonly TextBox _terms = new TextBox
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 76,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
    };
    private readonly TextBlock _globalTerms;
    private readonly StackPanel _results = new StackPanel();
    private readonly TextBlock _progressText;
    private readonly Border _progressFill;
    private readonly Grid _progress;
    private readonly CheckBox _replace = new CheckBox { Content = "Also replace this text in step titles and descriptions", IsChecked = true };
    private readonly Button _hide, _again;
    private List<SensitiveFinding> _findings = new List<SensitiveFinding>();
    private CancellationTokenSource? _cancel;
    private int _run;

    public SensitivePanel(AppServices services, GuideHost host)
    {
        _services = services;
        _host = host;
        var root = new Grid { Margin = new Thickness(16, 12, 16, 12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = root;

        var head = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = Ui.Text("Check for sensitive data", "SubtitleTextStyle");
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        var close = Ui.Button("Back to the step", Glyphs.Back, "SubtleButtonStyle");
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        Grid.SetColumn(close, 1);
        head.Children.Add(close);
        root.Children.Add(head);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        var body = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        scroll.Content = body;

        var info = new InfoBar
        {
            Severity = InfoBarSeverity.Warning,
            Title = "Review before you share",
            Message = BestEffortText,
            IsOpen = true,
            IsClosable = false,
            Margin = new Thickness(0, 0, 0, 12),
        };
        body.Children.Add(info);
        body.Children.Add(Ui.Text("Finds email addresses, phone numbers, long numbers (6 digits or more, not dates or times) and the words you always hide. Text is recognised on this PC; nothing leaves it.", "BodySecondaryTextStyle"));
        ((TextBlock)body.Children[body.Children.Count - 1]).TextWrapping = TextWrapping.Wrap;

        _progress = new Grid { Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
        _progress.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _progress.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _progressText = Ui.Text("", "BodyTextStyle");
        _progress.Children.Add(_progressText);
        var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 8, 0, 0) };
        track.SetResourceReference(Border.BackgroundProperty, "StrongStrokeBrush");
        _progressFill = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, CornerRadius = new CornerRadius(2) };
        _progressFill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        track.Child = _progressFill;
        Grid.SetRow(track, 1);
        _progress.Children.Add(track);
        body.Children.Add(_progress);

        _results.Margin = new Thickness(0, 16, 0, 0);
        AutomationProperties.SetName(_results, "Matches");
        body.Children.Add(_results);

        var termsLabel = Ui.Text("Always hide in this guide", "BodyStrongTextStyle");
        termsLabel.Margin = new Thickness(0, 20, 0, 4);
        body.Children.Add(termsLabel);
        var termsHelp = Ui.Text("Words or numbers to find in every step, one per line, for example a customer name.", "CaptionSecondaryTextStyle");
        termsHelp.TextWrapping = TextWrapping.Wrap;
        termsHelp.Margin = new Thickness(0, 0, 0, 6);
        body.Children.Add(termsHelp);
        AutomationProperties.SetName(_terms, "Always hide in this guide");
        _terms.LostKeyboardFocus += (_, _) => _services.Guard("Saving the always-hide list", CommitTerms);
        body.Children.Add(_terms);
        var global = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        _globalTerms = Ui.Text("", "CaptionSecondaryTextStyle");
        _globalTerms.VerticalAlignment = VerticalAlignment.Center;
        global.Children.Add(_globalTerms);
        var edit = new Button { Content = "Edit in Settings", Margin = new Thickness(8, 0, 0, 0) };
        edit.SetResourceReference(StyleProperty, "LinkButtonStyle");
        edit.Click += (_, _) => _services.Guard("Opening the settings", () => _services.SettingsUi.Show("Guides"));
        global.Children.Add(edit);
        body.Children.Add(global);

        var foot = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foot.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _replace.Margin = new Thickness(0, 0, 0, 12);
        AutomationProperties.SetName(_replace, "Also replace this text in step titles and descriptions");
        Grid.SetColumnSpan(_replace, 3);
        foot.Children.Add(_replace);
        _again = Ui.Button("Check again", Glyphs.Refresh);
        _again.Margin = new Thickness(8, 0, 0, 0);
        _again.Click += (_, _) => _services.Guard("Checking for sensitive data", Run);
        Grid.SetColumn(_again, 1);
        Grid.SetRow(_again, 1);
        foot.Children.Add(_again);
        _hide = Ui.Button("Hide selected", Glyphs.Hide, "AccentButtonStyle");
        _hide.Margin = new Thickness(8, 0, 0, 0);
        _hide.IsEnabled = false;
        _hide.Click += (_, _) => _services.Guard("Hiding sensitive data", () => HideSelected());
        Grid.SetColumn(_hide, 2);
        Grid.SetRow(_hide, 1);
        foot.Children.Add(_hide);
        root.Children.Add(foot);
        Grid.SetRow(foot, 2);
    }

    public event EventHandler? CloseRequested;

    /// <summary>A check finished (the guide now counts as checked).</summary>
    public event EventHandler? Checked;

    /// <summary>Redactions were added (the selected step may need showing again).</summary>
    public event EventHandler? Hidden;

    internal IReadOnlyList<SensitiveFinding> Findings => _findings;
    internal bool IsRunning => _cancel != null;
    internal Button HideButton => _hide;
    internal CheckBox ReplaceText => _replace;
    internal TextBox Terms => _terms;
    internal string? Error { get; private set; }

    /// <summary>Shows the guide's always-hide list and the number of global terms.</summary>
    public void Open()
    {
        var doc = _host.Current;
        _terms.Text = doc == null ? "" : string.Join(Environment.NewLine, doc.Guide.AlwaysHide);
        int global = _services.Settings.Guides.AlwaysHideTerms().Count;
        _globalTerms.Text = global == 0 ? "No words are hidden in every guide." : global + (global == 1 ? " word is" : " words are") + " also hidden in every guide.";
    }

    public void Reset()
    {
        _cancel?.Cancel();
        _cancel = null;
        _findings = new List<SensitiveFinding>();
        _results.Children.Clear();
        _progress.Visibility = Visibility.Collapsed;
        _hide.IsEnabled = false;
        Error = null;
    }

    private void CommitTerms()
    {
        var doc = _host.Current;
        if (doc == null) return;
        var terms = GuideSettings.SplitTerms(_terms.Text).ToList();
        if (terms.SequenceEqual(doc.Guide.AlwaysHide)) return;
        doc.Stack.Execute(new EditGuideCommand(g => g.AlwaysHide = new List<string>(terms), "Edit always-hide list"));
    }

    /// <summary>Runs the check (again).</summary>
    public async void Run()
    {
        if (_host.Current == null) return;
        CommitTerms();
        _cancel?.Cancel();
        var cancel = new CancellationTokenSource();
        _cancel = cancel;
        int run = ++_run;
        Error = null;
        _results.Children.Clear();
        _hide.IsEnabled = false;
        _again.IsEnabled = false;
        _progress.Visibility = Visibility.Visible;
        ShowProgress(0, 1);
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (run == _run) ShowProgress(p.Done, p.Total);
        });
        try
        {
            var found = await _host.FindSensitiveAsync(progress, cancel.Token);
            if (run != _run) return;
            _findings = found;
            ShowResults();
            Checked?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (run != _run) return;
            Error = ex is OcrException ocr ? ocr.Message : "Text recognition failed. Try again, or check the steps yourself.";
            Log.Warn("Sensitive data check failed (" + ex.GetType().Name + ").");
            _results.Children.Clear();
            _results.Children.Add(new InfoBar { Severity = InfoBarSeverity.Error, Title = "The check could not run", Message = Error, IsOpen = true, IsClosable = false });
        }
        finally
        {
            if (run == _run)
            {
                _cancel = null;
                _progress.Visibility = Visibility.Collapsed;
                _again.IsEnabled = true;
            }
        }
    }

    private void ShowProgress(int done, int total)
    {
        _progressText.Text = total == 0 ? "Checking..." : "Checking step " + Math.Min(done + 1, total) + " of " + total + "...";
        double width = _progress.ActualWidth > 0 ? _progress.ActualWidth : 300;
        _progressFill.Width = total == 0 ? 0 : width * done / total;
    }

    private static string KindTitle(SensitiveKind kind) => kind switch
    {
        SensitiveKind.Email => "Email addresses",
        SensitiveKind.Phone => "Phone numbers",
        SensitiveKind.LongNumber => "Long numbers",
        _ => "Words you always hide",
    };

    private void ShowResults()
    {
        _results.Children.Clear();
        if (_findings.Count == 0)
        {
            var none = Ui.Text("Nothing was found. That does not prove the guide is clean: look through the steps before you share it.", "BodyTextStyle");
            none.TextWrapping = TextWrapping.Wrap;
            _results.Children.Add(none);
            _hide.IsEnabled = false;
            return;
        }
        var summary = Ui.Text(_findings.Count + (_findings.Count == 1 ? " match" : " matches") + " in " + _findings.Select(f => f.StepId).Distinct().Count() + " of the steps. Clear the ones to keep.", "BodyTextStyle");
        summary.TextWrapping = TextWrapping.Wrap;
        summary.Margin = new Thickness(0, 0, 0, 8);
        _results.Children.Add(summary);
        foreach (var group in _findings.GroupBy(f => f.Match.Kind).OrderBy(g => g.Key))
        {
            var header = Ui.Text(KindTitle(group.Key) + " (" + group.Count() + ")", "BodyStrongTextStyle");
            header.Margin = new Thickness(0, 12, 0, 4);
            _results.Children.Add(header);
            foreach (var finding in group) _results.Children.Add(Row(finding));
        }
        _hide.IsEnabled = true;
    }

    private FrameworkElement Row(SensitiveFinding finding)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var value = Ui.Text(finding.Match.Text, "BodyTextStyle");
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(value);
        text.Children.Add(Ui.Text("Step " + finding.StepNumber, "CaptionSecondaryTextStyle"));
        grid.Children.Add(text);
        if (finding.Preview != null)
        {
            var image = new Image { Source = finding.Preview, Stretch = Stretch.None };
            var frame = new Border { Child = image, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            frame.SetResourceReference(Border.BorderBrushProperty, "StrokeBrush");
            Grid.SetColumn(frame, 1);
            grid.Children.Add(frame);
        }
        var box = new CheckBox { Content = grid, IsChecked = finding.Selected, Margin = new Thickness(0, 4, 0, 4), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, KindTitle(finding.Match.Kind) + ", step " + finding.StepNumber);
        box.Checked += (_, _) => finding.Selected = true;
        box.Unchecked += (_, _) => finding.Selected = false;
        return box;
    }

    /// <summary>Adds solid redactions on the selected matches (and replaces their text when chosen).</summary>
    internal int HideSelected()
    {
        CommitTerms();
        int added = _host.HideSelected(_findings, _replace.IsChecked == true);
        _findings = _findings.Where(f => !f.Selected).ToList();
        ShowResults();
        var done = Ui.Text(added == 0 ? "Nothing was selected." : "Hidden with solid boxes. They stay editable until you save the guide; saving makes them permanent.", "BodySecondaryTextStyle");
        done.TextWrapping = TextWrapping.Wrap;
        done.Margin = new Thickness(0, 0, 0, 8);
        _results.Children.Insert(0, done);
        Hidden?.Invoke(this, EventArgs.Empty);
        return added;
    }
}
