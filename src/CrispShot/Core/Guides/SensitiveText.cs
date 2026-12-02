using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using CrispShot.Core.Geometry;
using CrispShot.Core.Ocr;

namespace CrispShot.Core.Guides;

public enum SensitiveKind { Email, Phone, LongNumber, Term }

/// <summary>One finding: the matched text and the OCR word boxes (image pixels, rounded
/// outwards) that cover it.</summary>
public sealed class SensitiveMatch
{
    public SensitiveMatch(SensitiveKind kind, string text, IReadOnlyList<RectI> boxes)
    {
        Kind = kind;
        Text = text;
        Boxes = boxes;
    }

    public SensitiveKind Kind { get; }
    public string Text { get; }
    public IReadOnlyList<RectI> Boxes { get; }

    /// <summary>The union of <see cref="Boxes"/>.</summary>
    public RectI Bounds
    {
        get
        {
            var r = RectI.Empty;
            foreach (var b in Boxes) r = r.IsEmpty ? b : r.Union(b);
            return r;
        }
    }
}

/// <summary>Best-effort detection of sensitive text in OCR results (GUIDE-BUILDER flow 5):
/// email addresses, phone numbers, long numbers (6 or more digits that are not a date or a
/// time) and always-hide terms. Pure; the user reviews every match.</summary>
public static class SensitiveText
{
    public const string DefaultReplacement = "[hidden]";

    private static readonly Regex Email = new Regex(
        @"[A-Za-z0-9](?:[A-Za-z0-9._%+\-]*[A-Za-z0-9_%+\-])?@[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?)*\.[A-Za-z]{2,}",
        RegexOptions.CultureInvariant);

    // Dates (2024-01-15, 15/01/2024, 15.1.24) and times (9:30, 09:30:15, 9:30pm).
    private static readonly Regex DateOrTime = new Regex(
        @"^(?:\d{1,4}[./\-]\d{1,2}[./\-]\d{1,4}|\d{1,2}:\d{2}(?::\d{2})?(?:[.,]\d+)?(?:[aApP][mM])?|\d{1,2}[./\-]\d{1,2})$",
        RegexOptions.CultureInvariant);

    // A word made only of number characters: digits and phone or number separators.
    private static readonly Regex NumberWord = new Regex(@"^[+(]?[\d()\-./,]*\d[\d()\-./,]*$", RegexOptions.CultureInvariant);

    private const string TrimChars = ".,;:!?'\"()[]{}<>\u2018\u2019\u201C\u201D";

    public static IReadOnlyList<SensitiveMatch> Find(IReadOnlyList<OcrWordBox> words, IEnumerable<string>? alwaysHide)
    {
        if (words == null) throw new ArgumentNullException(nameof(words));
        var terms = PrepareTerms(alwaysHide);
        var matches = new List<SensitiveMatch>();
        foreach (var line in GroupLines(words))
        {
            FindEmails(line, matches);
            FindNumbers(line, matches);
            FindTerms(line, terms, matches);
        }
        return matches;
    }

