using System;
using System.Windows;
using System.Windows.Threading;
using CrispShot.Core.CommandLine;
using CrispShot.SelfTest;
using CrispShot.Shell;

namespace CrispShot;

public partial class App : Application
{
    private readonly CommandLineRequest _request;
    private readonly SingleInstance? _instance;
    private AppHost? _host;

    internal App(CommandLineRequest request, SingleInstance? instance)
    {
        _request = request;
        _instance = instance;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (_request.Kind == CommandKind.SelfTest)
        {
            SelfTestHost.Start(this, _request);
            return;
        }
        _host = AppHost.Start(this);
        var host = _host;
        _instance?.Listen(args => host.HandleCommand(CommandLineParser.Parse(args), forwarded: true));
        if (_request.Kind != CommandKind.None)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => host.HandleCommand(_request, forwarded: false)));
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        _host = null;
        base.OnExit(e);
    }
}
