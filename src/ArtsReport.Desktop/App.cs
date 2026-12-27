using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using ArtsReport.Desktop.Hosting;
using ArtsReport.Desktop.Views;

namespace ArtsReport.Desktop;

/// <summary>
/// 表示 ArtsReport 桌面应用。
/// </summary>
public sealed class App : Application
{
    /// <inheritdoc />
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(new StyleInclude(new Uri("avares://ArtsReport.Desktop/Styles"))
        {
            Source = new Uri("avares://ArtsReport.Desktop/Styles/AppStyles.axaml"),
        });
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 明确按最后一个窗口退出，避免本地 HTTP 宿主仍在运行时桌面进程驻留。
            desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
            desktop.MainWindow = new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }

}
