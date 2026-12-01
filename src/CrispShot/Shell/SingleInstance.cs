using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CrispShot.Core.Json;
using CrispShot.Native;
using CrispShot.Platform;

namespace CrispShot.Shell;

/// <summary>
/// One instance per user session (named mutex). A second instance forwards its command line to
/// the first with WM_COPYDATA and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private static readonly IntPtr CopyDataTag = new IntPtr(0x43535031); // "CSP1"
    private const int MaxPayloadBytes = 64 * 1024;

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

    /// <summary>Starts receiving forwarded command lines on the UI thread.</summary>
    public void Listen(Action<IReadOnlyList<string>> onArguments)
    {
        _window = new MessageWindow(WindowName);
        _window.Message += (IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg != NativeConstants.WM_COPYDATA) return IntPtr.Zero;
            var data = (COPYDATASTRUCT)Marshal.PtrToStructure(lParam, typeof(COPYDATASTRUCT))!;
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
    }

    /// <summary>Sends the arguments to the running instance. Retries for a short while because
    /// the first instance may still be starting.</summary>
    public static bool Forward(IReadOnlyList<string> args)
    {
        string json = JsonText.Serialize(args.Cast<object?>().ToList(), indented: false);
        for (int attempt = 0; attempt < 20; attempt++)
        {
            IntPtr target = User32.FindWindowEx(NativeConstants.HWND_MESSAGE, IntPtr.Zero, null, WindowName);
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
