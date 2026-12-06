using System.Windows;
using AirQLive.Services;

namespace AirQLive;

public partial class App : System.Windows.Application
{
    private SingleInstanceService? _singleInstance;
    private bool _errorNoticeShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            AppErrorLog.Write(args.Exception, "Unbehandelter Oberflächenfehler");
            args.Handled = true;
            // Set this before opening a dialog: modal UI runs a nested dispatcher loop.
            if (_errorNoticeShown) return;
            _errorNoticeShown = true;
            System.Windows.MessageBox.Show($"AirQ Live hat einen Fehler protokolliert:\n\n{args.Exception.Message}\n\n" +
                $"Fehlerprotokoll: {AppErrorLog.LogPath}\n\nWeitere Fehler werden ohne zusätzliche Dialoge protokolliert.",
                "AirQ Live", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppErrorLog.Write(args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject?.ToString()), "Unbehandelter Prozessfehler");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppErrorLog.Write(args.Exception, "Unbeobachteter Hintergrundfehler");
            args.SetObserved();
        };

        try
        {
            _singleInstance = new SingleInstanceService();
            if (!_singleInstance.IsPrimary)
            {
                var autostart = e.Args.Any(arg => arg.Equals("--autostart", StringComparison.OrdinalIgnoreCase));
                if (!autostart && !_singleInstance.ActivateExistingAsync().GetAwaiter().GetResult())
                    System.Windows.MessageBox.Show("AirQ Live läuft bereits. Das Fenster konnte gerade nicht aktiviert werden. " +
                        "Bitte öffnen Sie AirQ über das Symbol im Infobereich der Taskleiste.",
                        "AirQ Live", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }
            base.OnStartup(e);
            var window = new MainWindow();
            MainWindow = window;
            _singleInstance.StartListening(() => Dispatcher.BeginInvoke(() => window.ShowFromTray()));
            window.Show();
        }
        catch (Exception exception)
        {
            AppErrorLog.Write(exception, "Anwendungsstart");
            System.Windows.MessageBox.Show($"AirQ Live konnte nicht starten:\n\n{exception.Message}\n\nFehlerprotokoll: {AppErrorLog.LogPath}",
                "AirQ Live", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
