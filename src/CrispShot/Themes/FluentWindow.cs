using System.Windows;

namespace CrispShot.Themes;

// CONTRACT STUB (see docs/PLAN.md section 6). Base class for every normal app window: custom
// title bar (icon, title, caption buttons), theme-aware, rounded corners. TitleBarContent lets a
// window place a toolbar inside the title bar area.
public class FluentWindow : Window
{
    public static readonly DependencyProperty TitleBarContentProperty = DependencyProperty.Register(
        nameof(TitleBarContent), typeof(object), typeof(FluentWindow));

    public object? TitleBarContent
    {
        get => GetValue(TitleBarContentProperty);
        set => SetValue(TitleBarContentProperty, value);
    }
}
