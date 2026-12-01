using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CrispShot.Core.Instances;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>What <see cref="Takeover.Run"/> did.</summary>
internal enum TakeoverOutcome
{
    /// <summary>The running copy is the same version or newer (or could not be inspected): forward to it.</summary>
    NotNeeded,
    /// <summary>The older copy is gone and this copy holds the instance lock.</summary>
    Replaced,
    /// <summary>The older copy is recording and stays; it told the user.</summary>
    Refused,
    /// <summary>The older copy did not go away; forward to it as before.</summary>
    Failed,
}

/// <summary>
/// Updating is just running the new exe: a newer copy asks an older running copy to exit and then
/// starts in its place (PLAN 4, Startup; SECURITY.md). Copies older than 0.3 do not know the
/// request; after two seconds such a copy is ended, but only when its exe has our file name and a
/// lower file version. Its path is read with limited-information access, never from its memory.
/// </summary>
internal static class Takeover
{
    private static readonly TimeSpan GraceForOldCopies = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    /// <summary>True when this process replaced an older copy (the shell then points the Start
    /// with Windows entry and the Start menu shortcut at this exe).</summary>
    public static bool TookOver { get; private set; }

    public static TakeoverOutcome Run(out SingleInstance? instance)
    {
        instance = null;
        IntPtr window = SingleInstance.FindRunning();
        if (window == IntPtr.Zero) return TakeoverOutcome.NotNeeded;
        using var running = RunningCopy.Inspect(window);
        var ours = OurVersion();
        if (running == null || ours == null) return TakeoverOutcome.NotNeeded;
        if (TakeoverPolicy.Decide(ours, Paths.ExePath, running.Version, running.Path) != TakeoverDecision.TakeOver)
            return TakeoverOutcome.NotNeeded;

        Log.Info("An older copy (" + running.Version + ") is running; asking it to hand over to " + ours + ".");
        var reply = SingleInstance.RequestHandover(window);
        switch (reply)
        {
            case HandoverReply.Refused:
                Log.Info("The older copy is busy and stays.");
                return TakeoverOutcome.Refused;
            case HandoverReply.Accepted:
                instance = SingleInstance.WaitToAcquire(ExitTimeout);
                break;
            default:
                // A copy older than 0.3: give it a moment in case it is exiting anyway, then end it.
                instance = SingleInstance.WaitToAcquire(GraceForOldCopies);
                if (instance == null && running.EndIfAllowed(ours))
                    instance = SingleInstance.WaitToAcquire(ExitTimeout);
                break;
        }
        if (instance == null)
        {
            Log.Warn("The older copy did not exit (" + reply + ").");
            return TakeoverOutcome.Failed;
        }
        Log.Info("Took over from the older copy (" + reply + ").");
        TookOver = true;
        return TakeoverOutcome.Replaced;
    }

    /// <summary>This exe's file version (the build sets it from Directory.Build.props).</summary>
    private static Version? OurVersion() =>
        RunningCopy.ReadFileVersion(Paths.ExePath) ?? TakeoverPolicy.ParseVersion(AppInfo.Version);

    /// <summary>The running copy behind the single-instance window. Holds a query handle so the
    /// process id cannot be reused by another process while we decide.</summary>
    private sealed class RunningCopy : IDisposable
    {
        private const uint ProcessTerminate = 0x0001;
        private const uint Synchronize = 0x00100000;
        private const uint WaitObject0 = 0;
        private IntPtr _handle;

        private RunningCopy(IntPtr handle, uint pid, string path, Version? version)
        {
            _handle = handle;
            Pid = pid;
            Path = path;
            Version = version;
        }

        public uint Pid { get; }
        public string Path { get; }
        public Version? Version { get; }

        public static RunningCopy? Inspect(IntPtr window)
        {
            User32.GetWindowThreadProcessId(window, out uint pid);
            if (pid == 0 || pid == (uint)Process.GetCurrentProcess().Id) return null;
            IntPtr h = Kernel32.OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION | Synchronize, false, pid);
            if (h == IntPtr.Zero)
            {
                Log.Warn("Could not open the running copy for inspection, error " + Marshal.GetLastWin32Error() + ".");
                return null;
            }
            var sb = new StringBuilder(1024);
            uint size = (uint)sb.Capacity;
            if (!Kernel32.QueryFullProcessImageName(h, 0, sb, ref size))
            {
                Log.Warn("Could not read the running copy's exe path, error " + Marshal.GetLastWin32Error() + ".");
                Kernel32.CloseHandle(h);
                return null;
            }
            string path = sb.ToString();
            return new RunningCopy(h, pid, path, ReadFileVersion(path));
        }

        public static Version? ReadFileVersion(string path)
        {
            try
            {
                return TakeoverPolicy.ParseVersion(FileVersionInfo.GetVersionInfo(path).FileVersion);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is ArgumentException || ex is IOException)
            {
                return null;
            }
        }

        /// <summary>Ends the old copy when <see cref="TakeoverPolicy.MayEndOldCopy"/> allows it.</summary>
        public bool EndIfAllowed(Version ours)
        {
            if (!TakeoverPolicy.MayEndOldCopy(ours, Paths.ExePath, Version, Path))
            {
                Log.Info("The running copy is not an older copy of this exe; it is left running.");
                return false;
            }
            // Our query handle keeps the process object (and its id) alive, so this opens the same process.
            IntPtr h = Kernel32.OpenProcess(ProcessTerminate, false, Pid);
            if (h == IntPtr.Zero)
            {
                Log.Warn("Could not open the older copy to end it, error " + Marshal.GetLastWin32Error() + ".");
                return false;
            }
            try
            {
                if (!TerminateProcess(h, 1))
                {
                    Log.Warn("Could not end the older copy, error " + Marshal.GetLastWin32Error() + ".");
                    return false;
                }
            }
            finally
            {
                Kernel32.CloseHandle(h);
            }
            Log.Info("Ended the older copy (" + Version + ") that did not know the handover request.");
            return WaitForSingleObject(_handle, 5000) == WaitObject0;
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero) return;
            Kernel32.CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
    }
}
