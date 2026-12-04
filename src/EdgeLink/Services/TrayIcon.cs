using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using WinForms = System.Windows.Forms;

namespace EdgeLink.Services;

/// <summary>
/// The notification-area icon. Only the icon itself comes from WinForms; its menu is a WPF
/// context menu, so it follows the same Fluent theme as the rest of the application.
/// </summary>
internal sealed class TrayIcon : IDisposable {
    private readonly AppController _controller;
    private readonly WinForms.NotifyIcon _icon;
    private readonly ContextMenu _menu;
    private readonly MenuItem _enabledItem;
    private readonly BrightnessFlyout _flyout;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    public TrayIcon(AppController controller, Action showWindow, Action exit)
    {
        _controller = controller;

        var open = new MenuItem { Header = "Open EdgeLink", FontWeight = FontWeights.SemiBold };
        open.Click += (_, _) => showWindow();

        _enabledItem = new MenuItem { Header = "Enabled", IsCheckable = true, InputGestureText = AppController.HotkeyText };
        _enabledItem.Click += (_, _) => controller.SetEnabled(_enabledItem.IsChecked);

        var quit = new MenuItem { Header = "Exit" };
        quit.Click += (_, _) => exit();

        var version = new MenuItem { Header = $"Version {AppController.Version}", IsEnabled = false };

        _menu = new ContextMenu { Placement = PlacementMode.MousePoint, Items = { open, _enabledItem, new Separator(), version, quit } };
        _menu.Opened += (_, _) => {
            // a popup of a background application does not close when the user clicks elsewhere
            // unless its window is the foreground one
            if (PresentationSource.FromVisual(_menu) is HwndSource source) SetForegroundWindow(source.Handle);
        };

        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/EdgeLink.ico"))!.Stream;
        _icon = new WinForms.NotifyIcon {
            Icon = new System.Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize),
            Visible = true
        };
        _flyout = new BrightnessFlyout(controller, showWindow);
        _flyout.WarmUp();

        // a click opens the brightness panel at once, a click while it is open closes it, and a
        // double-click (whose first click briefly opens the panel) opens the window
        _icon.MouseClick += (_, e) => Guard(() => {
            if (e.Button != WinForms.MouseButtons.Left) return;

            if (_flyout.IsOpen) {
                _flyout.Dismiss();
                return;
            }

            // the panel was dismissed by this very click, which was therefore meant to close it
            if (DateTime.UtcNow - BrightnessFlyout.LastClosed < TimeSpan.FromMilliseconds(400)) return;

            _flyout.Open();
        });
        _icon.MouseDoubleClick += (_, e) => Guard(() => {
            if (e.Button != WinForms.MouseButtons.Left) return;

            _flyout.Dismiss();
            showWindow();
        });
        _icon.MouseUp += (_, e) => {
            if (e.Button == WinForms.MouseButtons.Right) _menu.IsOpen = true;
        };

        controller.Changed += Update;
        Update();
    }

    /// <summary>
    /// The icon's events arrive through a WinForms window procedure, outside WPF's handler for
    /// unhandled exceptions; one escaping there would bring up the bare .NET crash dialog.
    /// </summary>
    private static void Guard(Action action)
    {
        try {
            action();
        }
        catch (Exception e) {
            Log.Write("Handling a tray icon click failed", e);
        }
    }

    private void Update()
    {
        var enabled = _controller.Config.Settings.Enabled;
        _enabledItem.IsChecked = enabled;
        _icon.Text = $"EdgeLink {AppController.Version}{(enabled ? "" : " (paused)")}";
    }

    public void Dispose()
    {
        _controller.Changed -= Update;
        _flyout.Close();
        _menu.IsOpen = false;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
