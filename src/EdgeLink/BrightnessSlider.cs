using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EdgeLink.Core;
using EdgeLink.Services;

namespace EdgeLink;

/// <summary>
/// A brightness slider for one connected screen, with an optional name in front of it and room for
/// an error underneath. It reads the current value when created or refreshed, and sets it as it is moved.
/// </summary>
internal sealed class BrightnessSlider : StackPanel {
    private readonly BrightnessService _brightness;
    private readonly OnlineMonitor _monitor;
    private readonly bool _hideIfAutomaticFails;
    private readonly Slider _slider;
    private readonly TextBlock _value;
    private readonly TextBlock _error;
    private bool _touched;
    private bool _syncing;
    private bool _dragging;

    /// <param name="label">The screen's name, or null for a sun icon instead.</param>
    /// <param name="hideIfAutomaticFails">Collapse instead of showing an error when a monitor chosen automatically does not answer.</param>
    public BrightnessSlider(BrightnessService brightness, OnlineMonitor monitor, string? label, bool hideIfAutomaticFails)
    {
        _brightness = brightness;
        _monitor = monitor;
        _hideIfAutomaticFails = hideIfAutomaticFails;

        FrameworkElement lead = label != null
            ? new TextBlock { Text = label, ToolTip = label, Width = 104, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
            : new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };

        _slider = new Slider {
            Minimum = 0, Maximum = 100, SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0)
        };
        _value = new TextBlock { Width = 30, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        _error = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, FontSize = 12, Margin = new Thickness(0, 0, 0, 4), Visibility = Visibility.Collapsed };

        _slider.ValueChanged += (_, _) => {
            var percent = (int) Math.Round(_slider.Value);
            _value.Text = percent.ToString();
            if (_syncing) return;

            _touched = true;
            _error.Visibility = Visibility.Collapsed;
            brightness.Set(monitor, percent, holding: _dragging);
        };
        _slider.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, _) => _dragging = true), handledEventsToo: true);
        _slider.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, _) => EndDrag()), handledEventsToo: true);
        _slider.PreviewMouseWheel += (_, e) => {
            if (!_slider.IsEnabled) return;

            _slider.Value = Math.Clamp(_slider.Value + Math.Sign(e.Delta) * 5, 0, 100);
            e.Handled = true;
        };

        var line = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
        DockPanel.SetDock(lead, Dock.Left);
        DockPanel.SetDock(_value, Dock.Right);
        line.Children.Add(lead);
        line.Children.Add(_value);
        line.Children.Add(_slider);
        Children.Add(line);
        Children.Add(_error);

        Loaded += (_, _) => brightness.SetFailed += OnSetFailed;
        Unloaded += (_, _) => {
            brightness.SetFailed -= OnSetFailed;

            // removed mid-drag: the value reached so far is the one to keep
            EndDrag();
        };

        Refresh();
    }

    /// <summary>Raised when the slider collapsed itself because its monitor does not answer.</summary>
    public event Action? HiddenAsUnsupported;

    /// <summary>Shows the last known value at once, then reads the current one from the screen.</summary>
    public async void Refresh()
    {
        EndDrag();
        _touched = false;
        _error.Visibility = Visibility.Collapsed;

        var known = _brightness.LastKnown(_monitor.Profile.Id);
        Show(known);
        _slider.IsEnabled = known != null;

        try {
            var percent = await _brightness.ReadAsync(_monitor);
            if (!_touched) Show(percent);
            _slider.IsEnabled = true;
        }
        catch (BrightnessException e) {
            if (_hideIfAutomaticFails && _monitor.Profile.BrightnessControl == BrightnessControl.Auto) {
                Visibility = Visibility.Collapsed;
                HiddenAsUnsupported?.Invoke();
                return;
            }

            _value.Text = "–";
            _slider.IsEnabled = false;
            ShowError(e.Message);
        }
    }

    private void Show(int? percent)
    {
        _syncing = true;
        _slider.Value = percent ?? 0;
        _value.Text = percent?.ToString() ?? "…";
        _syncing = false;
    }

    private void EndDrag()
    {
        if (!_dragging) return;

        _dragging = false;
        _brightness.Release(_monitor);
    }

    private void OnSetFailed(Guid profileId, string message)
    {
        if (profileId == _monitor.Profile.Id) ShowError(message);
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.Visibility = Visibility.Visible;
    }
}
