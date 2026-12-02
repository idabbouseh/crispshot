using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Shell;
using CrispShot.Core.CommandLine;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.Features.Home;

/// <summary>Tasks on the taskbar button's right-click menu. Each one starts the exe with an
/// existing command verb, which the running instance receives and runs.</summary>
internal static class AppJumpList
{
    public static readonly IReadOnlyList<KeyValuePair<string, string>> Tasks = new[]
    {
        new KeyValuePair<string, string>("Capture region", ActionIds.CaptureRegion),
        new KeyValuePair<string, string>("Capture full screen", ActionIds.CaptureFullScreen),
        new KeyValuePair<string, string>("Record screen", ActionIds.Record),
        new KeyValuePair<string, string>("Grab text", ActionIds.GrabText),
    };

    /// <summary>The program a task starts: the exe for the portable copy; for the Store copy its
    /// execution alias, which starts the app with its package identity (the exe inside
    /// WindowsApps started by path would run without it).</summary>
    internal static string LaunchPath =>
        PackageInfo.IsPackaged && File.Exists(PackageInfo.ExecutionAliasPath) ? PackageInfo.ExecutionAliasPath : Paths.ExePath;

    public static JumpList Create()
    {
        var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
        string launch = LaunchPath;
        foreach (var task in Tasks)
        {
            list.JumpItems.Add(new JumpTask
            {
                Title = task.Key,
                Description = task.Key,
                Arguments = string.Join(" ", CommandLineRequest.ForAction(task.Value).ToArguments()),
                ApplicationPath = launch,
                WorkingDirectory = PackageInfo.IsPackaged ? Paths.DefaultCaptureDir : Paths.ExeDir,
                IconResourcePath = Paths.ExePath,
                IconResourceIndex = 0,
            });
        }
        return list;
    }

    /// <summary>The list built at startup.</summary>
    public static JumpList? Current { get; private set; }

    /// <summary>Builds the list and, when <paramref name="apply"/> is set, associates it with the
    /// app and hands it to Windows (stored by the shell under the app's AppUserModelID). The
    /// self-test only builds it, so the user's real jump list is never touched.</summary>
    public static void Install(Application app, bool apply)
    {
        var list = Create();
        Current = list;
        if (!apply) return;
        list.JumpItemsRejected += (_, e) => Log.Warn("Windows rejected " + e.RejectedItems.Count + " jump list task(s).");
        JumpList.SetJumpList(app, list);
        list.Apply();
    }

    /// <summary>The tasks of a list as (title, action id) pairs.</summary>
    public static IReadOnlyList<KeyValuePair<string, string?>> Read(JumpList? list) =>
        (list?.JumpItems.OfType<JumpTask>() ?? Enumerable.Empty<JumpTask>())
        .Select(t => new KeyValuePair<string, string?>(t.Title,
            CommandLineParser.Parse((t.Arguments ?? "").Split(' ')).ActionId))
        .ToList();
}
