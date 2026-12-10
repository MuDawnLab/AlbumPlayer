using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

// How a USB drive is connected, as the hub (or the computer) it is plugged into says. The hub is asked, not the
// drive: a sleeping drive stays asleep. No access is asked for and no administrator rights are needed (tried on this
// PC, with one drive connected fast and two connected slowly).
public static unsafe partial class DriveDevices {
    const uint IOCTL_USB_CONNECTION_V2 = 0x22045C, IOCTL_USB_CONNECTION_EX = 0x220448;
    const uint OPERATES_FAST = 1, CAN_BE_FAST = 2;
    static readonly Guid HubInterface = new("f18a0e88-c30c-11d0-8815-00a0c906bed8");

    static DriveDevice Describe(DriveDevice device, List<string> chain) {
        try { return device with { Speed = SpeedOf(chain) }; } catch (Exception problem) { ErrorLog.Quiet(problem); return device; }
    }

    static ConnectionSpeed SpeedOf(List<string> chain) {
        // The USB device the disk is in: not one part of it, and what is above it is the hub it is plugged into.
        int at = chain.FindIndex(id => id.StartsWith(@"USB\VID_", StringComparison.OrdinalIgnoreCase) && !id.Contains("&MI_", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 1 >= chain.Count) return ConnectionSpeed.Unknown;
        if (!Ids(chain[at], out ushort vendor, out ushort product)) return ConnectionSpeed.Unknown;
        if (Locate(out uint node, chain[at], 0) != 0 || Number(node, 30) is not { } port || port == 0) return ConnectionSpeed.Unknown;
        foreach (string hub in Interfaces(HubInterface, chain[at + 1])) {
            using var handle = CreateFile(hub, 0, 3, 0, 3, 0, 0);
            if (handle.IsInvalid) continue;
            // What the hub has at that port must be this very kind of device, and connected: otherwise its numbers are
            // some other device's and nothing is said.
            byte[] known = new byte[35 + 24 * 30];
            fixed (byte* data = known) {
                *(uint*)data = port;
                if (!DeviceIoControl(handle, IOCTL_USB_CONNECTION_EX, data, (uint)known.Length, data, (uint)known.Length, out uint got, 0) || got < 35) continue;
                if (*(ushort*)(data + 12) != vendor || *(ushort*)(data + 14) != product || *(uint*)(data + 31) != 1) continue;
            }
            uint* connection = stackalloc uint[4];
            connection[0] = port; connection[1] = 16; connection[2] = 4 /* USB 3 */; connection[3] = 0;
            if (!DeviceIoControl(handle, IOCTL_USB_CONNECTION_V2, connection, 16, connection, 16, out uint size, 0) || size < 16) return ConnectionSpeed.Unknown;
            return Meaning(connection[3]);
        }
        return ConnectionSpeed.Unknown;
    }

    /// <summary>Fast: it runs at USB 3 speed. Slow: it could, and does not. A device that can't is not called slow.</summary>
    internal static ConnectionSpeed Meaning(uint flags) =>
        (flags & OPERATES_FAST) != 0 ? ConnectionSpeed.Fast : (flags & CAN_BE_FAST) != 0 ? ConnectionSpeed.Slow : ConnectionSpeed.Unknown;

    /// <summary>"USB\VID_1058&amp;PID_2626\…": the maker and the model.</summary>
    internal static bool Ids(string id, out ushort vendor, out ushort product) {
        vendor = product = 0;
        var hex = System.Globalization.NumberStyles.HexNumber;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        int v = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase), p = id.IndexOf("PID_", StringComparison.OrdinalIgnoreCase);
        return v >= 0 && p >= 0 && v + 8 <= id.Length && p + 8 <= id.Length &&
            ushort.TryParse(id.AsSpan(v + 4, 4), hex, culture, out vendor) && ushort.TryParse(id.AsSpan(p + 4, 4), hex, culture, out product);
    }
}
