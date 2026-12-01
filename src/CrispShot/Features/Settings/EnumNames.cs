using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Text;

namespace CrispShot.Features.Settings;

/// <summary>Display text for enum values in generated combo boxes: a [Description] on the field
/// wins, otherwise the PascalCase name becomes sentence case ("CaptureFullScreen" gives
/// "Capture full screen") with known acronyms kept upper case.</summary>
internal static class EnumNames
{
    private static readonly HashSet<string> Acronyms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "MP4", "GIF", "PNG", "JPG", "JPEG", "BMP", "TIFF", "OCR", "PDF", "HDR", "DPI", "UI", "URL",
    };

    public static string Get(object value)
    {
        var type = value.GetType();
        string name = Enum.GetName(type, value) ?? value.ToString() ?? "";
        var field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);
        var description = field?.GetCustomAttribute<DescriptionAttribute>()?.Description;
        return string.IsNullOrEmpty(description) ? Humanize(name) : description!;
    }

    public static string Humanize(string name)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '_' || c == ' ')
            {
                Flush(words, current);
                continue;
            }
            bool boundary = current.Length > 0 && char.IsUpper(c) &&
                            (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])));
            if (boundary) Flush(words, current);
            current.Append(c);
        }
        Flush(words, current);
        var sb = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            string w = words[i];
            if (Acronyms.Contains(w)) w = w.ToUpperInvariant();
            else if (i == 0) w = char.ToUpperInvariant(w[0]) + w.Substring(1).ToLowerInvariant();
            else w = w.ToLowerInvariant();
            if (i > 0) sb.Append(' ');
            sb.Append(w);
        }
        return sb.ToString();
    }

    private static void Flush(List<string> words, StringBuilder current)
    {
        if (current.Length == 0) return;
        words.Add(current.ToString());
        current.Clear();
    }
}
