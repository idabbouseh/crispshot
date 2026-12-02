using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using CrispShot.Core.Json;
using CrispShot.Platform;
using CrispShot.Shell;

namespace CrispShot.SelfTest;

/// <summary>Overrides the default per-test timeout (120 s).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SelfTestTimeoutAttribute : Attribute
{
    public SelfTestTimeoutAttribute(int seconds) => Seconds = seconds;

    public int Seconds { get; }
}

public enum SelfTestOutcome { Passed, Failed, Skipped, TimedOut }

public sealed class SelfTestRecord
{
    public SelfTestRecord(string name) => Name = name;

    public string Name { get; }
    public SelfTestOutcome Outcome { get; set; }
    public long DurationMs { get; set; }
    public string? Reason { get; set; }
    public List<string> Failures { get; } = new List<string>();
    public List<string> Notes { get; } = new List<string>();
    public List<string> Snapshots { get; } = new List<string>();
}

/// <summary>Discovers every <see cref="ISelfTest"/>, runs them one by one on the UI thread and
/// writes report.md, report.json and snapshots/*.png (PLAN section 7).</summary>
public sealed class SelfTestRunner
{
    public const int DefaultTimeoutSeconds = 120;

    private readonly string _outputDir;
    private readonly string? _filter;
    private readonly AppServices _services;
    private readonly List<SelfTestRecord> _records = new List<SelfTestRecord>();
    private readonly object _gate = new object();
    private readonly Stopwatch _total = new Stopwatch();

    public SelfTestRunner(string outputDir, string? filter, AppServices services)
    {
        _outputDir = outputDir;
        _filter = filter;
        _services = services;
    }

