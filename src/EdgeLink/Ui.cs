using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EdgeLink;

/// <summary>Small pieces shared by the windows, so that they look alike.</summary>
internal static class Ui {
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public const string OpenGlyph = "";
    public const string BrightnessGlyph = "";

    public static TextBlock Heading(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };

    public static TextBlock Caption(string text) => new() { Text = text, Opacity = 0.75, Margin = new Thickness(0, 0, 0, 4) };

    public static TextBlock Note(string text) => new() { Text = text, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 18) };

    public static Button Accent(Button button)
    {
        if (Application.Current.TryFindResource("AccentButtonStyle") is Style accent) button.Style = accent;
        return button;
    }

    /// <summary>A borderless icon button, like the ones in the system flyouts' headers.</summary>
    public static Button IconButton(string glyph, string toolTip) => new() {
        Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14 },
        ToolTip = toolTip,
        Padding = new Thickness(8, 6, 8, 6),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        VerticalAlignment = VerticalAlignment.Center
    };
}
