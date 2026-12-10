using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32.SafeHandles;

namespace AlbumPlayer.Windows;

/// <summary>A drive's temperature in Celsius, read from Windows without administrator rights when the drive supports it.</summary>
public sealed record DriveTemp(int CurrentC, int WarningC);

public static unsafe partial class DriveDevices {
    const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;
    const uint StorageDeviceTemperatureProperty = 50;
    const uint PropertyStandardQuery = 0;
    const uint GENERIC_READ = 0x80000000;
    const uint FILE_SHARE_ALL = 7; // READ | WRITE | DELETE
    const uint OPEN_EXISTING = 3;
    const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
    const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;

    [StructLayout(LayoutKind.Sequential)]
    struct StoragePropertyQuery {
        public uint PropertyId;
        public uint QueryType;
        public uint AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StorageTemperatureInfo {
        public ushort Index;
        public short Temperature;
        public short OverThreshold;
        public short UnderThreshold;
        public byte OverThresholdChangable;
        public byte UnderThresholdChangable;
        public byte EventGenerated;
        public byte Reserved0;
        public uint Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct StorageTemperatureDataDescriptor {
        public uint Version;
        public uint Size;
        public short CriticalTemperature;
        public short WarningTemperature;
        public ushort InfoCount;
        public ushort Reserved0;
        public uint Reserved1a;
        public uint Reserved1b;
        public StorageTemperatureInfo First;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadFile(SafeFileHandle file, void* buffer, uint toRead, out uint read, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFilePointerEx(SafeFileHandle file, long distance, out long position, uint method);

    /// <summary>
    /// Asks Windows for a drive's temperature without administrator rights (IOCTL_STORAGE_QUERY_PROPERTY,
    /// StorageDeviceTemperatureProperty). Internal NVMe/SATA drives whose Windows driver exposes it answer; most USB
    /// external drives do not and return null. Never throws. Only call for a drive that is already awake (e.g., right
    /// after transferring a file).
    /// </summary>
    public static DriveTemp? ReadTemperature(string path) {
        if (string.IsNullOrEmpty(path)) return null;
        string? letter = LetterOf(path);
        if (letter == null) return null;
        try {
            // Access = 0: asks Windows' storage driver without opening the disk for read/write (no admin required).
            using var handle = CreateFile(@"\\.\" + letter + ":", 0, 3, 0, OPEN_EXISTING, 0, 0);
            if (handle.IsInvalid) return null;
            var query = new StoragePropertyQuery {
                PropertyId = StorageDeviceTemperatureProperty,
                QueryType = PropertyStandardQuery,
            };
            // Room for header (24 bytes) + up to 8 sensors (8 * 16 = 128 bytes).
            byte* buf = stackalloc byte[256];
            if (!DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, &query, (uint)sizeof(StoragePropertyQuery), buf, 256, out uint got, 0))
                return null;
            if (got < (uint)sizeof(StorageTemperatureDataDescriptor)) return null;
            var desc = *(StorageTemperatureDataDescriptor*)buf;
            if (desc.InfoCount == 0) return null;
            int temp = desc.First.Temperature;
            if (temp < 10 || temp > 120) return null;
            int warn = desc.WarningTemperature is >= 30 and <= 120 ? desc.WarningTemperature : 0;
            return new DriveTemp(temp, warn);
        } catch (Exception) { return null; }
    }

    static string? LetterOf(string path) {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0])) return char.ToUpperInvariant(path[0]).ToString();
        if (path.Length == 1 && char.IsAsciiLetter(path[0])) return char.ToUpperInvariant(path[0]).ToString();
        return null;
    }

