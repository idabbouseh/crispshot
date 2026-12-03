using System;
using System.IO;
using System.Linq;
using CrispShot.Core.CommandLine;
using CrispShot.Core.Packaging;
using CrispShot.Platform;
using CrispShot.Shell;
using WinForms = System.Windows.Forms;

namespace CrispShot;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Must run before any WinForms control exists; routes WinForms exceptions to our guard
        // instead of the .NET crash dialog.
        WinForms.Application.SetUnhandledExceptionMode(WinForms.UnhandledExceptionMode.CatchException);
        WinForms.Application.EnableVisualStyles();
        WinForms.Application.SetCompatibleTextRenderingDefault(false);
        ErrorGuard.InstallGlobalHandlers();
        // Before any window exists, so every window joins the app's one taskbar button.
        AppIdentity.Apply();

        var request = CommandLineParser.Parse(args);
        // The Store package's startup task passes no arguments; its activation kind marks the
        // sign-in start instead.
        if (PackageInfo.IsPackaged && request.Kind == CommandKind.None && !request.StartedAtSignIn)
            request = PackagedLaunch.Adjust(request, true, PackagedStartup.ActivationKind());
        if (request.Kind == CommandKind.SelfTest) return RunApp(request, null);
        if (request.Kind == CommandKind.Edit)
        {
            // Resolve relative paths here: the running instance has a different working folder.
            try
            {
                request = CommandLineRequest.ForEdit(Path.GetFullPath(request.FilePath!));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                request = CommandLineRequest.Invalid("Not a valid file path: " + request.FilePath);
            }
        }

        var instance = SingleInstance.TryAcquire();
        if (instance == null && PackageInfo.Edition.TakesOverOlderCopies)
        {
            // A newer copy replaces an older running one, so updating is just running the new exe.
            var outcome = Takeover.Run(out instance);
            if (outcome == TakeoverOutcome.Refused) return 1;
        }
        if (instance == null)
        {
            var forward = request.Kind == CommandKind.Invalid ? args.ToList() : request.ToArguments().ToList();
            return SingleInstance.Forward(forward) ? 0 : 1;
        }
        using (instance)
        {
            return RunApp(request, instance);
        }
    }

    private static int RunApp(CommandLineRequest request, SingleInstance? instance)
    {
        try
        {
            var app = new App(request, instance);
            app.InitializeComponent();
            return app.Run();
        }
        catch (Exception ex)
        {
            Log.Error("Fatal error.", ex);
            return 2;
        }
    }
}
