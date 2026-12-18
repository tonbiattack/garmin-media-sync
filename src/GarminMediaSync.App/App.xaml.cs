using System.Windows;
using System.Windows.Threading;
using GarminMediaSync.Core.Logging;

namespace GarminMediaSync.App;

public partial class App : Application
{
    private AppLog? log;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        log = new AppLog();
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        log?.Error("未処理の例外が発生しました", e.Exception);
        MessageBox.Show(
            "予期しないエラーが発生しました。\n\n" + e.Exception.Message + "\n\n詳細はログに記録しました。",
            "Garmin Media Sync",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            log?.Error("致命的な例外が発生しました", ex);
        }
    }
}
