using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using EdgeLink.Native;
using EdgeLink.Services;

namespace EdgeLink;

/// <summary>
/// The panel the tray icon opens: a brightness slider for every connected screen that has one.
/// It sits against the taskbar and hides when the user turns to anything else, like the system
/// flyouts. One window is made at start-up and only shown and hidden afterwards, so it opens at once.
/// </summary>
internal sealed class BrightnessFlyout : Window {
    private const int ScreenMargin = 12;

    /// <summary>The taskbar and its tray overflow: clicking them does not dismiss the panel (the tray icon toggles it itself).</summary>
    private static readonly HashSet<string> ShellTrayClasses = ["Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland"];

    private readonly BrightnessService _brightness;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private NativeMethods.POINT _anchor;
    private IntPtr _openedOver;
    private string _rowsFor = "";

    public BrightnessFlyout(AppController controller, Action showWindow)
    {
        _brightness = controller.Brightness;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Height;
        Width = 360;
        SetResourceReference(BackgroundProperty, "FlyoutBackground");
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        var title = new TextBlock { Text = "Brightness", FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        var open = new Button {
            Content = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14 },
            ToolTip = "Open EdgeLink", Padding = new Thickness(8, 6, 8, 6),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0)
        };
        open.Click += (_, _) => {
            Dismiss();
            showWindow();
        };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(open, Dock.Right);
        header.Children.Add(open);
        header.Children.Add(title);

        _empty = new TextBlock {
            Text = "No screen's brightness can be set here. Choose how to control it in each monitor's settings in EdgeLink.",
            TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(0, 0, 6, 4), Visibility = Visibility.Collapsed
        };

        var content = new StackPanel { Margin = new Thickness(16, 10, 10, 14) };
        content.Children.Add(header);
        content.Children.Add(_rows);
        content.Children.Add(_empty);
        Content = content;

        SourceInitialized += (_, _) => {
            var round = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        };

        // moving onto a screen with different scaling resizes the window, which needs placing again
        SizeChanged += (_, _) => {
            if (IsOpen) Place();
        };

        // decided after the activation change has fully played out, never from inside it
        Deactivated += (_, _) => Dispatcher.BeginInvoke(() => {
            var foreground = GetForegroundWindow();
            if (foreground != Handle && !IsShellTray(foreground)) Dismiss();
        });

        // Windows does not always let the panel take the focus; then it never hears that the user
        // went elsewhere, so the foreground window is watched as well
        _watch.Tick += (_, _) => {
            var foreground = GetForegroundWindow();
            if (foreground != Handle && foreground != _openedOver && !IsShellTray(foreground)) Dismiss();
        };

