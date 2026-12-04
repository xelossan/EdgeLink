using System.Collections.Concurrent;
using System.Windows.Threading;
using EdgeLink.Core;
using EdgeLink.Native;

namespace EdgeLink.Services;

internal sealed class BrightnessException(string message) : Exception(message);

/// <summary>
/// Reads and sets screen brightness: over DDC/CI for real monitors, through Home Assistant for
/// tablets. All device traffic runs on the thread pool; each screen gets at most one request in
/// flight, and while one is under way only the newest requested value is kept, so dragging a
/// slider never queues up a backlog on a slow monitor.
/// </summary>
internal sealed class BrightnessService {
    private const string NoDdcAnswer = "The monitor does not answer. Turn on DDC/CI in its on-screen menu.";
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);

    private readonly AppController _controller;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly ConcurrentDictionary<Guid, Channel> _channels = new();
    private readonly ConcurrentDictionary<Guid, int> _lastKnown = new();
    private readonly ConcurrentDictionary<string, HomeAssistantNumber> _numbers = new();

    // values for Home Assistant waiting for the user to stop changing them; UI thread only
    private readonly Dictionary<Guid, Action> _settling = [];
    private readonly Dictionary<Guid, DispatcherTimer> _settleTimers = [];

    /// <summary>Whether a monitor answers DDC/CI, by device path; absent while not yet known.</summary>
    private readonly ConcurrentDictionary<string, bool> _ddcAnswers = new();

    private IReadOnlyList<OnlineMonitor>? _probedFor;
    private (string Url, string Token) _clientFor;
    private HomeAssistant? _client;
    private (Task<List<HomeAssistantNumber>> Task, DateTime At)? _numberList;

    public BrightnessService(AppController controller)
    {
        _controller = controller;
        controller.Changed += ProbeNewMonitors;
    }

    /// <summary>Raised on the UI thread when setting a screen's brightness failed.</summary>
    public event Action<Guid, string>? SetFailed;

    public bool HomeAssistantConfigured => Client != null;

    /// <summary>The Home Assistant connection described by the current settings, or null when it is not set up.</summary>
    private HomeAssistant? Client {
        get {
            var settings = _controller.Config.Settings;
            var key = (settings.HomeAssistantUrl, settings.HomeAssistantToken);
            if (key == _clientFor) return _client;

            _clientFor = key;
            _numberList = null;
            _numbers.Clear();
            var token = Secret.Unprotect(settings.HomeAssistantToken);
            _client = settings.HomeAssistantUrl.Length > 0 && token.Length > 0 ? new HomeAssistant(settings.HomeAssistantUrl, token) : null;
            return _client;
        }
    }

    /// <summary>How the brightness of a connected screen is controlled; Off when it is not.</summary>
    public BrightnessControl Resolve(OnlineMonitor monitor) => monitor.Profile.BrightnessControl switch {
        // virtual displays have no DDC/CI channel; real monitors usually do
        BrightnessControl.Auto => monitor.Detected.Fingerprint.HasEdid ? BrightnessControl.Monitor : BrightnessControl.Off,
        BrightnessControl.HomeAssistant => monitor.Profile.BrightnessEntity.Length > 0 ? BrightnessControl.HomeAssistant : BrightnessControl.Off,
        var control => control
    };

    /// <summary>
    /// The connected screens to offer in the tray panel, left to right. A monitor chosen automatically
    /// is left out once it is known not to answer; one not yet probed is assumed to.
    /// </summary>
    public List<OnlineMonitor> Controllable() =>
        _controller.Online
            .Where(o => Resolve(o) != BrightnessControl.Off)
            .Where(o => o.Profile.BrightnessControl != BrightnessControl.Auto || _ddcAnswers.GetValueOrDefault(o.Detected.Fingerprint.DevicePath, true))
            .OrderBy(o => o.Bounds.X).ThenBy(o => o.Bounds.Y)
            .ToList();

    /// <summary>The value last read or set, to show while a fresh one is on its way.</summary>
    public int? LastKnown(Guid profileId) => _lastKnown.TryGetValue(profileId, out var percent) ? percent : null;

    /// <summary>The input_number helpers in Home Assistant, cached for a minute.</summary>
    public Task<List<HomeAssistantNumber>> ListNumbersAsync()
    {
        if (Client is not { } client) return Task.FromResult(new List<HomeAssistantNumber>());

        if (_numberList is { } cached && (!cached.Task.IsCompleted || (cached.Task.IsCompletedSuccessfully && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(1)))) {
            return cached.Task;
        }

        var task = client.ListNumbersAsync();
        _numberList = (task, DateTime.UtcNow);
        return task;
    }

    /// <summary>Reads the current brightness in percent; throws <see cref="BrightnessException"/> with a message for the user.</summary>
    public async Task<int> ReadAsync(OnlineMonitor monitor)
    {
        int percent;
        switch (Resolve(monitor)) {
            case BrightnessControl.Monitor:
                var bounds = monitor.Bounds;
                var value = await Task.Run(() => Ddc.GetBrightness(bounds));
                _ddcAnswers[monitor.Detected.Fingerprint.DevicePath] = value != null;
                percent = value ?? throw new BrightnessException(NoDdcAnswer);
                break;

            case BrightnessControl.HomeAssistant:
                var client = Client ?? throw new BrightnessException("Home Assistant is not set up.");
                try {
                    var number = await client.GetNumberAsync(monitor.Profile.BrightnessEntity);
                    _numbers[number.EntityId] = number;
                    percent = number.Percent;
                }
                catch (HomeAssistantException e) {
                    throw new BrightnessException(e.Message);
                }

                break;

            default:
                throw new BrightnessException("Brightness control is off for this screen.");
        }

        _lastKnown[monitor.Profile.Id] = percent;
        return percent;
    }

    /// <summary>
    /// Sets the brightness. A monitor follows at once, so it can be watched while dragging. A screen
    /// driven through Home Assistant is sent only the value it should settle on: every change runs an
    /// automation that notifies the tablet, so nothing is sent while <paramref name="holding"/> (a
    /// slider is being dragged; <see cref="Release"/> sends it), and other changes, such as turning the
    /// mouse wheel, are sent once they have stopped for a moment.
    /// </summary>
    public void Set(OnlineMonitor monitor, int percent, bool holding = false)
    {
        var id = monitor.Profile.Id;
        _lastKnown[id] = percent;

        // everything the request needs is captured here, on the UI thread
        switch (Resolve(monitor)) {
            case BrightnessControl.Monitor:
                var bounds = monitor.Bounds;
                Post(id, percent, value => Ddc.SetBrightness(bounds, value) ? Task.CompletedTask : throw new BrightnessException(NoDdcAnswer));
                break;

            case BrightnessControl.HomeAssistant when Client is { } client:
                var entity = monitor.Profile.BrightnessEntity;
                _settling[id] = () => Post(id, percent, async value => {
                    try {
                        // the helper's range is needed to convert the percentage
                        if (!_numbers.TryGetValue(entity, out var number)) _numbers[entity] = number = await client.GetNumberAsync(entity);
                        await client.SetNumberAsync(number, value);
                    }
                    catch (HomeAssistantException e) {
                        throw new BrightnessException(e.Message);
                    }
                });

                if (!_settleTimers.TryGetValue(id, out var timer)) {
                    _settleTimers[id] = timer = new DispatcherTimer { Interval = SettleTime };
                    timer.Tick += (_, _) => Release(id);
                }

                timer.Stop();
                if (!holding) timer.Start();
                break;
        }
    }

    /// <summary>Sends a value held back while a slider was being dragged.</summary>
    public void Release(OnlineMonitor monitor) => Release(monitor.Profile.Id);

    private void Release(Guid id)
    {
        if (_settleTimers.TryGetValue(id, out var timer)) timer.Stop();
        if (_settling.Remove(id, out var send)) send();
    }

    private void Post(Guid id, int percent, Func<int, Task> apply) =>
        _channels.GetOrAdd(id, _ => new Channel()).Post(percent, apply, error => _dispatcher.BeginInvoke(() => SetFailed?.Invoke(id, error)));

    /// <summary>Finds out in the background which newly connected monitors answer DDC/CI, so the tray panel lists only those.</summary>
    private void ProbeNewMonitors()
    {
        if (ReferenceEquals(_controller.Online, _probedFor)) return;

        _probedFor = _controller.Online;
        foreach (var monitor in _controller.Online) {
            var fingerprint = monitor.Detected.Fingerprint;
            if (!fingerprint.HasEdid || _ddcAnswers.ContainsKey(fingerprint.DevicePath)) continue;

            var bounds = monitor.Bounds;
            Task.Run(() => _ddcAnswers[fingerprint.DevicePath] = Ddc.GetBrightness(bounds) != null);
        }
    }

    /// <summary>One screen's queue of length one: a value posted while another is being applied replaces any older waiting value.</summary>
    private sealed class Channel {
        private readonly Lock _gate = new();
        private int? _pending;
        private bool _running;

        public void Post(int value, Func<int, Task> apply, Action<string> failed)
        {
            lock (_gate) {
                _pending = value;
                if (_running) return;

                _running = true;
            }

            Task.Run(async () => {
                while (true) {
                    int next;
                    lock (_gate) {
                        if (_pending is not { } pending) {
                            _running = false;
                            return;
                        }

                        next = pending;
                        _pending = null;
                    }

                    try {
                        await apply(next);
                    }
                    catch (Exception e) {
                        if (e is not BrightnessException) Log.Write("Setting brightness failed", e);
                        failed(e.Message);
                    }
                }
            });
        }
    }
}
