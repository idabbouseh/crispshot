using System;
using System.Collections.Generic;
using System.ComponentModel;
using CrispShot.Core.Guides;

namespace CrispShot.Core.Settings;

/// <summary>What each guide step captures by default (the start panel can change it per guide).</summary>
public enum GuideStepScope
{
    [Description("The active window")] ActiveWindow,
    [Description("The full screen")] FullScreen,
    [Description("A region chosen once")] Region,
}

[SettingsSection("Guides", "", 8)]
public sealed class GuideSettings
{
    [Setting("Each step captures", "What a new guide captures for each step. You can change it when you start a guide.", Order = 0)]
    public GuideStepScope DefaultScope { get; set; } = GuideStepScope.ActiveWindow;

    [Setting("Mark the click", "Adds a click marker where the pointer was. It stays editable like any other markup.", Order = 1)]
    public bool ClickMarker { get; set; } = true;

    [Setting("Default mode", "How-to guides show steps; test evidence adds expected and actual results and a status per step.", Order = 2)]
    public GuideMode DefaultMode { get; set; } = GuideMode.HowTo;

    [Setting("Tester name", "Filled in as the tester of new test evidence guides.", Order = 3)]
    public string TesterName { get; set; } = "";

    [Setting("Always hide", "Words or numbers the sensitive data check always finds, one per line, for example a customer name or a project code. Applies to every guide.", Order = 4, Kind = SettingKind.MultilineText)]
    public string AlwaysHide { get; set; } = "";

    [Setting("Open the file after export", "Opens an exported guide in the app Windows uses for its type.", Order = 5)]
    public bool OpenAfterExport { get; set; } = true;

    /// <summary>The always-hide terms, one per non-empty line.</summary>
    public IReadOnlyList<string> AlwaysHideTerms() => SplitTerms(AlwaysHide);

    public static IReadOnlyList<string> SplitTerms(string? text)
    {
        var list = new List<string>();
        foreach (var line in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string t = line.Trim();
            if (t.Length > 0 && !list.Contains(t)) list.Add(t);
        }
        return list;
    }
}
