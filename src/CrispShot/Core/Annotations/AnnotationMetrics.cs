using System;
using System.Globalization;

namespace CrispShot.Core.Annotations;

/// <summary>What the S / M / L / XL size step means for each kind of annotation, in image pixels,
/// plus the editor's colour palette. One table so the properties strip, the renderer and the
/// pixel effects agree.</summary>
public static class AnnotationMetrics
{
    public const int SizeSteps = 4;
    public const int DefaultSize = 1;

    private static readonly double[] StrokeWidths = { 2, 4, 6, 10 };
    private static readonly double[] StepRadii = { 11, 14, 18, 24 };
    private static readonly double[] ClickMarkerRadii = { 12, 16, 22, 30 };
    private static readonly int[] PixelateBlocks = { 8, 12, 18, 26 };
    private static readonly int[] BlurRadii = { 4, 7, 11, 16 };

    /// <summary>Font sizes offered for text, in image pixels.</summary>
    public static readonly int[] FontSizes = { 12, 14, 16, 20, 24, 32, 40, 48, 64 };
    public const int DefaultFontSize = 20;

    public const uint Red = 0xFFE5484D;
    public const uint Orange = 0xFFF76B15;
    public const uint Yellow = 0xFFFFC53D;
    public const uint Green = 0xFF30A46C;
    public const uint Blue = 0xFF0090FF;
    public const uint Purple = 0xFF8E4EC6;
    public const uint Black = 0xFF1B1B1B;
    public const uint White = 0xFFFFFFFF;

    /// <summary>The swatches of PLAN 5.5, in display order.</summary>
    public static readonly uint[] Palette = { Red, Orange, Yellow, Green, Blue, Purple, Black, White };

    /// <summary>Names of the <see cref="Palette"/> swatches, in the same order.</summary>
    public static readonly string[] PaletteNames = { "Red", "Orange", "Yellow", "Green", "Blue", "Purple", "Black", "White" };

    public static int ClampSize(int size) => size < 0 ? 0 : size >= SizeSteps ? SizeSteps - 1 : size;

    public static double StrokeWidth(int size) => StrokeWidths[ClampSize(size)];

    public static double StepRadius(int size) => StepRadii[ClampSize(size)];

    public static double ClickMarkerRadius(int size) => ClickMarkerRadii[ClampSize(size)];

    public static int PixelateBlock(int size) => PixelateBlocks[ClampSize(size)];

    public static int BlurRadius(int size) => BlurRadii[ClampSize(size)];

    public static double ClampFontSize(double size) => size < 6 ? 6 : size > 400 ? 400 : size;

    /// <summary>"#RRGGBB" (alpha is dropped).</summary>
    public static string ToHex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);

    /// <summary>Parses "#RRGGBB", "RRGGBB", "#RGB" or "#AARRGGBB" into 0xAARRGGBB (opaque unless
    /// the alpha is given).</summary>
    public static bool TryParseHex(string? text, out uint argb)
    {
        argb = 0;
        if (text == null) return false;
        string s = text.Trim();
        if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
        if (s.Length == 3) s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
        if (s.Length != 6 && s.Length != 8) return false;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v)) return false;
        argb = s.Length == 6 ? 0xFF000000u | v : v;
        return true;
    }

    /// <summary>Relative luminance (0 to 1) of the colour, ignoring alpha.</summary>
    public static double Luminance(uint argb)
    {
        static double Lin(uint c)
        {
            double v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin((argb >> 16) & 0xFF) + 0.7152 * Lin((argb >> 8) & 0xFF) + 0.0722 * Lin(argb & 0xFF);
    }

    /// <summary>White or near-black, whichever reads better on the given colour (step numbers,
    /// text on a filled label, text halos).</summary>
    public static uint ContrastingColor(uint argb) => Luminance(argb) > 0.4 ? Black : White;
}
