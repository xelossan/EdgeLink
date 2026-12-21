using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EdgeLink;

/// <summary>
/// A small question or notice in the application's own (Fluent) look, unlike the system message box.
/// It opens over its owner window; without one, or once that window was closed or hidden, in the
/// middle of the screen, on top.
/// </summary>
internal sealed class Dialog : Window {
    private Dialog(string heading, string message, string confirmText, string? cancelText, Window? owner)
    {
        Title = "EdgeLink";
        SizeToContent = SizeToContent.Height;
        Width = 440;
        ResizeMode = ResizeMode.NoResize;

        if (owner is { IsVisible: true }) {
            Owner = owner;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else {
            ShowInTaskbar = true;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        var confirm = Ui.Accent(new Button { Content = confirmText, IsDefault = true, MinWidth = 96 });
        confirm.Click += (_, _) => DialogResult = true;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(confirm);
        if (cancelText != null) {
            confirm.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(new Button { Content = cancelText, IsCancel = true, MinWidth = 96 });
        }
        else {
            confirm.IsCancel = true;
        }

        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        content.Children.Add(new TextBlock { Text = heading, FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
        content.Children.Add(buttons);
        Content = content;

        Loaded += (_, _) => {
            Activate();
            Keyboard.Focus(confirm);
        };
    }

    /// <summary>A yes/no question; true when the user confirmed.</summary>
    public static bool Ask(string heading, string message, string confirmText, string cancelText = "Cancel", Window? owner = null) =>
        new Dialog(heading, message, confirmText, cancelText, owner).ShowDialog() == true;

    /// <summary>A notice with a single button.</summary>
    public static void Show(string heading, string message, Window? owner = null) =>
        new Dialog(heading, message, "OK", null, owner).ShowDialog();
}