    public static IReadOnlyList<Type> DiscoverTypes() =>
        typeof(SelfTestRunner).Assembly.GetTypes()
            .Where(t => typeof(ISelfTest).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface &&
                        t.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null) != null)
            .ToList();

    /// <summary>Runs everything and returns the process exit code: 0 when nothing failed.</summary>
    public int RunAll()
    {
        _total.Start();
        var tests = new List<ISelfTest>();
        foreach (var type in DiscoverTypes())
        {
            try
            {
                tests.Add((ISelfTest)Activator.CreateInstance(type, nonPublic: true)!);
            }
            catch (Exception ex)
            {
                var record = new SelfTestRecord(type.FullName ?? type.Name) { Outcome = SelfTestOutcome.Failed, Reason = "Could not create: " + ex.Message };
                lock (_gate) _records.Add(record);
            }
        }
        foreach (var test in tests.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            if (_filter != null && test.Name.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
            RunOne(test);
        }
        WriteReports();
        bool failed;
        lock (_gate) failed = _records.Any(r => r.Outcome == SelfTestOutcome.Failed || r.Outcome == SelfTestOutcome.TimedOut);
        return failed ? 1 : 0;
    }

    private void RunOne(ISelfTest test)
    {
        var record = new SelfTestRecord(test.Name);
        lock (_gate) _records.Add(record);
        Log.Info("Self-test " + test.Name + " starting.");
        int timeout = test.GetType().GetCustomAttribute<SelfTestTimeoutAttribute>()?.Seconds ?? DefaultTimeoutSeconds;
        var sw = Stopwatch.StartNew();
        var ctx = new SelfTestContext(test.Name, _outputDir, _services);
        // Not disposed: the watchdog thread may still be waking up from Wait when the test ends.
        var done = new ManualResetEventSlim(false);
        // The test runs on the UI thread, so a hang cannot be interrupted; the watchdog writes the
        // report and ends the process instead, so CI never waits forever.
        var watchdog = new Thread(() =>
        {
            if (done.Wait(TimeSpan.FromSeconds(timeout))) return;
            lock (_gate)
            {
                record.Outcome = SelfTestOutcome.TimedOut;
                record.Reason = "Timed out after " + timeout + " s.";
                record.DurationMs = sw.ElapsedMilliseconds;
            }
            Log.Error("Self-test " + test.Name + " timed out; ending the run.");
            WriteReports();
            Environment.Exit(3);
        }) { IsBackground = true, Name = "SelfTestWatchdog" };
        watchdog.Start();
        var before = WindowLeakCheck.Snapshot();
        try
        {
            test.Run(ctx);
            record.Outcome = ctx.Failures.Count == 0 ? SelfTestOutcome.Passed : SelfTestOutcome.Failed;
        }
        catch (SelfTestStopException stop)
        {
            record.Outcome = stop.Skipped && ctx.Failures.Count == 0 ? SelfTestOutcome.Skipped : SelfTestOutcome.Failed;
            record.Reason = stop.Message;
        }
        catch (Exception ex)
        {
            record.Outcome = SelfTestOutcome.Failed;
            record.Reason = ex.GetType().Name + ": " + ex.Message;
            Log.Error("Self-test " + test.Name + " threw.", ex);
        }
        finally
        {
            done.Set();
        }
        if (CheckLeftovers(ctx, before) && record.Outcome == SelfTestOutcome.Passed) record.Outcome = SelfTestOutcome.Failed;
        lock (_gate)
        {
            record.DurationMs = sw.ElapsedMilliseconds;
            record.Failures.AddRange(ctx.Failures);
            record.Notes.AddRange(ctx.Notes);
            record.Snapshots.AddRange(ctx.Snapshots);
        }
        Log.Info("Self-test " + test.Name + ": " + record.Outcome + " in " + record.DurationMs + " ms.");
    }

    /// <summary>
    /// Reports and closes the windows the test left on screen (toasts close by themselves, so
    /// they are only noted). Also notes when the test leaves another app in the foreground, which
    /// lets that app cover the next test's windows. Returns true when a leftover window was found.
    /// </summary>
    private static bool CheckLeftovers(SelfTestContext ctx, HashSet<IntPtr> before)
    {
        bool leaked = false;
        try
        {
            ctx.PumpFor(TimeSpan.FromMilliseconds(150));
            foreach (var h in WindowLeakCheck.Snapshot().Where(h => !before.Contains(h)).ToList())
            {
                string what = WindowLeakCheck.Describe(h);
                if (what.StartsWith("ToastWindow", StringComparison.Ordinal)) ctx.Note("A toast was still showing and was closed: " + what);
                else
                {
                    ctx.Check(false, "the test left a window open: " + what);
                    leaked = true;
                }
                Log.Warn("Self-test " + ctx.TestName + " left a window open: " + what);
                WindowLeakCheck.Close(h);
            }
            ctx.PumpFor(TimeSpan.FromMilliseconds(100));
            if (!WindowLeakCheck.OwnsForeground()) ctx.Note("After this test another app's window is in the foreground.");
        }
        catch (Exception ex)
        {
            Log.Warn("The leftover window check failed (" + ex.GetType().Name + ").");
        }
        return leaked;
    }

    private void WriteReports()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_outputDir);
                File.WriteAllText(Path.Combine(_outputDir, "report.md"), BuildMarkdown(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(_outputDir, "report.json"), BuildJson(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Log.Error("Could not write the self-test report.", ex);
            }
        }
    }

    private string BuildMarkdown()
    {
        var sb = new StringBuilder();
        int Count(SelfTestOutcome o) => _records.Count(r => r.Outcome == o);
        sb.AppendLine("# " + AppInfo.Name + " self-test");
        sb.AppendLine();
        sb.AppendLine("Version " + AppInfo.Version + ", " + Environment.OSVersion.VersionString + ", " +
                      (Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", " + Monitors.All().Count + " monitor(s): " +
                      string.Join("; ", Monitors.All().Select(m => m.Bounds.Width + "x" + m.Bounds.Height + " @" + m.Dpi + " dpi")) + ".");
        sb.AppendLine();
        sb.AppendLine("**" + Count(SelfTestOutcome.Passed) + " passed, " + Count(SelfTestOutcome.Failed) + " failed, " +
                      Count(SelfTestOutcome.TimedOut) + " timed out, " + Count(SelfTestOutcome.Skipped) + " skipped** in " +
                      (_total.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s.");
        sb.AppendLine();
        sb.AppendLine("| Test | Result | Time | Details |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var r in _records)
        {
            string icon = r.Outcome switch
            {
                SelfTestOutcome.Passed => "pass",
                SelfTestOutcome.Skipped => "skip",
                SelfTestOutcome.TimedOut => "**TIMEOUT**",
                _ => "**FAIL**",
            };
            var details = new List<string>();
            if (r.Reason != null) details.Add(r.Reason);
            details.AddRange(r.Failures.Select(f => "failed: " + f));
            sb.AppendLine("| " + r.Name + " | " + icon + " | " + r.DurationMs + " ms | " + Escape(string.Join("; ", details)) + " |");
        }
        foreach (var r in _records.Where(r => r.Notes.Count > 0 || r.Snapshots.Count > 0))
        {
            sb.AppendLine();
            sb.AppendLine("## " + r.Name);
            foreach (var n in r.Notes) sb.AppendLine("- " + n);
            foreach (var s in r.Snapshots) sb.AppendLine("- snapshot: `snapshots/" + s + "`");
        }
        return sb.ToString();
    }

    private string BuildJson()
    {
        var root = new JsonObject();
        root["version"] = AppInfo.Version;
        root["os"] = Environment.OSVersion.VersionString;
        root["durationMs"] = _total.ElapsedMilliseconds;
        root["passed"] = !_records.Any(r => r.Outcome == SelfTestOutcome.Failed || r.Outcome == SelfTestOutcome.TimedOut);
        var tests = new List<object?>();
        foreach (var r in _records)
        {
            var t = new JsonObject();
            t["name"] = r.Name;
            t["outcome"] = r.Outcome.ToString();
            t["durationMs"] = r.DurationMs;
            t["reason"] = r.Reason;
            t["failures"] = r.Failures.Cast<object?>().ToList();
            t["notes"] = r.Notes.Cast<object?>().ToList();
            t["snapshots"] = r.Snapshots.Cast<object?>().ToList();
            tests.Add(t);
        }
        root["tests"] = tests;
        return JsonText.Serialize(root);
    }

    private static string Escape(string s) => s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
