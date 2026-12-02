using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CrispShot.Core.Guides;

/// <summary>A piece of a title or description: plain or bold.</summary>
public readonly struct TextRun : IEquatable<TextRun>
{
    public TextRun(string text, bool bold)
    {
        Text = text ?? "";
        Bold = bold;
    }

    public string Text { get; }
    public bool Bold { get; }

    public bool Equals(TextRun other) => Text == other.Text && Bold == other.Bold;
    public override bool Equals(object? obj) => obj is TextRun other && Equals(other);
    public override int GetHashCode() => Text.GetHashCode() ^ (Bold ? 1 : 0);
    public override string ToString() => Bold ? "**" + Text + "**" : Text;
}

/// <summary>Auto-written step titles (GUIDE-BUILDER section 4) and the <c>**bold**</c> convention.</summary>
public static class StepText
{
    public const int MaxNameLength = 80;
    public const string BoldMarker = "**";

    /// <summary>The title for a captured step. <paramref name="target"/> is null (or has no
    /// action) for a shortcut capture without a click, which gives "Step N".</summary>
    public static string Describe(ClickTarget? target, int stepNumber)
    {
        if (target == null || target.Action == ClickAction.None)
            return "Step " + stepNumber.ToString(CultureInfo.InvariantCulture);
        string name = CleanName(target.Name);
        string? verb = target.Action switch
        {
            ClickAction.RightClick => "Right-click",
            ClickAction.DoubleClick => "Double-click",
            _ => null,
        };
        if (name.Length == 0) return (verb ?? "Click") + " the marked spot.";
        string b = BoldMarker + name + BoldMarker;
        return target.Kind switch
        {
            TargetKind.Link => (verb ?? "Click") + " the " + b + " link.",
            TargetKind.Field => (verb ?? "Click") + " the " + b + " field.",
            TargetKind.CheckBox => (verb ?? "Select") + " the " + b + " check box.",
            TargetKind.RadioButton or TargetKind.ListItem or TargetKind.TreeItem => (verb ?? "Select") + " " + b + ".",
            TargetKind.List => (verb ?? "Open") + " the " + b + " list.",
            TargetKind.MenuItem => (verb ?? "Choose") + " " + b + ".",
            TargetKind.Tab => (verb ?? "Go to") + " the " + b + " tab.",
            _ => (verb ?? "Click") + " " + b + ".",
        };
    }

    /// <summary>Trims, collapses white space, drops a trailing colon, removes bold markers (so a
    /// name cannot break the convention) and caps the length at <see cref="MaxNameLength"/>.</summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return "";
        var sb = new StringBuilder(name!.Length);
        bool space = false;
        foreach (char c in name)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (space) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        string s = sb.ToString();
        while (s.IndexOf(BoldMarker, StringComparison.Ordinal) >= 0) s = s.Replace(BoldMarker, "");
        s = s.Trim();
        while (s.EndsWith(":", StringComparison.Ordinal) || s.EndsWith("\uFF1A", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1).TrimEnd();
        if (s.Length > MaxNameLength)
        {
            int cut = MaxNameLength;
            if (char.IsHighSurrogate(s[cut - 1])) cut--;
            s = s.Substring(0, cut).TrimEnd();
        }
        return s;
    }

    /// <summary>Splits text into plain and bold runs. A <c>**</c> without a partner is kept as
    /// literal text. Empty runs are dropped; adjacent runs always differ in weight.</summary>
    public static IReadOnlyList<TextRun> Runs(string? text)
    {
        var runs = new List<TextRun>();
        if (string.IsNullOrEmpty(text)) return runs;
        string s = text!;
        int pos = 0;
        var plain = new StringBuilder();
        while (pos < s.Length)
        {
            int open = s.IndexOf(BoldMarker, pos, StringComparison.Ordinal);
            int close = open < 0 ? -1 : s.IndexOf(BoldMarker, open + 2, StringComparison.Ordinal);
            if (open < 0 || close < 0)
            {
                plain.Append(s, pos, s.Length - pos);
                break;
            }
            plain.Append(s, pos, open - pos);
            string bold = s.Substring(open + 2, close - open - 2);
            if (bold.Length > 0)
            {
                Add(runs, plain.ToString(), false);
                plain.Clear();
                Add(runs, bold, true);
            }
            pos = close + 2;
        }
        Add(runs, plain.ToString(), false);
        return runs;
    }

    /// <summary>The text without bold markers (for alt text, summary tables and plain exports).</summary>
    public static string Plain(string? text)
    {
        var sb = new StringBuilder();
        foreach (var r in Runs(text)) sb.Append(r.Text);
        return sb.ToString();
    }

    private static void Add(List<TextRun> runs, string text, bool bold)
    {
        if (text.Length == 0) return;
        if (runs.Count > 0 && runs[runs.Count - 1].Bold == bold)
        {
            runs[runs.Count - 1] = new TextRun(runs[runs.Count - 1].Text + text, bold);
            return;
        }
        runs.Add(new TextRun(text, bold));
    }
}
