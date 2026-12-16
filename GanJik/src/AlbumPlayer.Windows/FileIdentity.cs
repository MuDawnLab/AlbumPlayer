using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32.SafeHandles;

namespace AlbumPlayer.Windows;

/// <summary>What a file is at one moment, read from one open handle: its size, its times exactly as Windows keeps
/// them, the serial number of its volume and its number on that volume.</summary>
public readonly record struct FileStamp(long Size, long ModifiedFt, long CreatedFt, uint VolumeSerial, ulong FileId, uint Attributes, uint Links) {
    public FileFacts Facts => new(Size, ModifiedFt, CreatedFt, FileId);
    public bool Matches(FileFacts expected) => !IsFolder && Size == expected.Size && ModifiedFt == expected.ModifiedFt &&
        (expected.FileId != 0 ? FileId == expected.FileId : expected.CreatedFt == 0 || CreatedFt == expected.CreatedFt);
    public bool Matches(FileStamp expected) => VolumeSerial == expected.VolumeSerial && Matches(expected.Facts);
    public bool IsFolder => (Attributes & 0x10) != 0;
    public bool IsReadOnly => (Attributes & 0x1) != 0;
    /// <summary>A link, or a cloud file (OneDrive keeps this mark on files that are here too).</summary>
    public bool IsReparse => (Attributes & 0x400) != 0;
}

/// <summary>What became of an original that was to be deleted after its copy arrived.</summary>
public enum Gone {
    Deleted,
    /// <summary>It is no longer the file that was copied. Nothing was changed.</summary>
    Changed,
    /// <summary>It could not be looked at and deleted in one go (in use, a path Windows won't open this way).
    /// Nothing was changed.</summary>
    Unsure,
}

/// <summary>
/// Telling one file from another, for moving files safely (the old app's OriginalLocator, the part that asks
/// Windows). A file's number stays with it through renames and moves inside its volume, but only local NTFS
/// drives hand out numbers that last: everywhere else the number counts as "not known" (0).
/// Everything here may wait for a sleeping drive: never on the screen thread.
/// </summary>
public static unsafe partial class FileIdentity {
    [StructLayout(LayoutKind.Sequential)]
    struct BY_HANDLE_FILE_INFORMATION {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        public uint Volume, SizeHigh, SizeLow, Links, IdHigh, IdLow;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct FILE_ID_DESCRIPTOR {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public int Type;
        [FieldOffset(8)] public ulong Id;
    }

    const uint DELETE = 0x00010000, FILE_READ_ATTRIBUTES = 0x80, GENERIC_READ = 0x80000000;
    const uint FILE_SHARE_READ = 1, FILE_SHARE_ALL = 7, OPEN_EXISTING = 3;
    const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000, FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000,
        FILE_FLAG_NO_BUFFERING = 0x20000000, FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    const int FileDispositionInfo = 4;
    const uint DRIVE_REMOVABLE = 2, DRIVE_FIXED = 3;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(SafeFileHandle file, BY_HANDLE_FILE_INFORMATION* info);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetFileInformationByHandle(SafeFileHandle file, int kind, void* info, uint size);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeFileHandle OpenFileById(SafeFileHandle volume, FILE_ID_DESCRIPTOR* id, uint access, uint share, nint security, uint flags);
    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* buffer, uint size, uint flags);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadFile(SafeFileHandle file, void* data, uint count, out uint read, nint overlapped);
    [LibraryImport("kernel32.dll")] private static partial nint VirtualAlloc(nint address, nuint size, uint type, uint protect);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool VirtualFree(nint address, nuint size, uint type);
    [LibraryImport("kernel32.dll")] private static partial uint SetThreadExecutionState(uint flags);

    static string Long(string path) {
        if (path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    static FileStamp StampOf(in BY_HANDLE_FILE_INFORMATION info) => new(
        ((long)info.SizeHigh << 32) | info.SizeLow,
        ((long)info.WrittenHigh << 32) | info.WrittenLow,
        ((long)info.CreatedHigh << 32) | info.CreatedLow,
        info.Volume, ((ulong)info.IdHigh << 32) | info.IdLow, info.Attributes, info.Links);

    /// <summary>The stamp of a file that is already open: the very file whose bytes are being read.</summary>
    public static FileStamp? Read(SafeFileHandle file) {
        BY_HANDLE_FILE_INFORMATION info;
        return GetFileInformationByHandle(file, &info) ? StampOf(info) : null;
    }

    // FILE_RENAME_INFO names the destination and never replaces it. Check and rename the same handle
    // so a different file cannot take the source name between the two operations.
    public static void RenameChecked(string path, string to, FileStamp expected) {
        IoGuard.AssertOffUi();
        using var handle = CreateFile(Long(path), DELETE | FILE_READ_ATTRIBUTES, FILE_SHARE_READ, 0, OPEN_EXISTING,
            FILE_FLAG_OPEN_REPARSE_POINT, 0);
        if (handle.IsInvalid) throw new IOException(new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()).Message);
        if (Read(handle) is not { } now || !now.Matches(expected)) throw new IOException(FileTexts.DifferentFile.Now);
        string target = Long(Path.GetFullPath(to));
        int offset = 2 * IntPtr.Size;
        byte[] info = new byte[offset + sizeof(uint) + (target.Length + 1) * sizeof(char)];
        fixed (byte* p = info) {
            *(uint*)(p + offset) = (uint)(target.Length * sizeof(char));
            target.AsSpan().CopyTo(new Span<char>(p + offset + sizeof(uint), target.Length));
            if (!SetFileInformationByHandle(handle, 3, p, (uint)info.Length))
                throw new IOException(new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError()).Message);
        }
    }

