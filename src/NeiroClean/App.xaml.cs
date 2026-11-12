using System.IO;
using System.Windows;
using System.Windows.Threading;
using NeiroClean.Core;

namespace NeiroClean;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnError;
        base.OnStartup(e);
    }

    private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Cleaner.Log("Ошибка: " + e.Exception);
        MessageBox.Show("Что-то пошло не так: " + e.Exception.Message + "\n\nПодробности в журнале:\n" + Cleaner.LogPath,
            "NeiroClean", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
