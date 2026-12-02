using System;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CrispShot.Core.Guides;
using CrispShot.Features.Settings;
using CrispShot.Themes;

namespace CrispShot.Features.Guides;

/// <summary>A short question with up to three answers (0 = primary, 1 = secondary, 2 = cancel).</summary>
internal sealed class GuideQuestion : FluentWindow
{
    private int _answer = 2;

    private GuideQuestion(string title, string message, string primary, string? secondary)
    {
        Title = title;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(24, 4, 24, 24) };
        var text = Ui.Text(message, "BodyTextStyle");
        text.TextWrapping = TextWrapping.Wrap;
        root.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        var first = Ui.Button(primary, null, "AccentButtonStyle");
        first.IsDefault = true;
        first.Click += (_, _) => Answer(0);
        buttons.Children.Add(first);
        if (secondary != null)
        {
            var second = Ui.Button(secondary);
            second.Click += (_, _) => Answer(1);
            buttons.Children.Add(second);
        }
        var cancel = Ui.Button("Cancel");
        cancel.IsCancel = true;
        buttons.Children.Add(cancel);
        foreach (Button b in buttons.Children)
        {
            b.MinWidth = 96;
            b.Margin = new Thickness(8, 0, 0, 0);
        }
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => first.Focus();
    }

    private void Answer(int answer)
    {
        _answer = answer;
        Close();
    }

    public static int Ask(Window? owner, string title, string message, string primary, string? secondary)
    {
        var q = new GuideQuestion(title, message, primary, secondary);
        if (owner != null && owner.IsVisible) q.Owner = owner;
        else q.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        q.ShowDialog();
        return q._answer;
    }
}

/// <summary>
/// A one-line text box that shows the <c>**bold**</c> runs of a step title as bold and keeps them
/// when edited (Ctrl+B toggles bold). <see cref="Markup"/> is the stored text.
/// </summary>
internal sealed class RunsTextBox : RichTextBox
{
    private bool _setting;

    public RunsTextBox()
    {
        AcceptsReturn = false;
        AcceptsTab = false;
        IsDocumentEnabled = false;
        MinHeight = 32;
        Padding = new Thickness(6, 5, 6, 5);
        BorderThickness = new Thickness(1);
        VerticalContentAlignment = VerticalAlignment.Center;
        SetResourceReference(BackgroundProperty, "ControlFillBrush");
        SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        SetResourceReference(BorderBrushProperty, "ControlStrokeBrush");
        SetResourceReference(CaretBrushProperty, "TextPrimaryBrush");
        SetResourceReference(SelectionBrushProperty, "AccentBrush");
        FontSize = 14;
        Document = new FlowDocument { PagePadding = new Thickness(0) };
        GotKeyboardFocus += (_, _) => FocusLook(true);
        LostKeyboardFocus += (_, _) => FocusLook(false);
        DataObject.AddPastingHandler(this, OnPasting);
        TextChanged += (_, _) =>
        {
            if (!_setting) MarkupChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>The user changed the text.</summary>
    public event EventHandler? MarkupChanged;

    public string Markup
    {
        get => Read();
        set
        {
            if (value == Markup) return;
            _setting = true;
            try
            {
                var p = new Paragraph { Margin = new Thickness(0) };
                foreach (var run in StepText.Runs(value))
                {
                    var r = new Run(run.Text);
                    if (run.Bold) r.FontWeight = FontWeights.Bold;
                    p.Inlines.Add(r);
                }
                Document = new FlowDocument(p) { PagePadding = new Thickness(0) };
            }
            finally
            {
                _setting = false;
            }
        }
    }

    private string Read()
    {
        var sb = new StringBuilder();
        bool bold = false;
        foreach (var block in Document.Blocks)
        {
            if (block is not Paragraph p) continue;
            foreach (var inline in p.Inlines) Append(inline, sb, ref bold);
        }
        if (bold) sb.Append(StepText.BoldMarker);
        return sb.ToString().Replace("\r", "").Replace("\n", " ");
    }

    private static void Append(Inline inline, StringBuilder sb, ref bool bold)
    {
        if (inline is Span span)
        {
            foreach (var child in span.Inlines) Append(child, sb, ref bold);
            return;
        }
        if (inline is not Run run || run.Text.Length == 0) return;
        bool isBold = run.FontWeight.ToOpenTypeWeight() >= FontWeights.SemiBold.ToOpenTypeWeight();
        if (isBold != bold)
        {
            sb.Append(StepText.BoldMarker);
            bold = isBold;
        }
        sb.Append(run.Text);
    }

    private static void OnPasting(object sender, DataObjectPastingEventArgs e)
    {
        // Only the text: formatting from other apps would not survive the guide's markup.
        if (e.SourceDataObject.GetData(DataFormats.UnicodeText) is string text)
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text.Replace("\r", " ").Replace("\n", " "));
            e.DataObject = data;
        }
        else e.CancelCommand();
    }

    private void FocusLook(bool focused)
    {
        SetResourceReference(BorderBrushProperty, focused ? "AccentBrush" : "ControlStrokeBrush");
        SetResourceReference(BackgroundProperty, focused ? "ControlFillInputActiveBrush" : "ControlFillBrush");
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            // One line: Enter moves on like Tab.
            MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    public static RunsTextBox Create(string name)
    {
        var box = new RunsTextBox();
        AutomationProperties.SetName(box, name);
        AutomationProperties.SetHelpText(box, "Ctrl+B makes the selected words bold.");
        return box;
    }
}

/// <summary>Builds a text block that shows <c>**bold**</c> runs as bold.</summary>
internal static class RunsText
{
    public static TextBlock Block(string? markup, string style)
    {
        var t = Ui.Text("", style);
        Fill(t, markup);
        return t;
    }

    public static void Fill(TextBlock t, string? markup)
    {
        t.Inlines.Clear();
        foreach (var run in StepText.Runs(markup))
        {
            var r = new Run(run.Text);
            if (run.Bold) r.FontWeight = FontWeights.SemiBold;
            t.Inlines.Add(r);
        }
    }
}