        KeyDown += (_, e) => {
            if (e.Key == Key.Escape) Dismiss();
        };
    }

    public bool IsOpen { get; private set; }

    /// <summary>When the panel was last dismissed, so that the click on the tray icon that dismissed it does not reopen it.</summary>
    public static DateTime LastClosed { get; private set; }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    /// <summary>
    /// Shows the window once, invisibly and without taking the focus, so that its templates and
    /// resources are loaded before the first click rather than during it.
    /// </summary>
    public void WarmUp()
    {
        new WindowInteropHelper(this).EnsureHandle();
        Cloak(true);
        RefreshRows();
        ShowActivated = false;
        Show();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
            ShowActivated = true;
            if (!IsOpen) Hide();
        });
    }

    public void Open()
    {
        NativeMethods.GetCursorPos(out _anchor);
        _openedOver = GetForegroundWindow();
        IsOpen = true;

        RefreshRows();

        // kept invisible until it has settled on the clicked screen, at that screen's scaling
        new WindowInteropHelper(this).EnsureHandle();
        Cloak(true);
        Show();
        Place();
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
        _watch.Start();

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => {
            if (!IsOpen) return;

            Place();
            Cloak(false);
        });
    }

    /// <summary>Hides the panel, after whatever event is being handled has finished.</summary>
    public void Dismiss()
    {
        if (!IsOpen) return;

        IsOpen = false;
        _watch.Stop();
        LastClosed = DateTime.UtcNow;
        Dispatcher.BeginInvoke(() => {
            if (!IsOpen) Hide();
        });
    }

    /// <summary>Rebuilds the sliders when the set of screens changed, otherwise just re-reads their values.</summary>
    private void RefreshRows()
    {
        var monitors = _brightness.Controllable();
        var key = string.Join("|", monitors.Select(m => $"{m.Profile.Id}:{m.Profile.Label}:{m.Bounds}:{m.Profile.BrightnessControl}:{m.Profile.BrightnessEntity}"));

        if (key == _rowsFor) {
            foreach (var row in _rows.Children.OfType<BrightnessSlider>()) row.Refresh();
        }
        else {
            _rowsFor = key;
            _rows.Children.Clear();
            foreach (var monitor in monitors) {
                var row = new BrightnessSlider(_brightness, monitor, monitor.Profile.Label, hideIfAutomaticFails: true) { Margin = new Thickness(0, 0, 6, 0) };
                row.HiddenAsUnsupported += () => {
                    // forget the set, so that the next opening drops the row instead of re-reading it
                    _rowsFor = "";
                    UpdateEmpty();
                };
                _rows.Children.Add(row);
            }
        }

        UpdateEmpty();
    }

    private void UpdateEmpty() =>
        _empty.Visibility = _rows.Children.OfType<UIElement>().Any(r => r.Visibility == Visibility.Visible) ? Visibility.Collapsed : Visibility.Visible;

    private void Cloak(bool cloak)
    {
        var value = cloak ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_CLOAK, ref value, sizeof(int));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int size);

    private static bool IsShellTray(IntPtr hwnd)
    {
        // nothing has the focus for a moment while it passes between windows
        if (hwnd == IntPtr.Zero) return true;

        var name = new StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        return ShellTrayClasses.Contains(name.ToString());
    }

    /// <summary>The screen the tray icon was clicked on.</summary>
    private NativeMethods.MONITORINFO MonitorInfo()
    {
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromPoint(_anchor, NativeMethods.MONITOR_DEFAULTTONEAREST), ref info);
        return info;
    }

    /// <summary>
    /// Puts the panel against the taskbar, wherever it is, next to where the tray icon was clicked.
    /// Done in physical pixels: WPF's own coordinates are unreliable across screens with different scaling.
    /// </summary>
    private void Place()
    {
        var handle = Handle;
        if (handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out var rect)) return;

        var info = MonitorInfo();
        var work = info.rcWork;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;

        var alongX = Math.Clamp(_anchor.X - width / 2, work.Left + ScreenMargin, Math.Max(work.Left + ScreenMargin, work.Right - width - ScreenMargin));
        var alongY = Math.Clamp(_anchor.Y - height / 2, work.Top + ScreenMargin, Math.Max(work.Top + ScreenMargin, work.Bottom - height - ScreenMargin));

        var (x, y) = TaskbarEdge(info) switch {
            Core.Edge.Left => (work.Left + ScreenMargin, alongY),
            Core.Edge.Right => (work.Right - width - ScreenMargin, alongY),
            Core.Edge.Top => (alongX, work.Top + ScreenMargin),
            _ => (alongX, work.Bottom - height - ScreenMargin)
        };

        if (x != rect.Left || y != rect.Top) {
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// The taskbar takes its room out of the work area, so it is on a side where the work area falls
    /// short of the screen. An auto-hiding taskbar takes no room; then it is the side the click was
    /// nearest to, since the icon was clicked on the taskbar.
    /// </summary>
    private Core.Edge TaskbarEdge(NativeMethods.MONITORINFO info)
    {
        var screen = info.rcMonitor;
        var work = info.rcWork;

        var sides = new List<(Core.Edge Edge, int Distance, bool Reserved)> {
            (Core.Edge.Left, _anchor.X - screen.Left, work.Left > screen.Left),
            (Core.Edge.Right, screen.Right - _anchor.X, work.Right < screen.Right),
            (Core.Edge.Top, _anchor.Y - screen.Top, work.Top > screen.Top),
            (Core.Edge.Bottom, screen.Bottom - _anchor.Y, work.Bottom < screen.Bottom)
        };

        var reserved = sides.Where(s => s.Reserved).ToList();
        return (reserved.Count > 0 ? reserved : sides).MinBy(s => s.Distance).Edge;
    }
}
