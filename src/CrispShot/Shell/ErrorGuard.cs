using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CrispShot.Platform;
using WinForms = System.Windows.Forms;

namespace CrispShot.Shell;

/// <summary>Turns exceptions from user-triggered work into a log entry plus a toast, and makes
/// sure the .NET crash dialog never appears (PLAN section 4, Errors).</summary>
public static class ErrorGuard
{
    [ThreadStatic] private static bool _reporting;

    /// <summary>Runs <paramref name="action"/>; an exception is logged and shown as a toast.
    /// Returns false when it failed.</summary>
    public static bool Run(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            Report(what, ex);
            return false;
        }
    }

    public static void Report(string what, Exception ex)
    {
        Log.Error(what + " failed.", ex);
        if (_reporting) return;
        _reporting = true;
        try
        {
            AppServices.Current?.Toasts.ShowMessage("Something went wrong",
                what + " did not work: " + ex.Message, ToastKind.Error);
        }
        catch (Exception toastError)
        {
            Log.Error("Could not show the error toast.", toastError);
        }
        finally
        {
            _reporting = false;
        }
    }

    /// <summary>Hooks every unhandled-exception source. Call once, on the UI thread, before any
    /// WinForms control exists (SetUnhandledExceptionMode must come first).</summary>
    public static void InstallGlobalHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unhandled exception" + (e.IsTerminating ? " (the app will close)." : "."), e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
        WinForms.Application.ThreadException += (_, e) => Report("An action", e.Exception);
    }

    public static void InstallDispatcherHandler(Application app)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Report("An action", e.Exception);
            e.Handled = true;
        };
    }

    /// <summary>Queues work on the dispatcher inside the guard.</summary>
    public static void Post(Dispatcher dispatcher, string what, Action action, DispatcherPriority priority = DispatcherPriority.Normal)
    {
        dispatcher.BeginInvoke(priority, new Action(() => Run(what, action)));
    }
}
