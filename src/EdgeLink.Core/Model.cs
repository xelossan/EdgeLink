using System.Text.Json.Serialization;

namespace EdgeLink.Core;

public sealed class AppConfig {
    public int Version { get; set; } = 1;
    public AppSettings Settings { get; set; } = new();
    public List<MonitorProfile> Monitors { get; set; } = [];
    public List<Link> Links { get; set; } = [];

    public MonitorProfile? FindMonitor(Guid id) => Monitors.FirstOrDefault(m => m.Id == id);
}

public sealed class AppSettings {
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// On a monitor that has at least one active link, the cursor can only leave through links;
    /// everything else on its edges behaves like a wall.
    /// </summary>
    public bool BlockUnlinkedEdges { get; set; } = true;

    /// <summary>Draw monitors on the schematic at their physical sizes instead of by pixel count.</summary>
    public bool PhysicalLayout { get; set; } = true;

    /// <summary>Base address of Home Assistant, e.g. http://homeassistant.local:8123; empty when not used.</summary>
    public string HomeAssistantUrl { get; set; } = "";

    /// <summary>Long-lived access token, encrypted so that only the current Windows user can read it.</summary>
    public string HomeAssistantToken { get; set; } = "";
}

public enum BrightnessControl {
    /// <summary>Through the monitor (DDC/CI) when it answers, otherwise none.</summary>
    Auto,
    Off,
    Monitor,

    /// <summary>Through a Home Assistant input_number that an automation applies to the device.</summary>
    HomeAssistant
}

/// <summary>
/// A monitor the user has seen at some point. Links refer to the profile id, never to anything
/// Windows reports, so a profile and its links survive the monitor being unplugged or re-enumerated.
/// </summary>
public sealed class MonitorProfile {
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = "";
    /// <summary>How the screen looked the last time it was connected.</summary>
    public MonitorFingerprint Fingerprint { get; set; } = new();

    /// <summary>
    /// Other ways the same physical screen has been connected, e.g. a tablet that is attached
    /// sometimes through GlideX and sometimes through spacedesk. Any of them identifies the profile.
    /// </summary>
    public List<MonitorFingerprint> OtherFingerprints { get; set; } = [];

    [JsonIgnore]
    public IEnumerable<MonitorFingerprint> AllFingerprints => OtherFingerprints.Prepend(Fingerprint);

    /// <summary>Screen diagonal typed in by the user; overrides whatever the monitor reports.</summary>
    public double? DiagonalInches { get; set; }

    public BrightnessControl BrightnessControl { get; set; } = BrightnessControl.Auto;

    /// <summary>The Home Assistant entity, e.g. input_number.ipad_brightness, used with <see cref="BrightnessControl.HomeAssistant"/>.</summary>
    public string BrightnessEntity { get; set; } = "";
}

/// <summary>Converts between the 0–100 % shown to the user and a device's own brightness range.</summary>
public static class BrightnessScale {
    public static int ToPercent(double value, double min, double max) =>
        max <= min ? 0 : (int) Math.Round(Math.Clamp((value - min) / (max - min), 0, 1) * 100);

    public static double FromPercent(int percent, double min, double max, double step = 0)
    {
        if (max <= min) return min;

        var value = min + Math.Clamp(percent, 0, 100) / 100.0 * (max - min);
        if (step > 0) value = min + Math.Round((value - min) / step) * step;

        // rounding keeps values such as 0.30000000000000004 out of what is sent to the device
        return Math.Clamp(Math.Round(value, 6), min, max);
    }
}

/// <summary>Everything Windows tells us about a monitor that can help recognise it again.</summary>
public sealed record MonitorFingerprint {
    public string DevicePath { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public string AdapterPath { get; init; } = "";
    public int EdidManufacturer { get; init; }
    public int EdidProduct { get; init; }
    public string Serial { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>
    /// Virtual displays (spacedesk, GlideX and similar) report no EDID, and the device path Windows
    /// gives them depends on connection order, so it cannot be trusted as an identity.
    /// </summary>
    [JsonIgnore]
    public bool HasEdid => EdidManufacturer != 0 || EdidProduct != 0;
}

/// <summary>A monitor that is connected right now.</summary>
public sealed record DetectedMonitor(MonitorFingerprint Fingerprint) {
    public PixelRect Bounds => new(Fingerprint.X, Fingerprint.Y, Fingerprint.Width, Fingerprint.Height);
    public bool IsPrimary => Fingerprint is { X: 0, Y: 0 };

    /// <summary>Panel size from EDID in millimetres, 0 when unknown. Often wrong on virtual displays.</summary>
    public int EdidWidthMm { get; init; }

    public int EdidHeightMm { get; init; }

    /// <summary>Effective DPI, i.e. 96 × the Windows scaling factor.</summary>
    public int Dpi { get; init; } = 96;
}

/// <summary>
/// A two-way passage between a span of one monitor edge and a span of another. Positions along the
/// source span map proportionally onto the target span, so the spans may differ in length.
/// </summary>
public sealed class Link {
    public Guid Id { get; set; } = Guid.NewGuid();
    public LinkEnd A { get; set; } = new();
    public LinkEnd B { get; set; } = new();

    /// <summary>Maps the start of A onto the end of B instead of onto its start.</summary>
    public bool Reversed { get; set; }

    public bool Enabled { get; set; } = true;

    public IEnumerable<LinkEnd> Ends {
        get {
            yield return A;
            yield return B;
        }
    }

    public LinkEnd Other(LinkEnd end) => ReferenceEquals(end, A) ? B : A;
}

public sealed class LinkEnd {
    public Guid MonitorId { get; set; }
    public Edge Edge { get; set; }

    /// <summary>Start of the span as a fraction (0..1) of the edge, measured from its top/left end.</summary>
    public double Start { get; set; }

    /// <summary>End of the span as a fraction (0..1) of the edge.</summary>
    public double End { get; set; } = 1;
}
