using System.Windows;
using System.Windows.Threading;
using WinSieve.ViewModels;
using WinSieve.Views;

namespace WinSieve;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 全局未捕获异常兜底,防止扫描线程偶发异常导致进程闪退
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        var mainViewModel = new MainViewModel();
        var window = new MainWindow
        {
            DataContext = mainViewModel,
        };
        window.Show();

        // 启动后立刻初始化驱动器列表
        mainViewModel.LoadDrives();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            e.Exception.Message,
            "WinSieve - Unexpected Error",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
