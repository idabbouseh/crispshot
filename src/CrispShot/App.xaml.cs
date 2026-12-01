using System.Windows;

namespace CrispShot;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Themes.ThemeManager.Initialize(this);
    }
}
