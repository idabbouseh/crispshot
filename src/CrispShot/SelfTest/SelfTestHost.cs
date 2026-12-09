using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using CrispShot.Core.CommandLine;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.SelfTest;

/// <summary>Runs the app in self-test mode: settings, logs and captures go into the output
/// folder, every self-test runs, and the process exit code reports the result.</summary>
internal static class SelfTestHost
{
    private static readonly TimeSpan OverallTimeout = TimeSpan.FromMinutes(20);

    public static void Start(Application app, CommandLineRequest request)
    {
        string dir = Path.GetFullPath(request.SelfTestDir!);
        Directory.CreateDirectory(dir);
        Paths.OverrideRoots(Path.Combine(dir, "appdata"), Path.Combine(dir, "local"));
        StartOverallWatchdog(dir);

        AppHost? host = null;
        try
        {
            var store = SettingsStore.Load(Paths.SettingsFile);
            store.Current.Capture.SaveFolder = Path.Combine(dir, "captures");
            store.Current.General.FirstRunDone = true;
            // Home.WhatsNew opens the note itself; the other tests see the window without it.
            store.Current.General.WhatsNewSeenVersion = AppInfo.Version;
            // Feature tests that finish captures expect the preview; the Home tests switch to
            // "Open in CrispShot" (the default) themselves.
            store.Current.Capture.AfterCapture = Core.Settings.AfterCapture.ShowPreview;
            host = AppHost.Start(app, store, isSelfTest: true);
        }
        catch (Exception ex)
        {
            Log.Error("Self-test startup failed.", ex);
            File.WriteAllText(Path.Combine(dir, "report.md"), "# Self-test\n\n**Startup failed:** " + ex.Message + "\n");
            app.Shutdown(2);
            return;
        }

        var services = host.Services;
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            int exitCode;
            try
            {
                exitCode = new SelfTestRunner(dir, request.SelfTestFilter, services).RunAll();
            }
            catch (Exception ex)
            {
                Log.Error("Self-test runner failed.", ex);
                exitCode = 2;
            }
            host.Dispose();
            Log.Info("Self-test finished with exit code " + exitCode + ".");
            app.Shutdown(exitCode);
        }));
    }

    private static void StartOverallWatchdog(string dir)
    {
        var thread = new Thread(() =>
        {
            Thread.Sleep(OverallTimeout);
            Log.Error("Self-test run exceeded " + OverallTimeout.TotalMinutes + " minutes; ending it.");
            try
            {
                File.AppendAllText(Path.Combine(dir, "report.md"), "\n\n**The run exceeded the overall time limit and was ended.**\n");
            }
            catch (IOException) { }
            Environment.Exit(4);
        }) { IsBackground = true, Name = "SelfTestOverallWatchdog" };
        thread.Start();
    }
}
