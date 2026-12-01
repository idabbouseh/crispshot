using System;
using System.Windows.Media;

namespace CrispShot.Themes;

/// <summary>WCAG contrast arithmetic and the accent-shade choice. Pure functions of their inputs.</summary>
internal static class ColorMath
{
    public static readonly Color White = Color.FromRgb(0xFF, 0xFF, 0xFF);
    public static readonly Color Black = Color.FromRgb(0x00, 0x00, 0x00);

    public static double RelativeLuminance(Color c)
    {
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);

        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
    }

    /// <summary>WCAG 2 contrast ratio of two opaque colours (1 to 21).</summary>
    public static double Contrast(Color a, Color b)
    {
        double la = RelativeLuminance(a), lb = RelativeLuminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Source-over composite of a translucent colour onto an opaque background.</summary>
    public static Color Composite(Color top, Color background)
    {
        double a = top.A / 255.0;
        return Color.FromRgb(
            (byte)Math.Round(top.R * a + background.R * (1 - a)),
            (byte)Math.Round(top.G * a + background.G * (1 - a)),
            (byte)Math.Round(top.B * a + background.B * (1 - a)));
    }

    public static Color Mix(Color a, Color b, double t)
    {
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    /// <summary>Lightens (dark theme) or darkens (light theme) a colour in small steps until it reaches
    /// the ratio against every background. Returns the input when it already passes.</summary>
    public static Color EnsureContrast(Color c, double ratio, bool lighten, params Color[] backgrounds)
    {
        Color target = lighten ? White : Black;
        for (int i = 0; i < 40 && !Passes(c, ratio, backgrounds); i++)
            c = Mix(c, target, 0.06);
        return c;
    }

    public static bool Passes(Color c, double ratio, params Color[] backgrounds)
    {
        foreach (var bg in backgrounds)
            if (Contrast(c, bg) < ratio) return false;
        return true;
    }

    /// <summary>Black or white, whichever reads better on the fill, preferring <paramref name="preferred"/>
    /// while it reaches 4.5:1.</summary>
    public static Color TextOn(Color fill, Color preferred)
    {
        if (Contrast(preferred, fill) >= 4.5) return preferred;
        return Contrast(White, fill) >= Contrast(Black, fill) ? White : Black;
    }
}
