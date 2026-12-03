using System.Windows;
using System.Windows.Threading;

namespace SteamStatResetter;

public partial class App : Application
{
    public App()
    {
        // Show unexpected errors instead of letting the window vanish. Any reset already sent to
        // Steam stays done, and the history log records how far a batch got.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        MessageBox.Show(
            $"Something went wrong:\n\n{e.Exception.Message}\n\nThe app will keep running. Check the Log panel and reset-history.log to see what completed.",
            "Steam Stat Resetter",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