    /// <summary>The stamp of the file or folder at a path, or null when it is not there or can't be opened.
    /// Nothing about it is changed and nobody else is kept from using it.</summary>
    public static FileStamp? Of(string path) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        try {
            using var file = CreateFile(Long(path), FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
            return file.IsInvalid ? null : Read(file);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>
    /// True only when Windows itself says that the folder is there and has no file of that name. False for everything
    /// else: the file is there, it can't be opened, its folder or its drive is not there (a drive that came loose in
    /// this very moment answers like that). Asked in one go, so nothing can change between two looks.
    /// </summary>
    public static bool CertainlyGone(string path) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        const int ERROR_FILE_NOT_FOUND = 2;
        using var file = CreateFile(Long(path), FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
        return file.IsInvalid && Marshal.GetLastPInvokeError() == ERROR_FILE_NOT_FOUND;
    }

    /// <summary>True when Windows says that there is nothing of this name: the folder has no such file, or the folder
    /// itself is not there. (A drive that came loose in this moment may answer like that too: the caller makes sure of
    /// the drive.) False for anything else, such as a file that can't be opened.</summary>
    public static bool NothingAt(string path) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        const int ERROR_FILE_NOT_FOUND = 2, ERROR_PATH_NOT_FOUND = 3;
        using var file = CreateFile(Long(path), FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
        return file.IsInvalid && Marshal.GetLastPInvokeError() is ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND;
    }

    /// <summary>
    /// Do file numbers last on the drive this path is on? Only on a fixed or removable local drive formatted as
    /// NTFS. A network drive may call itself NTFS and still hand out numbers that don't stay; exFAT and FAT32 make
    /// theirs up.
    /// </summary>
    public static bool IdsTrusted(string path) {
        IoGuard.AssertOffUi();
        try {
            string? letter = VolumeTable.LetterOf(path);
            if (letter == null) return false;
            string root = letter + @":\";
            uint type = Native.GetDriveType(root);
            if (type != DRIVE_FIXED && type != DRIVE_REMOVABLE) return false;
            char* name = stackalloc char[261];
            char* fileSystem = stackalloc char[261];
            if (!Native.GetVolumeInformation(root, name, 261, out _, out _, out _, fileSystem, 261)) return false;
            return string.Equals(new string(fileSystem), "NTFS", StringComparison.OrdinalIgnoreCase);
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return false; }
    }

    /// <summary>
    /// Do these two paths lead to the very same folder (through a share of this computer, say)? Both are opened and
    /// the numbers Windows gives the two folders are compared, at this one moment. False when either can't be asked
    /// or gives no number: then nothing is concluded.
    /// </summary>
    public static bool SameFolder(string a, string b) {
        if (Of(a) is not { IsFolder: true } one || Of(b) is not { IsFolder: true } other) return false;
        return one.VolumeSerial != 0 && one.FileId != 0 && one.VolumeSerial == other.VolumeSerial && one.FileId == other.FileId;
    }

    /// <summary>The serial number of the volume a folder is on, or 0 when it can't be asked (not plugged in).</summary>
    public static uint VolumeSerialOf(string folder) => Of(folder)?.VolumeSerial ?? 0;

    /// <summary>
    /// Deletes the file if it is still the one that was copied: same size, same time and, where known, the same
    /// file number on the same volume. It is looked at and deleted through one open handle that lets nobody write,
    /// rename or delete it meanwhile, so nothing can take its place between the look and the delete.
    /// </summary>
    /// <param name="fileId">0 when the file's number is not known (a drive whose numbers don't last).</param>
    public static Gone DeleteIfSame(string path, long size, long modifiedFt, uint volumeSerial, ulong fileId) {
        IoGuard.AssertOffUi();
        try {
            using var file = CreateFile(Long(path), DELETE | FILE_READ_ATTRIBUTES, FILE_SHARE_READ, 0, OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT, 0);
            if (file.IsInvalid) return Gone.Unsure;
            if (Read(file) is not { } now) return Gone.Unsure;
            if (now.IsFolder) return Gone.Changed;
            // A link, or a cloud file: its size can't be read this way, so it is left to the careful way.
            if (now.IsReparse) return Gone.Unsure;
            if (now.Size != size || now.ModifiedFt != modifiedFt) return Gone.Changed;
            if (fileId != 0 && (now.VolumeSerial != volumeSerial || now.FileId != fileId)) return Gone.Changed;
            // Windows refuses to delete a read-only file this way; the mark is taken off first.
            if (now.IsReadOnly) File.SetAttributes(path, (FileAttributes)now.Attributes & ~FileAttributes.ReadOnly);
            byte yes = 1;
            if (SetFileInformationByHandle(file, FileDispositionInfo, &yes, 1)) return Gone.Deleted;
            // Not deleted after all: it gets its read-only mark back.
            if (now.IsReadOnly) { try { File.SetAttributes(path, (FileAttributes)now.Attributes); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } }
            return Gone.Unsure;
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return Gone.Unsure; }
    }

    /// <summary>
    /// Where the file with this number is now on the volume a folder is on, or null. The volume must be the one
    /// with this serial number, and the file must have been made at the same moment (a number is used again once
    /// its file is deleted). A file in the Recycle Bin does not count.
    /// </summary>
    public static string? PathById(string anyFolderOnVolume, uint volumeSerial, ulong fileId, long createdFt) {
        IoGuard.AssertOffUi();
        if (fileId == 0) return null;
        string? letter = VolumeTable.LetterOf(anyFolderOnVolume);
        if (letter == null) return null;
        try {
            using var volume = CreateFile(letter + @":\", 0, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
            if (volume.IsInvalid || Read(volume) is not { } root || root.VolumeSerial != volumeSerial) return null;
            var id = new FILE_ID_DESCRIPTOR { Size = 24, Type = 0, Id = fileId };
            using var file = OpenFileById(volume, &id, FILE_READ_ATTRIBUTES, FILE_SHARE_ALL, 0, FILE_FLAG_BACKUP_SEMANTICS);
            if (file.IsInvalid || Read(file) is not { } found) return null;
            if (found.FileId != fileId || found.VolumeSerial != volumeSerial || found.CreatedFt != createdFt || found.IsFolder) return null;
            const int Most = 32768;
            char[] buffer = new char[Most];
            uint length;
            fixed (char* text = buffer) length = GetFinalPathNameByHandle(file, text, Most, 0);
            if (length == 0 || length >= Most) return null;
            string path = new(buffer, 0, (int)length);
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
            foreach (string part in path.Split('\\'))
                if (string.Equals(part, "$Recycle.Bin", StringComparison.OrdinalIgnoreCase)) return null;
            return File.Exists(path) ? path : null;
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct STORAGE_PROPERTY_QUERY { public int PropertyId, QueryType; public byte Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct DEVICE_SEEK_PENALTY_DESCRIPTOR { public uint Version, Size; public byte IncursSeekPenalty; }
    const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
    const int StorageDeviceSeekPenaltyProperty = 7;
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputSize, void* output, uint outputSize, out uint returned, nint overlapped);

    static readonly Dictionary<string, bool?> seekByLetter = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when the drive a path is on reads without seeking (an SSD), false when it seeks (a spinning disk), null
    /// when that can't be told (a network folder, a drive that doesn't say). Windows' own answer (what Defragment and
    /// Optimize Drives asks); no rights are needed. Asked once a drive letter in a run.
    /// </summary>
    public static bool? NoSeekPenalty(string path) {
        IoGuard.AssertOffUi();
        string? letter = VolumeTable.LetterOf(path);
        if (letter == null) return null;
        lock (seekByLetter) if (seekByLetter.TryGetValue(letter, out var known)) return known;
        bool? answer = null;
        try {
            using var volume = CreateFile(@"\\.\" + letter + ":", 0, FILE_SHARE_ALL, 0, OPEN_EXISTING, 0, 0);
            if (!volume.IsInvalid) {
                var query = new STORAGE_PROPERTY_QUERY { PropertyId = StorageDeviceSeekPenaltyProperty, QueryType = 0 };
                var result = new DEVICE_SEEK_PENALTY_DESCRIPTOR();
                if (DeviceIoControl(volume, IOCTL_STORAGE_QUERY_PROPERTY, &query, (uint)sizeof(STORAGE_PROPERTY_QUERY), &result, (uint)sizeof(DEVICE_SEEK_PENALTY_DESCRIPTOR), out uint got, 0)
                    && got >= 9 && result.Size >= 9)
                    answer = result.IncursSeekPenalty == 0;
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { }
        lock (seekByLetter) seekByLetter[letter] = answer;
        return answer;
    }

    /// <summary>How many bytes a drive still has room for, or -1 when it can't be asked.</summary>
    public static long FreeBytes(string folder) {
        IoGuard.AssertOffUi();
        try {
            string? root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (string.IsNullOrEmpty(root)) return -1;
            if (!root.EndsWith('\\')) root += "\\";
            return Native.GetDiskFreeSpaceEx(root, out ulong free, out _, out _) ? (long)free : -1;
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); return -1; }
    }

    /// <summary>
    /// Reads a file past Windows' own memory of what was just written to it (no buffering), so what comes back is
    /// what the drive really holds. Used to compare a finished copy with its original.
    /// </summary>
    public sealed class RawReader : IDisposable {
        readonly SafeFileHandle file;
        nint memory;
        readonly int size;

        RawReader(SafeFileHandle file, nint memory, int size) { this.file = file; this.memory = memory; this.size = size; }

        /// <summary>Null when this drive can't be read that way.</summary>
        public static RawReader? Open(string path, int blockBytes) {
            IoGuard.AssertOffUi();
            var file = CreateFile(Long(path), GENERIC_READ, FILE_SHARE_READ, 0, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING | FILE_FLAG_SEQUENTIAL_SCAN, 0);
            if (file.IsInvalid) { file.Dispose(); return null; }
            // Memory from VirtualAlloc starts on a page, which is what unbuffered reading asks for.
            nint memory = VirtualAlloc(0, (nuint)blockBytes, 0x3000, 0x04);
            if (memory == 0) { file.Dispose(); return null; }
            return new RawReader(file, memory, blockBytes);
        }

        /// <summary>Reads the next block (always asked for whole: a multiple of any sector size; only the end of
        /// the file gives less). Returns how many bytes came, or -1 when the drive refused.</summary>
        public int Read(byte[] into) {
            if (!ReadFile(file, (void*)memory, (uint)size, out uint read, 0)) return -1;
            Marshal.Copy(memory, into, 0, (int)Math.Min(read, (uint)into.Length));
            return (int)read;
        }

        public void Dispose() {
            file.Dispose();
            if (memory != 0) { VirtualFree(memory, 0, 0x8000); memory = 0; }
        }
    }

    /// <summary>
    /// Wakes the drive a file is on by reading one small block of it past Windows' memory of the file (no buffering), at a place
    /// picked by chance so that the drive's own small memory is not likely to have it either: only a disk that turns can answer. Read
    /// only: nothing is written, and the file is let go of at once (it stays free to be read, written, renamed and deleted meanwhile).
    /// False when it could not be read (not there, taken out, refused). <paramref name="fileOnly"/>: it was only this file that could
    /// not be opened (not there any more, held by another program, refused); the drive itself answered.
    /// </summary>
    public static bool WakeRead(string path, out bool fileOnly) {
        IoGuard.AssertOffUi();
        const int Block = 4096;
        const uint FILE_FLAG_RANDOM_ACCESS = 0x10000000;
        const int ERROR_FILE_NOT_FOUND = 2, ERROR_ACCESS_DENIED = 5, ERROR_SHARING_VIOLATION = 32, ERROR_LOCK_VIOLATION = 33;
        fileOnly = false;
        nint memory = 0;
        try {
            using var file = CreateFile(Long(path), GENERIC_READ, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_NO_BUFFERING | FILE_FLAG_RANDOM_ACCESS, 0);
            if (file.IsInvalid) {
                fileOnly = Marshal.GetLastPInvokeError() is ERROR_FILE_NOT_FOUND or ERROR_ACCESS_DENIED or ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION;
                return false;
            }
            BY_HANDLE_FILE_INFORMATION info;
            if (!GetFileInformationByHandle(file, &info)) return false;
            long size = ((long)info.SizeHigh << 32) | info.SizeLow;
            // (A block that starts on a multiple of 4 KB: what unbuffered reading asks for on any drive.)
            long blocks = size / Block;
            long at = blocks > 1 ? Random.Shared.NextInt64(blocks) * Block : 0;
            memory = VirtualAlloc(0, Block, 0x3000, 0x04);
            if (memory == 0) return false;
            var place = new NativeOverlapped { OffsetLow = (int)(at & 0xFFFFFFFF), OffsetHigh = (int)(at >> 32) };
            return ReadFile(file, (void*)memory, Block, out _, (nint)(&place));
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
        finally { if (memory != 0) VirtualFree(memory, 0, 0x8000); }
    }

    /// <summary>While files are being sent the computer must not go to sleep. Asked for by the thread that sends
    /// (the wish belongs to the thread and ends with it).</summary>
    public static void KeepAwake(bool on) {
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;
        try { SetThreadExecutionState(on ? ES_CONTINUOUS | ES_SYSTEM_REQUIRED : ES_CONTINUOUS); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
    }
}
