using System.Windows;
using EdgeLink.Native;
using EdgeLink.Services;

namespace EdgeLink;

public partial class App : Application {
    private const string InstanceName = "EdgeLink.SingleInstance";

    private Mutex? _mutex;
    private WaitHandle? _showEvent;
    private AppController? _controller;
    private TrayIcon? _tray;
    private MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, InstanceName, out var isFirstInstance);
        if (!isFirstInstance) {
            // already running: ask that instance to show its window instead
            ShowSignal.TrySignal();
            _mutex = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) => {
            Log.Write("Unhandled exception", args.Exception);
            MessageBox.Show(args.Exception.Message, "EdgeLink", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        _controller = new AppController();
        _controller.Start();
        _tray = new TrayIcon(_controller, ShowWindow, Shutdown);

        try {
            _showEvent = ShowSignal.Create();
            var showEvent = _showEvent;
            new Thread(() => {
                try {
                    while (showEvent.WaitOne()) Dispatcher.BeginInvoke(ShowWindow);
                }
                catch (ObjectDisposedException) {
                    // shutting down
                }
            }) { IsBackground = true, Name = "EdgeLink activation" }.Start();
        }
        catch (Exception ex) {
            // opening EdgeLink again will not bring this window up, but everything else works
            Log.Write("Creating the show-window event failed", ex);
        }

        // started by autostart: stay in the tray, unless there is nothing configured yet
        if (!e.Args.Contains("--tray") || _controller.IsFirstRun) ShowWindow();
    }

    private void ShowWindow()
    {
        if (_controller == null) return;

        if (_window == null) {
            _window = new MainWindow(_controller);
            _window.Closed += (_, _) => _window = null;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _controller?.Dispose();
        _showEvent?.Dispose();
        _mutex?.ReleaseMutex();
        base.OnExit(e);
    }
}
