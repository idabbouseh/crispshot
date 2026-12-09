using System;
using System.Collections.Generic;
using System.Linq;
using CrispShot.Core.Geometry;
using CrispShot.Core.Ocr;

namespace CrispShot.Core.Guides;

/// <summary>Where the editor's "Hide sensitive text" button puts solid redactions: one box per
/// word of every match from <see cref="SensitiveText.Find"/>, grown by a small margin, kept inside
/// the image, without duplicates, and skipping words that a redaction already covers. Pure.</summary>
public static class SensitiveRedactions
{
    /// <summary>Pixels added on every side so anti-aliased glyph edges are covered too.</summary>
    public const int Margin = 2;

    public static IReadOnlyList<RectI> Plan(IReadOnlyList<OcrWordBox> words, IEnumerable<string>? alwaysHide,
        IEnumerable<RectI>? alreadyHidden, int imageWidth, int imageHeight)
    {
        if (words == null) throw new ArgumentNullException(nameof(words));
        var hidden = alreadyHidden?.ToList() ?? new List<RectI>();
        var image = new RectI(0, 0, Math.Max(0, imageWidth), Math.Max(0, imageHeight));
        var result = new List<RectI>();
        foreach (var match in SensitiveText.Find(words, alwaysHide))
        {
            foreach (var box in match.Boxes)
            {
                if (hidden.Any(h => h.Contains(box))) continue;
                var area = box.Inflate(Margin, Margin).Intersect(image);
                if (area.IsEmpty || result.Contains(area)) continue;
                result.Add(area);
            }
        }
        return result;
    }
}
