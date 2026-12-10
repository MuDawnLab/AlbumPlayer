using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32.SafeHandles;

namespace AlbumPlayer.Windows;

/// <summary>
/// The devices the drive letters are on, as Windows' own table of devices has them, and taking one out safely.
///
/// Reading: the handles are opened without any access to what is on the disk (no reading, no writing) and only Windows
/// is asked (which disk a letter is on, what the device above it is), so a sleeping drive stays asleep. It needs no
/// administrator rights (tried on this PC).
///
/// Which devices can be taken out is Windows' own word: the nearest device from the disk upwards that has the
/// "removable" mark, on a disk Windows expects to be taken out. (Whether a drive is "fixed" or "removable" says
/// nothing: external hard disks are "fixed".)
/// </summary>
public static unsafe partial class DriveDevices {
    const uint IOCTL_STORAGE_GET_DEVICE_NUMBER = 0x2D1080, FILE_DEVICE_DISK = 7;
    const uint CM_DEVCAP_REMOVABLE = 4, ORDERLY_REMOVAL = 2, SURPRISE_REMOVAL = 3;
    static readonly Guid DiskInterface = new("53f56307-b6bf-11d0-94f2-00a0c91efb8b");
    static readonly Guid DeviceKeys = new("a45c254e-df1c-4efd-8020-67d146a850e0"), InstanceKeys = new("78c34fc8-104a-4aca-9ea4-524d52996e57");

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Group; public uint Id; }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint how, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, nint overlapped);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_List_SizeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int InterfaceListSize(out uint length, in Guid kind, string? instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_ListW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int InterfaceList(in Guid kind, string? instance, char* buffer, uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_Interface_PropertyW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int InterfaceProperty(string path, in PropertyKey key, out uint type, void* buffer, ref uint size, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int Locate(out uint node, string instance, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial int NodeProperty(uint node, in PropertyKey key, out uint type, void* buffer, ref uint size, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Device_IDW")]
    private static partial int NodeId(uint node, char* buffer, uint length, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Get_Parent")]
    private static partial int Parent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll", EntryPoint = "CM_Request_Device_EjectW")]
    private static partial int RequestEject(uint node, out int veto, char* vetoName, uint length, uint flags);

    static string IdOf(uint node) {
        char* text = stackalloc char[512];
        return NodeId(node, text, 512, 0) == 0 ? new string(text) : "";
    }

    static uint? Number(uint node, uint id) {
        uint value = 0, size = 4;
        return NodeProperty(node, new PropertyKey { Group = DeviceKeys, Id = id }, out _, &value, ref size, 0) == 0 && size == 4 ? value : null;
    }

    static List<string> Interfaces(in Guid kind, string? instance) {
        var found = new List<string>();
        if (InterfaceListSize(out uint length, kind, instance, 0) != 0 || length <= 1) return found;
        char[] text = new char[length];
        fixed (char* at = text) if (InterfaceList(kind, instance, at, length, 0) != 0) return found;
        foreach (string one in new string(text).Split('\0')) if (one.Length > 0) found.Add(one);
        return found;
    }

    // Which disk a volume or a disk is, by Windows' number; null when it is no single disk (or not one at all).
    static uint? DiskNumber(string path) {
        using var device = CreateFile(path, 0, 3, 0, 3, 0, 0);
        if (device.IsInvalid) return null;
        uint* answer = stackalloc uint[3];
        return DeviceIoControl(device, IOCTL_STORAGE_GET_DEVICE_NUMBER, null, 0, answer, 12, out uint got, 0) && got >= 12 && answer[0] == FILE_DEVICE_DISK ? answer[1] : null;
    }

    /// <summary>Every device that has a drive letter on it and that Windows can take out. Not the one Windows runs from.</summary>
    public static IReadOnlyList<DriveDevice> Read() {
        IoGuard.AssertOffUi();
        var letters = new Dictionary<uint, List<string>>();
        foreach (string letter in Volumes.Letters()) {
            if (Volumes.StandsFor(letter) != null || Volumes.KindOf(letter) is not (Volumes.LetterKind.Fixed or Volumes.LetterKind.Removable)) continue;
            if (DiskNumber(@"\\.\" + letter + ":") is { } number) {
                if (!letters.TryGetValue(number, out var list)) letters[number] = list = new List<string>();
                list.Add(letter);
            }
        }
        // Every disk with the devices above it.
        var disks = new List<(List<string> Letters, List<string> Chain, string? Target)>();
        uint size;
        char* text = stackalloc char[512];
        foreach (string path in Interfaces(DiskInterface, null)) {
            if (DiskNumber(path) is not { } number) continue;
            letters.TryGetValue(number, out var own);
            size = 1024;
            if (InterfaceProperty(path, new PropertyKey { Group = InstanceKeys, Id = 256 }, out _, text, ref size, 0) != 0) continue;
            string instance = new(text);
            if (Locate(out uint disk, instance, 0) != 0) continue;
            var chain = new List<string>();
            string? target = null;
            bool expected = Number(disk, 33) is ORDERLY_REMOVAL or SURPRISE_REMOVAL;
            uint node = disk;
            for (int up = 0; up < 24; up++) {
                string id = IdOf(node);
                chain.Add(id);
                if (expected && target == null && id.Length > 0 && Number(node, 17) is { } marks && (marks & CM_DEVCAP_REMOVABLE) != 0) target = id;
                if (Parent(out uint above, node, 0) != 0) break;
                node = above;
            }
            disks.Add((own ?? [], chain, target));
        }
        string system = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var result = new List<DriveDevice>();
        foreach (var (own, chain, target) in disks) {
            if (target == null || own.Count == 0 || result.Any(d => d.Id == target)) continue;
            // Everything that goes with it: every disk that hangs under the same device.
            var along = disks.Where(d => d.Chain.Contains(target, StringComparer.OrdinalIgnoreCase)).SelectMany(d => d.Letters).Distinct().Order(StringComparer.Ordinal).ToList();
            if (along.Any(l => system.StartsWith(l, StringComparison.OrdinalIgnoreCase))) continue;
            result.Add(Describe(new DriveDevice { Id = target, Letters = along }, chain));
        }
        return result.OrderBy(d => d.Letters[0], StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Set by the program itself at its start, and by nothing else: without it Windows is never asked to take a
    /// device out, so no check or test can do it by mistake.
    /// </summary>
    public static bool RealEjectAllowed { get; set; }

    /// <summary>Asks Windows to take the device out. Windows refuses when something still uses it; nothing is forced.
    /// Only its "yes" counts as done. May take seconds: never on the screen thread.</summary>
    public static EjectAnswer Eject(DriveDevice device) {
        IoGuard.AssertOffUi();
        if (!RealEjectAllowed) throw new InvalidOperationException("taking a real device out is not allowed here");
        // Looked up anew: it must still be there, with the same drives on it.
        var now = Read().FirstOrDefault(d => string.Equals(d.Id, device.Id, StringComparison.OrdinalIgnoreCase));
        if (now == null || !now.Letters.SequenceEqual(device.Letters)) return EjectAnswer.Changed;
        if (Locate(out uint node, device.Id, 0) != 0) return EjectAnswer.Changed;
        char* name = stackalloc char[261];
        int answer = RequestEject(node, out int veto, name, 260, 0);
        if (answer == 0 && veto == 0) return EjectAnswer.Done;
        if (answer == 0x33 || veto == 12) return EjectAnswer.NoRights;
        // What uses it: a program, a service, an open file, a driver with something open on it.
        return veto is 1 or 2 or 3 or 4 or 5 or 6 ? EjectAnswer.InUse : EjectAnswer.Refused;
    }
}
