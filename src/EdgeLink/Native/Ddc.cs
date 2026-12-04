using System.Runtime.InteropServices;
using EdgeLink.Core;

namespace EdgeLink.Native;

/// <summary>
/// Brightness of external monitors over DDC/CI (VCP code 0x10), the same channel the monitor's
/// own on-screen menu controls. Every call talks to the monitor over I²C and takes tens of
/// milliseconds, so none of this may run on the UI thread or the mouse hook thread.
/// </summary>
internal static class Ddc {
    private const byte VcpBrightness = 0x10;
    private const uint MONITOR_DEFAULTTONULL = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR {
        public IntPtr Handle;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Description;
    }

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PHYSICAL_MONITOR[] physical);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool DestroyPhysicalMonitors(uint count, PHYSICAL_MONITOR[] physical);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, IntPtr type, out uint current, out uint maximum);

    [DllImport("dxva2.dll", SetLastError = true)]
    private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint value);

    /// <summary>The brightness in percent, or null when the monitor does not answer.</summary>
    public static int? GetBrightness(PixelRect bounds) =>
        With(bounds, handle => GetVCPFeatureAndVCPFeatureReply(handle, VcpBrightness, IntPtr.Zero, out var current, out var maximum) && maximum > 0
            ? (int?) BrightnessScale.ToPercent(current, 0, maximum)
            : null);

    /// <summary>Returns false when the monitor does not answer.</summary>
    public static bool SetBrightness(PixelRect bounds, int percent) =>
        With(bounds, handle => {
            // the monitor's own range is usually 0–100, but not always
            if (!GetVCPFeatureAndVCPFeatureReply(handle, VcpBrightness, IntPtr.Zero, out _, out var maximum) || maximum == 0) return false;

            return SetVCPFeature(handle, VcpBrightness, (uint) Math.Round(BrightnessScale.FromPercent(percent, 0, maximum, 1)));
        });

    /// <summary>
    /// Runs the action with the monitor showing the given desktop area. Handles are opened for each
    /// call rather than kept, because they go stale whenever the display configuration changes.
    /// Calls are serialised: a monitor that gets a second request while answering the first may drop both.
    /// </summary>
    private static T? With<T>(PixelRect bounds, Func<IntPtr, T> action)
    {
        lock (Gate) {
            var center = new NativeMethods.POINT { X = bounds.X + bounds.Width / 2, Y = bounds.Y + bounds.Height / 2 };
            var monitor = NativeMethods.MonitorFromPoint(center, MONITOR_DEFAULTTONULL);
            if (monitor == IntPtr.Zero || !GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) return default;

            var physical = new PHYSICAL_MONITOR[count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, physical)) return default;

            try {
                // a cloned desktop has several monitors behind one area; only the first is controlled
                return action(physical[0].Handle);
            }
            finally {
                DestroyPhysicalMonitors(count, physical);
            }
        }
    }

    private static readonly Lock Gate = new();
}
