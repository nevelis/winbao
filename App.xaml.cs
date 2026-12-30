using System.Windows;

namespace WinBao;

public partial class App : Application
{
    void OnStartup(object sender, StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "Disk Usage Analyzer", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        Native.EnableBackupPrivilege();
        string? path = e.Args.Length > 0 ? e.Args[0] : null;
        var w = new MainWindow(path);
        MainWindow = w;
        w.Show();
    }
}