    /// <summary>Replaces every matched text inside a title or description. Terms are replaced
    /// case-insensitively and across any white space between their words; bold markers stay.</summary>
    public static string Replace(string? text, IEnumerable<SensitiveMatch> matches, string replacement = DefaultReplacement)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        if (matches == null) throw new ArgumentNullException(nameof(matches));
        var texts = new List<string>();
        foreach (var m in matches)
        {
            string t = m.Text.Trim();
            if (t.Length > 0 && !texts.Contains(t)) texts.Add(t);
        }
        return ReplaceTexts(text!, texts, replacement);
    }

    /// <summary>Like <see cref="Replace(string?, IEnumerable{SensitiveMatch}, string)"/> for plain strings.</summary>
    public static string ReplaceTexts(string text, IEnumerable<string> texts, string replacement = DefaultReplacement)
    {
        var list = new List<string>(texts);
        // Longest first so "Acme Corp" wins over "Acme".
        list.Sort((a, b) => b.Length.CompareTo(a.Length));
        foreach (var t in list)
        {
            var parts = t.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var pattern = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) pattern.Append(@"\s+");
                pattern.Append(Regex.Escape(parts[i]));
            }
            text = Regex.Replace(text, pattern.ToString(), replacement.Replace("$", "$$"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }
        return text;
    }

    private static void FindEmails(List<OcrWordBox> line, List<SensitiveMatch> matches)
    {
        foreach (var w in line)
        {
            var m = Email.Match(w.Text);
            if (m.Success) matches.Add(new SensitiveMatch(SensitiveKind.Email, m.Value, new[] { Box(w) }));
        }
    }

    private static void FindNumbers(List<OcrWordBox> line, List<SensitiveMatch> matches)
    {
        int i = 0;
        while (i < line.Count)
        {
            if (!IsNumberWord(line[i].Text))
            {
                i++;
                continue;
            }
            int end = i;
            while (end + 1 < line.Count && IsNumberWord(line[end + 1].Text) && Adjacent(line[end], line[end + 1])) end++;
            Classify(line, i, end, matches);
            i = end + 1;
        }
    }

    private static bool IsNumberWord(string text)
    {
        string t = text.Trim().TrimEnd('.', ',', ';', ':');
        return t.Length > 0 && NumberWord.IsMatch(t) && !DateOrTime.IsMatch(t);
    }

    private static void Classify(List<OcrWordBox> line, int first, int last, List<SensitiveMatch> matches)
    {
        var text = new StringBuilder();
        var groups = new List<int>();
        bool hasComma = false;
        int digits = 0;
        for (int i = first; i <= last; i++)
        {
            if (i > first) text.Append(' ');
            string t = line[i].Text.Trim().TrimEnd('.', ',', ';', ':');
            text.Append(t);
            int run = 0;
            foreach (char c in t)
            {
                if (c >= '0' && c <= '9')
                {
                    digits++;
                    run++;
                    continue;
                }
                if (c == ',') hasComma = true;
                if (run > 0) groups.Add(run);
                run = 0;
            }
            if (run > 0) groups.Add(run);
        }
        string s = text.ToString();
        int longest = 0;
        foreach (int g in groups) longest = Math.Max(longest, g);
        bool phoneShape = !hasComma && digits >= 7 && digits <= 15 && longest <= 5 &&
                          (groups.Count >= 2 || s.StartsWith("+", StringComparison.Ordinal) || s.StartsWith("(", StringComparison.Ordinal));
        SensitiveKind kind;
        if (phoneShape) kind = SensitiveKind.Phone;
        else if (digits >= 6) kind = SensitiveKind.LongNumber;
        else return;
        var boxes = new List<RectI>();
        for (int i = first; i <= last; i++) boxes.Add(Box(line[i]));
        matches.Add(new SensitiveMatch(kind, s, boxes));
    }

    private static List<string[]> PrepareTerms(IEnumerable<string>? alwaysHide)
    {
        var result = new List<string[]>();
        if (alwaysHide == null) return result;
        foreach (var term in alwaysHide)
        {
            if (string.IsNullOrWhiteSpace(term)) continue;
            var parts = new List<string>();
            foreach (var p in term.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string n = Normalize(p);
                if (n.Length > 0) parts.Add(n);
            }
            if (parts.Count > 0) result.Add(parts.ToArray());
        }
        return result;
    }

    private static void FindTerms(List<OcrWordBox> line, List<string[]> terms, List<SensitiveMatch> matches)
    {
        if (terms.Count == 0) return;
        var normalized = new string[line.Count];
        for (int i = 0; i < line.Count; i++) normalized[i] = Normalize(line[i].Text);
        foreach (var term in terms)
        {
            for (int i = 0; i + term.Length <= line.Count; i++)
            {
                bool hit = true;
                for (int k = 0; k < term.Length && hit; k++) hit = normalized[i + k] == term[k];
                if (!hit) continue;
                var boxes = new List<RectI>();
                var text = new StringBuilder();
                for (int k = 0; k < term.Length; k++)
                {
                    if (k > 0) text.Append(' ');
                    text.Append(line[i + k].Text.Trim().Trim(TrimChars.ToCharArray()));
                    boxes.Add(Box(line[i + k]));
                }
                matches.Add(new SensitiveMatch(SensitiveKind.Term, text.ToString(), boxes));
                i += term.Length - 1;
            }
        }
    }

    private static string Normalize(string word) => word.Trim().Trim(TrimChars.ToCharArray()).ToLowerInvariant();

    /// <summary>Groups words into lines: a word joins the line whose vertical band contains its
    /// centre. Lines are ordered top to bottom and words left to right.</summary>
    internal static List<List<OcrWordBox>> GroupLines(IReadOnlyList<OcrWordBox> words)
    {
        var sorted = new List<OcrWordBox>();
        foreach (var w in words) if (w != null && !string.IsNullOrWhiteSpace(w.Text)) sorted.Add(w);
        // Stable order: by centre, then x, so input order cannot change the result.
        sorted.Sort((a, b) =>
        {
            int c = (a.Y + a.Height / 2).CompareTo(b.Y + b.Height / 2);
            return c != 0 ? c : a.X.CompareTo(b.X);
        });
        var lines = new List<List<OcrWordBox>>();
        var bands = new List<(double Top, double Bottom)>();
        foreach (var w in sorted)
        {
            double centre = w.Y + w.Height / 2;
            int found = -1;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (centre >= bands[i].Top && centre <= bands[i].Bottom) { found = i; break; }
            }
            if (found < 0)
            {
                lines.Add(new List<OcrWordBox> { w });
                bands.Add((w.Y, w.Bottom));
            }
            else
            {
                lines[found].Add(w);
            }
        }
        foreach (var l in lines) l.Sort((a, b) => a.X.CompareTo(b.X));
        return lines;
    }

    // Words of one number are close together; a wide gap (a table column) splits them.
    private static bool Adjacent(OcrWordBox a, OcrWordBox b) => b.X - a.Right <= Math.Max(a.Height, b.Height) * 1.5;

    private static RectI Box(OcrWordBox w)
    {
        int l = (int)Math.Floor(w.X), t = (int)Math.Floor(w.Y);
        int r = (int)Math.Ceiling(w.Right), b = (int)Math.Ceiling(w.Bottom);
        return RectI.FromLTRB(l, t, r, b);
    }
}
