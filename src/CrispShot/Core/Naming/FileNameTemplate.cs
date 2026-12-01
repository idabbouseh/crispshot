using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace CrispShot.Core.Naming;

/// <summary>Values for the tokens of a file name pattern.</summary>
public sealed class FileNameContext
{
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>Window title. Only used when the pattern asks for {title}: titles can contain
    /// customer names, so the default pattern does not.</summary>
    public string? Title { get; set; }
    public string? Process { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Value of {n}. <see cref="FileNameTemplate.BuildSavePath"/> picks the first free one.</summary>
    public int Counter { get; set; } = 1;
}

public static class FileNameTemplate
{
    public const string DefaultScreenshotPattern = "Screenshot {yyyy}-{MM}-{dd} {HH}{mm}{ss}";
    public const string DefaultRecordingPattern = "Recording {yyyy}-{MM}-{dd} {HH}{mm}{ss}";
    public const string MonthFolderPattern = "{yyyy}-{MM}";
    public const int MaxNameLength = 120;
    private const int MaxTitleLength = 60;

    private static readonly string[] ReservedNames =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Replaces the tokens ({yyyy} {yy} {MM} {dd} {HH} {hh} {mm} {ss} {fff} {tt} {w} {h}
    /// {n} {title} {process}) and returns a safe file name without extension. Unknown tokens stay
    /// as typed. Token names are case-sensitive where case matters (MM month, mm minute).</summary>
    public static string Format(string? pattern, FileNameContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (string.IsNullOrWhiteSpace(pattern)) pattern = DefaultScreenshotPattern;
        var sb = new StringBuilder();
        int i = 0;
        string p = pattern!;
        while (i < p.Length)
        {
            if (p[i] == '{')
            {
                int close = p.IndexOf('}', i + 1);
                if (close > i)
                {
                    string? value = Token(p.Substring(i + 1, close - i - 1), context);
                    if (value != null)
                    {
                        sb.Append(value);
                        i = close + 1;
                        continue;
                    }
                }
            }
            sb.Append(p[i]);
            i++;
        }
        return Sanitize(sb.ToString());
    }

    /// <summary>Makes a string safe as a Windows file name: invalid characters become '_',
    /// whitespace runs collapse, trailing dots and spaces go, reserved device names get a '_'
    /// prefix, and the length is capped. Never returns an empty string.</summary>
    public static string Sanitize(string? name)
    {
        if (name == null) return "Screenshot";
        var sb = new StringBuilder(name.Length);
        bool lastSpace = false;
        foreach (char c in name)
        {
            char ch = char.IsWhiteSpace(c) ? ' ' : c;
            if (ch < 32 || ch == '<' || ch == '>' || ch == ':' || ch == '"' || ch == '/' || ch == '\\' || ch == '|' || ch == '?' || ch == '*')
                ch = '_';
            if (char.IsWhiteSpace(ch))
            {
                if (lastSpace || sb.Length == 0) continue;
                lastSpace = true;
                sb.Append(' ');
                continue;
            }
            lastSpace = false;
            sb.Append(ch);
        }
        string result = sb.ToString();
        if (result.Length > MaxNameLength) result = result.Substring(0, MaxNameLength);
        result = result.TrimEnd(' ', '.');
        if (result.Length == 0) return "Screenshot";
        string stem = result;
        int dot = stem.IndexOf('.');
        if (dot >= 0) stem = stem.Substring(0, dot);
        foreach (var reserved in ReservedNames)
        {
            if (string.Equals(stem.TrimEnd(' '), reserved, StringComparison.OrdinalIgnoreCase))
                return "_" + result;
        }
        return result;
    }

    /// <summary>Returns <paramref name="path"/> if it does not exist, else "name (2).ext",
    /// "name (3).ext", and so on.</summary>
    public static string MakeUnique(string path, Func<string, bool> exists)
    {
        if (path == null) throw new ArgumentNullException(nameof(path));
        if (exists == null) throw new ArgumentNullException(nameof(exists));
        if (!exists(path)) return path;
        string dir = Path.GetDirectoryName(path) ?? "";
        string stem = Path.GetFileNameWithoutExtension(path);
        string ext = Path.GetExtension(path);
        for (int n = 2; n < 100000; n++)
        {
            string candidate = Path.Combine(dir, stem + " (" + n.ToString(CultureInfo.InvariantCulture) + ")" + ext);
            if (!exists(candidate)) return candidate;
        }
        throw new IOException("No free file name for " + Path.GetFileName(path));
    }

    /// <summary>
    /// The one place that turns settings into a file path, used for screenshots and recordings
    /// alike: folder, optional "{yyyy}-{MM}" subfolder, formatted name, extension and uniqueness.
    /// When the pattern contains {n}, the first free counter is used instead of " (2)" suffixes.
    /// </summary>
    public static string BuildSavePath(string folder, bool monthlySubfolders, string? pattern, string extension,
        FileNameContext context, Func<string, bool> exists)
    {
        if (folder == null) throw new ArgumentNullException(nameof(folder));
        if (context == null) throw new ArgumentNullException(nameof(context));
        string dir = monthlySubfolders ? Path.Combine(folder, Format(MonthFolderPattern, context)) : folder;
        string ext = extension.StartsWith(".", StringComparison.Ordinal) ? extension : "." + extension;
        if (pattern != null && pattern.IndexOf("{n}", StringComparison.Ordinal) >= 0)
        {
            int start = Math.Max(1, context.Counter);
            for (int n = start; n < start + 100000; n++)
            {
                context.Counter = n;
                string candidate = Path.Combine(dir, Format(pattern, context) + ext);
                if (!exists(candidate)) return candidate;
            }
        }
        return MakeUnique(Path.Combine(dir, Format(pattern, context) + ext), exists);
    }

    private static string? Token(string token, FileNameContext c)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (token)
        {
            case "yyyy": return c.Time.ToString("yyyy", inv);
            case "yy": return c.Time.ToString("yy", inv);
            case "MM": return c.Time.ToString("MM", inv);
            case "dd": return c.Time.ToString("dd", inv);
            case "HH": return c.Time.ToString("HH", inv);
            case "hh": return c.Time.ToString("hh", inv);
            case "mm": return c.Time.ToString("mm", inv);
            case "ss": return c.Time.ToString("ss", inv);
            case "fff": return c.Time.ToString("fff", inv);
            case "tt": return c.Time.ToString("tt", inv);
            case "w": return c.Width.ToString(inv);
            case "h": return c.Height.ToString(inv);
            case "n": return c.Counter.ToString(inv);
            case "title": return Shorten(c.Title, MaxTitleLength);
            case "process": return Shorten(c.Process, MaxTitleLength);
            default: return null;
        }
    }

    private static string Shorten(string? s, int max)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s!.Trim();
        return s.Length <= max ? s : s.Substring(0, max).TrimEnd();
    }
}
