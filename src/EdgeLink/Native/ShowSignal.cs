using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static EdgeLink.Native.NativeMethods;

namespace EdgeLink.Native;

/// <summary>
/// The event through which another start of EdgeLink asks the running one to show its window.
/// The running EdgeLink may be elevated; the event is made so that an EdgeLink started without
/// elevation (from the Start menu) may signal it too.
/// </summary>
internal static class ShowSignal {
    private const string Name = @"Local\EdgeLink.ShowWindow";

    // full access for SYSTEM and administrators; interactive users may only wait for and set it;
    // a medium integrity label so that a process that is not elevated may write to it
    private const string Sddl = "D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;0x100002;;;IU)S:(ML;;NW;;;ME)";

    public static WaitHandle Create()
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(Sddl, 1, out var descriptor, out _)) throw new Win32Exception();
        try {
            var attributes = new SECURITY_ATTRIBUTES {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = descriptor
            };
            var handle = CreateEvent(ref attributes, false, false, Name);
            if (handle.IsInvalid) throw new Win32Exception();
            return new NativeWaitHandle(handle);
        }
        finally {
            LocalFree(descriptor);
        }
    }

    /// <summary>Asks the running EdgeLink to show its window. False if none is running.</summary>
    public static bool TrySignal()
    {
        using var handle = OpenEvent(EVENT_MODIFY_STATE, false, Name);
        return !handle.IsInvalid && SetEvent(handle);
    }

    private sealed class NativeWaitHandle : WaitHandle {
        public NativeWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }
}
