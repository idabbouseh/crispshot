using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Media;

namespace CrispShot.Themes;

/// <summary>
/// Icon-font code points for FontFamily "Segoe Fluent Icons, Segoe MDL2 Assets" (IconFontFamily).
/// Every value is a Segoe MDL2 Assets code point that Segoe Fluent Icons keeps at the same position,
/// so the glyph renders on Windows 10 and 11. ThemeGallery.SaveSnapshots checks each one against both
/// fonts on the CI machine (FindMissing) and fails if any is absent.
/// </summary>
public static class Glyphs
{
    // Capture
    public const string Region = "\uE7A8";          // Crop
    public const string Crop = "\uE7A8";
    public const string Window = "\uE737";          // Favicon (window frame)
    public const string FullScreen = "\uE7F4";      // TVMonitor
    public const string Scroll = "\uEC8F";          // ScrollUpDown
    public const string Record = "\uE7C8";
    public const string Stop = "\uE71A";
    public const string Pause = "\uE769";
    public const string Play = "\uE768";
    public const string Timer = "\uE916";           // Stopwatch
    public const string Camera = "\uE722";
    public const string Video = "\uE714";
    public const string Microphone = "\uE720";
    public const string Volume = "\uE767";
    public const string Mute = "\uE74F";
    public const string Picture = "\uE8B9";

    // Editing and annotation
    public const string Text = "\uE8C1";            // Characters
    public const string Edit = "\uE70F";
    public const string Pen = "\uE76D";             // InkingTool
    public const string Highlight = "\uE7E6";
    public const string Eraser = "\uE75C";          // EraseTool
    public const string Rectangle = "\uE739";       // Checkbox (empty square)
    public const string Ellipse = "\uEA3A";         // CircleRing
    public const string Arrow = "\uE72A";           // Forward (arrow pointing right)
    public const string Font = "\uE8D2";
    public const string FontSize = "\uE8E9";
    public const string Bold = "\uE8DD";
    public const string Italic = "\uE8DB";
    public const string Underline = "\uE8DC";
    public const string Color = "\uE790";
    public const string Rotate = "\uE7AD";
    public const string Trim = "\uE78A";
    public const string SelectAll = "\uE8B3";
    public const string ClearSelection = "\uE8E6";
    public const string Cut = "\uE8C6";
    public const string Copy = "\uE8C8";
    public const string Paste = "\uE77F";
    public const string Undo = "\uE7A7";
    public const string Redo = "\uE7A6";
    public const string ZoomIn = "\uE8A3";
    public const string ZoomOut = "\uE71F";
    public const string Zoom = "\uE71E";
    public const string View = "\uE890";            // eye
    public const string Hide = "\uED1A";            // eye, struck through
    public const string List = "\uE8FD";            // BulletedList

    // Files and windows
    public const string Pin = "\uE718";
    public const string Unpin = "\uE77A";
    public const string Save = "\uE74E";
    public const string SaveAs = "\uE792";
    public const string Folder = "\uE8B7";
    public const string FolderOpen = "\uE838";
    public const string OpenFile = "\uE8E5";
    public const string Document = "\uE8A5";
    public const string Page = "\uE7C3";
    public const string Delete = "\uE74D";
    public const string Share = "\uE72D";
    public const string Link = "\uE71B";
    public const string Download = "\uE896";
    public const string Print = "\uE749";
    public const string OpenInNewWindow = "\uE8A7";
    public const string NewWindow = "\uE78B";
    public const string BackToWindow = "\uE73F";
    public const string FullScreenExpand = "\uE740";

    // App and navigation
    public const string Settings = "\uE713";
    public const string Keyboard = "\uE765";        // KeyboardClassic
    public const string Home = "\uE80F";
    public const string Personalize = "\uE771";
    public const string System = "\uE770";
    public const string Globe = "\uE774";
    public const string Brightness = "\uE706";
    public const string Notification = "\uE7E7";    // ActionCenterNotification
    public const string History = "\uE81C";
    public const string Recent = "\uE823";
    public const string Calendar = "\uE787";
    public const string Search = "\uE721";
    public const string Filter = "\uE71C";
    public const string Sort = "\uE8CB";
    public const string Refresh = "\uE72C";
    public const string Sync = "\uE895";
    public const string Lock = "\uE72E";
    public const string Tag = "\uE8EC";
    public const string Add = "\uE710";
    public const string Remove = "\uE738";
    public const string More = "\uE712";
    public const string Exit = "\uE7E8";            // PowerButton
    public const string Help = "\uE897";

    // Status
    public const string Info = "\uE946";
    public const string Warning = "\uE7BA";
    public const string Error = "\uE783";
    public const string Completed = "\uE930";
    public const string Important = "\uE8C9";
    public const string Check = "\uE73E";           // CheckMark
    public const string Accept = "\uE8FB";
    public const string Close = "\uE711";           // Cancel

    // Arrows and chevrons
    public const string Back = "\uE72B";
    public const string Forward = "\uE72A";
    public const string Up = "\uE74A";
    public const string Down = "\uE74B";
    public const string ChevronUp = "\uE70E";
    public const string ChevronDown = "\uE70D";
    public const string ChevronLeft = "\uE76B";
    public const string ChevronRight = "\uE76C";
    public const string GripperVertical = "\uE784";
    public const string GripperHorizontal = "\uE76F";

    // Title bar (use at 10 px)
    public const string ChromeClose = "\uE8BB";
    public const string ChromeMinimize = "\uE921";
    public const string ChromeMaximize = "\uE922";
    public const string ChromeRestore = "\uE923";

    /// <summary>Every glyph by name, for the gallery and the font check.</summary>
    public static IReadOnlyDictionary<string, string> All
    {
        get
        {
            var all = new SortedDictionary<string, string>();
            foreach (var member in typeof(Glyphs).GetFields(BindingFlags.Public | BindingFlags.Static))
                if (member.IsLiteral && member.FieldType == typeof(string))
                    all[member.Name] = (string)member.GetRawConstantValue()!;
            return all;
        }
    }

    /// <summary>Names of glyphs the given installed font lacks, or null when the font is not installed.</summary>
    public static IReadOnlyList<string>? FindMissing(string fontFamilyName)
    {
        var typeface = new Typeface(new FontFamily(fontFamilyName), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!typeface.TryGetGlyphTypeface(out var font)) return null;
        bool sameFamily = false;
        foreach (var name in font.Win32FamilyNames.Values)
            sameFamily |= string.Equals(name, fontFamilyName, global::System.StringComparison.OrdinalIgnoreCase);
        if (!sameFamily) return null;

        var missing = new List<string>();
        foreach (var pair in All)
            if (!font.CharacterToGlyphMap.ContainsKey(pair.Value[0])) missing.Add(pair.Key);
        return missing;
    }
}
