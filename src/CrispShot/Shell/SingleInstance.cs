using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Json;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>How a running copy answered a handover request.</summary>
public enum HandoverReply
{
    /// <summary>It is exiting; wait for its mutex.</summary>
    Accepted,
    /// <summary>It is busy (recording) and stays; it told the user why.</summary>
    Refused,
    /// <summary>It answered but does not know the message (a copy older than 0.3).</summary>
    NotUnderstood,
    /// <summary>No window, or it did not answer in time.</summary>
    NoAnswer,
}

/// <summary>
/// One instance per user session (named mutex). A second instance forwards its command line to
/// the first with WM_COPYDATA and exits. Since 0.3 the same channel carries a handover request:
/// a newer copy asks an older running one to exit (<see cref="Takeover"/>).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly IntPtr CopyDataTag = new IntPtr(0x43535031); // "CSP1"
    private static readonly IntPtr HandoverTag = new IntPtr(0x43534831); // "CSH1"; older copies ignore it
    private const int MaxPayloadBytes = 64 * 1024;
    private const int ReplyAccepted = 1, ReplyRefused = 2;

    private readonly Mutex _mutex;
    private MessageWindow? _window;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    public static string MutexName => @"Local\" + AppInfo.Name + ".SingleInstance";
    public static string WindowName => AppInfo.Name + ".Ipc";

    /// <summary>The instance lock, or null when another instance holds it.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(false, MutexName);
        try
        {
            if (mutex.WaitOne(0)) return new SingleInstance(mutex);
        }
        catch (AbandonedMutexException)
        {
            // The previous instance crashed; the mutex is ours now.
            return new SingleInstance(mutex);
        }
        mutex.Dispose();
        return null;
    }

    /// <summary>Takes the instance lock, waiting up to <paramref name="timeout"/> for the running
    /// copy to release it (it is exiting after a handover).</summary>
    public static SingleInstance? WaitToAcquire(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var instance = TryAcquire();
            if (instance != null || DateTime.UtcNow >= deadline) return instance;
            Thread.Sleep(100);
        }
    }

    /// <summary>Starts receiving forwarded command lines and handover requests on the UI thread.
    /// <paramref name="onHandover"/> runs inside the sender's call: it decides and schedules the
    /// exit, and returns whether it accepted.</summary>
    public void Listen(Action<IReadOnlyList<string>> onArguments, Func<bool>? onHandover = null) =>
        _window = CreateListener(WindowName, onArguments, onHandover);

    /// <summary>The message window behind <see cref="Listen"/>, under any name (the self-test
    /// listens under its own name so it never meets a real running copy).</summary>
    internal static MessageWindow CreateListener(string windowName, Action<IReadOnlyList<string>> onArguments, Func<bool>? onHandover)
    {
        var window = new MessageWindow(windowName);
        window.Message += (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg != NativeConstants.WM_COPYDATA) return IntPtr.Zero;
            var data = (COPYDATASTRUCT)Marshal.PtrToStructure(lParam, typeof(COPYDATASTRUCT))!;
            if (data.dwData == HandoverTag && onHandover != null)
            {
                handled = true;
                bool accepted;
                try
                {
                    accepted = onHandover();
                }
                catch (Exception ex)
                {
                    Log.Error("Handling a handover request failed.", ex);
                    accepted = false;
                }
                return new IntPtr(accepted ? ReplyAccepted : ReplyRefused);
            }
            if (data.dwData != CopyDataTag || data.cbData <= 0 || data.cbData > MaxPayloadBytes || data.lpData == IntPtr.Zero)
                return IntPtr.Zero;
            handled = true;
            string json = Marshal.PtrToStringUni(data.lpData, data.cbData / 2);
            List<string> args;
            try
            {
                args = (JsonText.Parse(json) as List<object?>)?.OfType<string>().ToList() ?? new List<string>();
            }
            catch (JsonException ex)
            {
                Log.Warn("Ignored a malformed forwarded command line.", ex);
                return IntPtr.Zero;
            }
            // Reply first; the command may open modal UI.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => onArguments(args)));
            return new IntPtr(1);
        };
        return window;
    }

    /// <summary>The running copy's message window, or zero.</summary>
    public static IntPtr FindRunning(string? windowName = null) =>
        User32.FindWindowEx(NativeConstants.HWND_MESSAGE, IntPtr.Zero, null, windowName ?? WindowName);

    /// <summary>Asks the copy behind <paramref name="target"/> to exit. A copy older than 0.3 does
    /// not handle the tag, so WM_COPYDATA reaches DefWindowProc and answers 0.</summary>
    public static HandoverReply RequestHandover(IntPtr target)
    {
        if (target == IntPtr.Zero) return HandoverReply.NoAnswer;
        const string payload = "handover";
        IntPtr buffer = Marshal.StringToHGlobalUni(payload);
        try
        {
            var data = new COPYDATASTRUCT { dwData = HandoverTag, cbData = payload.Length * 2, lpData = buffer };
            User32.AllowSetForegroundWindow(NativeConstants.ASFW_ANY);
            IntPtr ok = User32.SendMessageTimeout(target, NativeConstants.WM_COPYDATA, IntPtr.Zero, ref data,
                NativeConstants.SMTO_ABORTIFHUNG, 5000, out IntPtr result);
            if (ok == IntPtr.Zero)
            {
                Log.Warn("The running copy did not answer the handover request, error " + Marshal.GetLastWin32Error() + ".");
                return HandoverReply.NoAnswer;
            }
            long r = result.ToInt64();
            return r == ReplyAccepted ? HandoverReply.Accepted : r == ReplyRefused ? HandoverReply.Refused : HandoverReply.NotUnderstood;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Sends the arguments to the running instance. Retries for a short while because
    /// the first instance may still be starting.</summary>
    public static bool Forward(IReadOnlyList<string> args)
    {
        string json = JsonText.Serialize(args.Cast<object?>().ToList(), indented: false);
        for (int attempt = 0; attempt < 20; attempt++)
        {
            IntPtr target = FindRunning();
            if (target != IntPtr.Zero)
            {
                // The running instance may need to bring a window to the front for this command.
                User32.AllowSetForegroundWindow(NativeConstants.ASFW_ANY);
                IntPtr buffer = Marshal.StringToHGlobalUni(json);
                try
                {
                    var data = new COPYDATASTRUCT { dwData = CopyDataTag, cbData = (json.Length + 1) * 2, lpData = buffer };
                    data.cbData -= 2; // without the terminator
                    IntPtr ok = User32.SendMessageTimeout(target, NativeConstants.WM_COPYDATA, IntPtr.Zero, ref data,
                        NativeConstants.SMTO_ABORTIFHUNG, 5000, out IntPtr result);
                    if (ok != IntPtr.Zero && result != IntPtr.Zero) return true;
                    Log.Warn("Forwarding the command line failed, error " + Marshal.GetLastWin32Error());
                    return false;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            Thread.Sleep(100);
        }
        Log.Warn("The running instance did not answer; command line not forwarded.");
        return false;
    }

    public void Dispose()
    {
        _window?.Dispose();
        _window = null;
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not owned by this thread any more.
        }
        _mutex.Dispose();
    }
}
