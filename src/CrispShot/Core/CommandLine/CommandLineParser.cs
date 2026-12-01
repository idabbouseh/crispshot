using System;
using System.Collections.Generic;
using System.Linq;

namespace CrispShot.Core.CommandLine;

/// <summary>
/// Parses: <c>capture region|window|fullscreen|scroll</c>, <c>record</c>, <c>ocr</c>,
/// <c>settings</c>, <c>edit &lt;file&gt;</c>, <c>--selftest &lt;dir&gt; [--filter &lt;text&gt;]</c>,
/// and <c>--autostart</c> (written into the Start with Windows entry; alone it means "started at
/// sign-in"). Verbs are case-insensitive. Action ids match the built-in actions in Shell/ActionIds.cs.
/// </summary>
public static class CommandLineParser
{
    /// <summary>Verb (space separated words) to action id.</summary>
    public static readonly IReadOnlyList<KeyValuePair<string, string>> Verbs = new[]
    {
        new KeyValuePair<string, string>("capture region", "capture.region"),
        new KeyValuePair<string, string>("capture window", "capture.window"),
        new KeyValuePair<string, string>("capture fullscreen", "capture.fullscreen"),
        new KeyValuePair<string, string>("capture scroll", "capture.scroll"),
        new KeyValuePair<string, string>("record", "tools.record"),
        new KeyValuePair<string, string>("ocr", "tools.ocr"),
        new KeyValuePair<string, string>("settings", "app.settings"),
    };

    /// <summary>The argument the Start with Windows entry passes.</summary>
    public const string AutostartFlag = "--autostart";

    public const string Usage =
        "Usage: capture region|window|fullscreen|scroll, record, ocr, settings, edit <file>, --selftest <dir> [--filter <text>]";

    public static CommandLineRequest Parse(IReadOnlyList<string>? args)
    {
        if (args == null) return CommandLineRequest.None();
        var a = args.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToList();
        if (a.Count == 0) return CommandLineRequest.None();
        if (a.All(s => Normalize(s) == AutostartFlag)) return CommandLineRequest.None(startedAtSignIn: true);

        string first = Normalize(a[0]);
        if (first == "--selftest" || first == "-selftest" || first == "/selftest")
        {
            if (a.Count < 2 || a[1].StartsWith("--", StringComparison.Ordinal))
                return CommandLineRequest.Invalid("--selftest needs an output folder.");
            string dir = a[1];
            string? filter = null;
            for (int i = 2; i < a.Count; i++)
            {
                if (Normalize(a[i]) == "--filter" && i + 1 < a.Count) filter = a[++i];
                else return CommandLineRequest.Invalid("Unknown self-test option: " + a[i]);
            }
            return CommandLineRequest.ForSelfTest(dir, filter);
        }

        if (first == "edit")
        {
            if (a.Count != 2) return CommandLineRequest.Invalid("edit needs exactly one file.");
            return CommandLineRequest.ForEdit(a[1]);
        }

        string joined = string.Join(" ", a.Select(Normalize));
        foreach (var verb in Verbs)
        {
            if (verb.Key == joined) return CommandLineRequest.ForAction(verb.Value);
        }
        return CommandLineRequest.Invalid("Unknown command: " + string.Join(" ", a) + ". " + Usage);
    }

    private static string Normalize(string s) => s.ToLowerInvariant();
}