    /// <summary>
    /// Blinks a drive's activity LED by doing short, read-only, unbuffered reads (FILE_FLAG_NO_BUFFERING) followed by
    /// short pauses, for up to ~8 seconds or until cancelled. Never writes anything to the drive.
    /// Returns true if at least one unbuffered read ran, false if no readable file was found on the drive.
    /// </summary>
    public static bool Blink(IReadOnlyList<string> letters, IEnumerable<string>? hintFiles, CancellationToken stop) {
        IoGuard.AssertOffUi();
        string? target = PickReadableFile(letters, hintFiles, stop);
        if (target == null) return false;
        const uint Chunk = 65536; // 64 KB, aligned to 4 KB physical sectors
        void* buffer = NativeMemory.AlignedAlloc(Chunk, 4096);
        try {
            long length;
            try { length = new FileInfo(target).Length; } catch (Exception) { return false; }
            bool didAny = false;
            // ~10 rhythmic pulses (~300 ms reading, ~450 ms resting) over ~7.5 seconds.
            for (int pulse = 0; pulse < 10 && !stop.IsCancellationRequested; pulse++) {
                using (var handle = CreateFile(target, GENERIC_READ, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING | FILE_FLAG_SEQUENTIAL_SCAN, 0)) {
                    if (handle.IsInvalid) break;
                    long pulseEnd = Environment.TickCount64 + 280;
                    long offset = 0;
                    long maxAligned = Math.Max(0, (length / Chunk) * Chunk);
                    while (!stop.IsCancellationRequested && Environment.TickCount64 < pulseEnd) {
                        if (maxAligned > 0) {
                            SetFilePointerEx(handle, offset, out _, 0);
                            offset = (offset + Chunk) % Math.Max(Chunk, maxAligned);
                        } else {
                            SetFilePointerEx(handle, 0, out _, 0);
                        }
                        if (!ReadFile(handle, buffer, Chunk, out uint got, 0) || got == 0) break;
                        didAny = true;
                        // Keep each pulse gentle while clearly lighting the activity LED.
                        Thread.Sleep(25);
                    }
                }
                if (stop.IsCancellationRequested) break;
                // Wait ~450 ms between pulses (LED off), checking cancellation promptly.
                for (int waited = 0; waited < 450 && !stop.IsCancellationRequested; waited += 50) Thread.Sleep(50);
            }
            return didAny;
        } finally {
            NativeMemory.AlignedFree(buffer);
        }
    }

    // Finds one readable existing file on the drive without walking deep or writing anything.
    static string? PickReadableFile(IReadOnlyList<string> letters, IEnumerable<string>? hintFiles, CancellationToken stop) {
        if (hintFiles != null) {
            foreach (string path in hintFiles) {
                if (stop.IsCancellationRequested) return null;
                if (IsReadableCandidate(path)) return path;
            }
        }
        foreach (string letter in letters) {
            if (stop.IsCancellationRequested) return null;
            string root = letter + @":\";
            if (!Directory.Exists(root)) continue;
            // First check root files, then one level of subdirectories (skipping system/hidden folders).
            string? found = FirstFileIn(root, stop);
            if (found != null) return found;
            try {
                int dirsChecked = 0;
                foreach (string dir in Directory.EnumerateDirectories(root)) {
                    if (stop.IsCancellationRequested || ++dirsChecked > 30) break;
                    try {
                        var attrs = File.GetAttributes(dir);
                        if ((attrs & (FileAttributes.System | FileAttributes.Hidden | FileAttributes.ReparsePoint)) != 0) continue;
                    } catch (Exception) { continue; }
                    found = FirstFileIn(dir, stop);
                    if (found != null) return found;
                }
            } catch (Exception) { }
        }
        return null;
    }

    static string? FirstFileIn(string folder, CancellationToken stop) {
        try {
            string? fallback = null;
            int checkedCount = 0;
            foreach (string file in Directory.EnumerateFiles(folder)) {
                if (stop.IsCancellationRequested || ++checkedCount > 40) break;
                try {
                    var info = new FileInfo(file);
                    if (info.Length >= 65536 && IsReadableCandidate(file)) return file;
                    if (fallback == null && info.Length > 0 && IsReadableCandidate(file)) fallback = file;
                } catch (Exception) { }
            }
            return fallback;
        } catch (Exception) { return null; }
    }

    static bool IsReadableCandidate(string path) {
        try {
            if (!File.Exists(path)) return false;
            using var handle = CreateFile(path, GENERIC_READ, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING, 0);
            return !handle.IsInvalid;
        } catch (Exception) { return false; }
    }
}
