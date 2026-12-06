using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using AirQLive.Services;
using AirQLive.ViewModels;
using Forms = System.Windows.Forms;
using SystemIcons = System.Drawing.SystemIcons;

namespace AirQLive;

public partial class MainWindow : Window
{
    private const int WmPowerBroadcast = 0x0218;
    private const int PbtApmResumeAutomatic = 0x0012;
    private const int WmSysCommand = 0x0112;
    private const int ScMinimize = 0xF020;
    private readonly MainViewModel _viewModel;
    private readonly Forms.NotifyIcon _trayIcon;
    private readonly System.Drawing.Icon _applicationTrayIcon;
    private readonly Forms.ToolStripMenuItem _loggingMenu;
    private bool _allowExit;
    private bool _shutdownInProgress;
    private bool _startupComplete;
    private bool _startupStarted;
    private bool _activationRequested;
    private bool _userRequestedMinimize;
    private Rect _normalBounds;
    private WindowState _normalWindowState = WindowState.Normal;

    public MainWindow()
    {
        InitializeComponent();
        FitToWorkArea();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;
        Topmost = _viewModel.AlwaysOnTop;
        _loggingMenu = new Forms.ToolStripMenuItem("Logging starten", null, (_, _) => Dispatcher.Invoke(() => _viewModel.ToggleLoggingCommand.Execute(null)));
        _viewModel.CompactModeChanged += (_, compact) => SetCompactMode(compact);
        _viewModel.AlwaysOnTopChanged += (_, topmost) => Topmost = topmost;
        _viewModel.LoggingChanged += (_, active) => _loggingMenu.Text = active ? "Logging stoppen" : "Logging starten";
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("AirQ öffnen", null, (_, _) => Dispatcher.Invoke(ShowFromTray));
        menu.Items.Add(_loggingMenu);
        menu.Items.Add("Neu verbinden", null, (_, _) => Dispatcher.Invoke(async () => await _viewModel.ReconnectAsync()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => Dispatcher.Invoke(async () => await ExitApplicationAsync()));
        _applicationTrayIcon = LoadTrayIcon();
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _applicationTrayIcon,
            Text = "AirQ Live",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowFromTray);

        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += OnStateChanged;
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WindowProc);
    }

    private static System.Drawing.Icon LoadTrayIcon()
    {
        var resource = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/AirQLive;component/Assets/AirQ.ico"));
        if (resource is null) return (System.Drawing.Icon)SystemIcons.Application.Clone();
        using var stream = resource.Stream;
        using var icon = new System.Drawing.Icon(stream, 32, 32);
        return (System.Drawing.Icon)icon.Clone();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_startupStarted) return;
        _startupStarted = true;
        try { await _viewModel.StartAsync(); }
        catch (Exception exception)
        {
            AppErrorLog.Write(exception, "Messbetrieb starten");
            throw;
        }
        if (_shutdownInProgress) return;
        // A desktop shortcut must open visibly; only the Windows autostart entry
        // may start in the tray when that preference is enabled.
        if (!_activationRequested && _viewModel.StartMinimizedToTray &&
            Environment.GetCommandLineArgs().Any(arg => arg.Equals("--autostart", StringComparison.OrdinalIgnoreCase)))
        {
            _startupComplete = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }
        // A manual launch should leave an actual window on screen even if
        // Windows restores the process with a hidden/minimized show state.
        await Dispatcher.InvokeAsync(() =>
        {
            ShowInTaskbar = true;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!IsVisible) Show();
            Activate();
            _startupComplete = true;
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void FitToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        Left = Math.Clamp(double.IsNaN(Left) ? area.Left : Left, area.Left, area.Right - Width);
        Top = Math.Clamp(double.IsNaN(Top) ? area.Top : Top, area.Top, area.Bottom - Height);
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowExit) return;
        e.Cancel = true;
        if (_viewModel.MinimizeToTray && !_shutdownInProgress)
        {
            Hide();
            ShowInTaskbar = false;
            return;
        }
        if (!_shutdownInProgress) await ExitApplicationAsync();
    }

    private async Task ExitApplicationAsync()
    {
        if (_shutdownInProgress) return;
        _shutdownInProgress = true;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        _applicationTrayIcon.Dispose();
        try { await _viewModel.DisposeAsync(); }
        catch (Exception exception) { AppErrorLog.Write(exception, "Messbetrieb beenden"); }
        finally
        {
            _allowExit = true;
            Close();
            System.Windows.Application.Current.Shutdown();
        }
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            _userRequestedMinimize = false;
            return;
        }
        if (_startupComplete && _userRequestedMinimize && _viewModel.MinimizeToTray)
        {
            Hide();
            ShowInTaskbar = false;
        }
    }

    public void ShowFromTray()
    {
        if (_shutdownInProgress) return;
        _activationRequested = true;
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void SetCompactMode(bool compact)
    {
        if (compact)
        {
            _normalWindowState = WindowState;
            _normalBounds = WindowState == WindowState.Maximized && !RestoreBounds.IsEmpty
                ? RestoreBounds : new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            NormalLayout.Visibility = Visibility.Collapsed;
            CompactLayout.Visibility = Visibility.Visible;
            MinWidth = 410;
            MinHeight = 380;
            Width = 440;
            Height = 430;
        }
        else
        {
            CompactLayout.Visibility = Visibility.Collapsed;
            NormalLayout.Visibility = Visibility.Visible;
            MinWidth = 900;
            MinHeight = 620;
            if (_normalBounds.Width > 0)
            {
                Left = _normalBounds.Left; Top = _normalBounds.Top; Width = _normalBounds.Width; Height = _normalBounds.Height;
            }
            FitToWorkArea();
            if (_normalWindowState == WindowState.Maximized) WindowState = WindowState.Maximized;
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmSysCommand && (wParam.ToInt64() & 0xFFF0) == ScMinimize)
        {
            _userRequestedMinimize = true;
        }
        if (msg == WmPowerBroadcast && wParam.ToInt32() == PbtApmResumeAutomatic && _viewModel.AutoReconnect)
            _ = Dispatcher.InvokeAsync(async () => await _viewModel.ReconnectAsync());
        return IntPtr.Zero;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Maximize_Click(sender, e); else DragMove();
    }
    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        _userRequestedMinimize = true;
        WindowState = WindowState.Minimized;
    }
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
