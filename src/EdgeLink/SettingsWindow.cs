using System.Windows;
using System.Windows.Controls;
using EdgeLink.Services;

namespace EdgeLink;

/// <summary>Settings made once: starting with Windows and the Home Assistant connection.</summary>
internal sealed class SettingsWindow : Window {
    private readonly AppController _controller;
    private readonly ComboBox _autostart;
    private readonly TextBox _url;
    private readonly PasswordBox _token;
    private readonly TextBlock _status;
    private readonly AutostartMode _autostartBefore;

    private SettingsWindow(AppController controller)
    {
        _controller = controller;
        var settings = controller.Config.Settings;

        Title = "EdgeLink settings";
        SizeToContent = SizeToContent.Height;
        Width = 480;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };

        content.Children.Add(Heading("Start with Windows"));
        _autostart = new ComboBox { HorizontalAlignment = HorizontalAlignment.Left, Width = 220, Items = { "Off", "On", "As administrator" } };
        try {
            _autostartBefore = Autostart.Get();
        }
        catch (Exception e) {
            Log.Write("Reading the autostart state failed", e);
        }

        _autostart.SelectedIndex = (int) _autostartBefore;
        content.Children.Add(_autostart);
        content.Children.Add(Note("\"As administrator\" keeps EdgeLink working while a window running as administrator is active."));

        content.Children.Add(Heading("Home Assistant"));
        content.Children.Add(Note("Sets the brightness of screens that cannot do it themselves, such as tablets, through input_number helpers that your automations apply to the devices."));

        content.Children.Add(Caption("Address, e.g. http://homeassistant.local:8123"));
        _url = new TextBox { Text = settings.HomeAssistantUrl, Margin = new Thickness(0, 0, 0, 10) };
        content.Children.Add(_url);

        content.Children.Add(Caption("Long-lived access token"));
        _token = new PasswordBox();
        content.Children.Add(_token);
        content.Children.Add(Note(settings.HomeAssistantToken.Length > 0
            ? "A token is saved. Leave the field empty to keep it. Clear the address to disconnect Home Assistant."
            : "Create one in Home Assistant: your profile → Security → Long-lived access tokens."));

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), Opacity = 0.85 };

        var test = new Button { Content = "Test connection" };
        test.Click += async (_, _) => {
            test.IsEnabled = false;
            _status.Text = "Connecting…";
            try {
                var client = new HomeAssistant(_url.Text, TokenToUse());
                var version = await client.CheckAsync();
                var numbers = await client.ListNumbersAsync();
                _status.Text = $"Connected to Home Assistant {version} · {numbers.Count} input_number helper{(numbers.Count == 1 ? "" : "s")}";
            }
            catch (HomeAssistantException e) {
                _status.Text = e.Message;
            }
            catch (Exception e) {
                Log.Write("Testing the Home Assistant connection failed", e);
                _status.Text = e.Message;
            }
            finally {
                test.IsEnabled = true;
            }
        };

        var testRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(test, Dock.Left);
        testRow.Children.Add(test);
        testRow.Children.Add(_status);
        content.Children.Add(testRow);

        var save = new Button { Content = "Save", IsDefault = true, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        if (TryFindResource("AccentButtonStyle") is Style accent) save.Style = accent;
        save.Click += (_, _) => Save();

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 96 };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        content.Children.Add(buttons);

        Content = content;
    }

    public static void Open(Window owner, AppController controller) => new SettingsWindow(controller) { Owner = owner }.ShowDialog();

    /// <summary>The token typed in, or the saved one when the field was left empty.</summary>
    private string TokenToUse() => _token.Password.Trim() is { Length: > 0 } typed ? typed : Secret.Unprotect(_controller.Config.Settings.HomeAssistantToken);

    private void Save()
    {
        var mode = (AutostartMode) _autostart.SelectedIndex;
        if (mode != _autostartBefore) {
            bool changed;
            try {
                changed = Autostart.Set(mode);
            }
            catch (Exception e) {
                Log.Write("Changing autostart failed", e);
                changed = false;
            }

            if (!changed) {
                _status.Text = "Could not change the autostart setting.";
                return;
            }
        }

        var settings = _controller.Config.Settings;
        settings.HomeAssistantUrl = HomeAssistant.NormalizeUrl(_url.Text);
        if (settings.HomeAssistantUrl.Length == 0) settings.HomeAssistantToken = "";
        else if (_token.Password.Trim().Length > 0) settings.HomeAssistantToken = Secret.Protect(_token.Password.Trim());

        _controller.Commit();
        DialogResult = true;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };

    private static TextBlock Caption(string text) => new() { Text = text, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 4) };

    private static TextBlock Note(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 18) };
}
