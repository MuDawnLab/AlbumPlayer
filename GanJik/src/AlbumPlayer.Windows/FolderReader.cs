using System.ComponentModel;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using Microsoft.Win32.SafeHandles;

namespace AlbumPlayer.Windows;

/// <summary>
/// Reads what is right inside one folder: names, sizes and times, in one pass, without opening any file and
/// without looking inside any subfolder (their files are never counted). On NTFS the same pass also gives each
/// file's number, which is how a renamed or moved file is recognized later.
/// May take seconds on a sleeping drive: never called on the screen thread.
/// </summary>
public static unsafe partial class FolderReader {
    const uint FILE_LIST_DIRECTORY = 1, FILE_SHARE_ALL = 7, OPEN_EXISTING = 3, FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    public const uint AttributeHidden = 0x2, AttributeSystem = 0x4, AttributeDirectory = 0x10, AttributeReparse = 0x400,
        AttributeOffline = 0x1000, AttributeRecallOnOpen = 0x40000, AttributeRecallOnDataAccess = 0x400000;
    const int FileIdBothDirectoryInfo = 10, FileIdBothDirectoryRestartInfo = 11, FileCaseSensitiveInfo = 23;
    const int ERROR_NO_MORE_FILES = 18, ERROR_FILE_NOT_FOUND = 2, ERROR_PATH_NOT_FOUND = 3, ERROR_ACCESS_DENIED = 5,
        ERROR_INVALID_PARAMETER = 87, ERROR_NOT_SUPPORTED = 50, ERROR_INVALID_FUNCTION = 1, ERROR_NOT_READY = 21;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(SafeFileHandle file, int kind, void* into, uint size);

    // Packed by 4: the three times are pairs of 32-bit numbers in Windows' layout and start right after the attributes.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct WIN32_FIND_DATA {
        public uint Attributes;
        public long CreationTime, LastAccessTime, LastWriteTime;
        public uint SizeHigh, SizeLow, Reserved0, Reserved1;
        public fixed char FileName[260];
        public fixed char AlternateName[14];
    }
    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint FindFirstFileEx(string pattern, int infoLevel, WIN32_FIND_DATA* data, int searchOp, nint filter, uint flags);
    [LibraryImport("kernel32.dll", EntryPoint = "FindNextFileW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindNextFile(nint find, WIN32_FIND_DATA* data);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool FindClose(nint find);

    /// <summary>One entry of a folder as the disk gave it.</summary>
    public readonly record struct RawEntry(string Name, uint Attributes, long Size, long ModifiedFt, long CreatedFt, ulong FileId, uint ReparseTag = 0) {
        public bool IsFolder => (Attributes & AttributeDirectory) != 0;
        public bool IsHidden => (Attributes & AttributeHidden) != 0;
        public bool IsSystem => (Attributes & AttributeSystem) != 0;
        /// <summary>A junction or a symbolic link: it can point back up and never end, so it is never gone into.
        /// (A OneDrive folder is a reparse point of another kind and is a real folder.)</summary>
        public bool IsLink => (Attributes & AttributeReparse) != 0 && (ReparseTag == 0xA0000003 || ReparseTag == 0xA000000C);
        /// <summary>A file kept in the cloud only: reading it would download it.</summary>
        public bool IsCloudOnly => (Attributes & (AttributeOffline | AttributeRecallOnOpen | AttributeRecallOnDataAccess)) != 0;
    }

    static string Long(string path) {
        // Paths past 260 characters need the long form; short ones are left as they are.
        if (path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    static Exception Failure(int error, string path) => error switch {
        ERROR_FILE_NOT_FOUND or ERROR_PATH_NOT_FOUND => new DirectoryNotFoundException(path),
        ERROR_ACCESS_DENIED => new UnauthorizedAccessException(path),
        ERROR_NOT_READY => new DriveNotFoundException(path),
        _ => new IOException(new Win32Exception(error).Message + " (" + path + ")", error),
    };

    /// <summary>Every entry right inside a folder ("." and ".." left out), and whether Windows was told to tell
    /// names apart by case there. Throws when the folder can't be opened.</summary>
    public static List<RawEntry> ReadRaw(string folder, out bool caseSensitive, CancellationToken stop = default) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(folder);
        caseSensitive = false;
        var entries = new List<RawEntry>(256);
        string root = PathText.TrimEnd(folder);
        using var handle = CreateFile(Long(root), FILE_LIST_DIRECTORY, FILE_SHARE_ALL, 0, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, 0);
        if (handle.IsInvalid) throw Failure(Marshal.GetLastPInvokeError(), folder);

        uint flags = 0;
        if (GetFileInformationByHandleEx(handle, FileCaseSensitiveInfo, &flags, sizeof(uint))) caseSensitive = (flags & 1) != 0;

        const int Size = 256 * 1024;
        byte* buffer = (byte*)NativeMemory.Alloc(Size);
        try {
            int kind = FileIdBothDirectoryRestartInfo;
            while (true) {
                stop.ThrowIfCancellationRequested();
                if (!GetFileInformationByHandleEx(handle, kind, buffer, Size)) {
                    int error = Marshal.GetLastPInvokeError();
                    if (error == ERROR_NO_MORE_FILES) break;
                    // A drive that has no file numbers to give (some network shares, odd file systems): the plain way.
                    if (kind == FileIdBothDirectoryRestartInfo && error is ERROR_INVALID_PARAMETER or ERROR_NOT_SUPPORTED or ERROR_INVALID_FUNCTION)
                        return ReadPlain(root, stop);
                    throw Failure(error, folder);
                }
                kind = FileIdBothDirectoryInfo;
                byte* at = buffer;
                while (true) {
                    uint next = *(uint*)at;
                    int nameBytes = (int)*(uint*)(at + 60);
                    var name = new ReadOnlySpan<char>(at + 104, nameBytes / 2);
                    // For a reparse point the "extended attributes size" field holds its tag instead.
                    if (!(name.Length == 1 && name[0] == '.') && !(name.Length == 2 && name[0] == '.' && name[1] == '.'))
                        entries.Add(new RawEntry(name.ToString(), *(uint*)(at + 56), *(long*)(at + 40), *(long*)(at + 24), *(long*)(at + 8), *(ulong*)(at + 96), *(uint*)(at + 64)));
                    if (next == 0) break;
                    at += next;
                }
            }
        } finally { NativeMemory.Free(buffer); }
        return entries;
    }

    static List<RawEntry> ReadPlain(string root, CancellationToken stop) {
        var entries = new List<RawEntry>(256);
        WIN32_FIND_DATA data;
        const int FindExInfoBasic = 1;
        const uint FIND_FIRST_EX_LARGE_FETCH = 2;
        nint find = FindFirstFileEx(Long(PathText.Join(root, "*")), FindExInfoBasic, &data, 0, 0, FIND_FIRST_EX_LARGE_FETCH);
        if (find == -1) {
            int error = Marshal.GetLastPInvokeError();
            if (error == ERROR_FILE_NOT_FOUND) return entries;
            throw Failure(error, root);
        }
        try {
            do {
                stop.ThrowIfCancellationRequested();
                string name = new(data.FileName);
                if (name is "." or "..") continue;
                entries.Add(new RawEntry(name, data.Attributes, ((long)data.SizeHigh << 32) | data.SizeLow, data.LastWriteTime, data.CreationTime, 0, data.Reserved0));
            } while (FindNextFile(find, &data));
            // "No more files" is the end. Anything else (the share went away mid-way) is a reading that broke off:
            // a part of a folder must never be handed on as the whole of it.
            int ended = Marshal.GetLastPInvokeError();
            if (ended != ERROR_NO_MORE_FILES) throw Failure(ended, root);
        } finally { FindClose(find); }
        return entries;
    }

    /// <summary>
    /// The folder as GanJik lists it: its photos and videos, its subfolders and its subtitle files, each in File
    /// Explorer's name order. Hidden files are left out, as Explorer does by default; subfolders keep their marks
    /// so each place that shows them can decide.
    /// </summary>
    /// <param name="trustFileIds">True on a local NTFS drive: only there are file numbers kept.</param>
    public static FolderListing Read(string folder, bool trustFileIds, CancellationToken stop = default) {
        var raw = ReadRaw(folder, out bool caseSensitive, stop);
        return ListingOf(folder, raw, caseSensitive, trustFileIds);
    }

    /// <summary>The same list from entries that were read already.</summary>
    /// <param name="skipCloudOnly">True where reading a file must never start a download (looking through the whole
    /// computer): files kept in the cloud only are left out.</param>
    public static FolderListing ListingOf(string folder, List<RawEntry> raw, bool caseSensitive, bool trustFileIds, bool skipCloudOnly = false) {
        var files = new List<FileEntry>();
        var folders = new List<SubfolderEntry>();
        var subtitles = new List<string>();
        Dictionary<string, long>? subtitleCreated = null;
        foreach (var entry in raw) {
            if (entry.IsFolder) {
                folders.Add(new SubfolderEntry {
                    Name = entry.Name, ModifiedFt = entry.ModifiedFt, Hidden = entry.IsHidden, System = entry.IsSystem, Link = entry.IsLink,
                });
                continue;
            }
            if (entry.IsHidden || skipCloudOnly && entry.IsCloudOnly) continue;
            var kind = FileKinds.Of(entry.Name);
            if (kind == MediaKind.Subtitle) {
                subtitles.Add(entry.Name);
                (subtitleCreated ??= new(StringComparer.Ordinal))[entry.Name] = entry.Size is > 0 and <= 67108864 ? entry.CreatedFt : -1;
            }
            else if (FileKinds.IsMedia(kind))
                files.Add(new FileEntry {
                    Name = entry.Name, Size = entry.Size, ModifiedFt = entry.ModifiedFt, CreatedFt = entry.CreatedFt,
                    FileId = trustFileIds ? entry.FileId : 0, Kind = kind,
                });
        }
        files.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        folders.Sort((a, b) => NaturalNameComparer.Compare(a.Name, b.Name));
        subtitles.Sort(NaturalNameComparer.Instance);
        return new FolderListing {
            Path = PathText.TrimEnd(folder), Files = files, Folders = folders, Subtitles = subtitles, SubtitleCreated = subtitleCreated,
            CaseSensitive = caseSensitive, ReadUtc = Clock.NowUtc(),
        };
    }

    /// <summary>The names of the folders right inside a folder (for the address bar's lists and typing help),
    /// hidden and system ones left out. Empty when the folder can't be read.</summary>
    public static List<string> Subfolders(string folder, int most = int.MaxValue) {
        var names = new List<string>();
        try {
            foreach (var entry in ReadRaw(folder, out _))
                if (entry.IsFolder && !entry.IsHidden && !entry.IsSystem) names.Add(entry.Name);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return names; }
        names.Sort(NaturalNameComparer.Instance);
        if (names.Count > most) names.RemoveRange(most, names.Count - most);
        return names;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileAttributesW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial uint GetFileAttributes(string path);

    public enum PathKind { Missing, File, Folder }

    /// <summary>Is this path a file, a folder, or not there? One question to the disk (never on the screen thread).</summary>
    public static PathKind KindOf(string path) {
        IoGuard.AssertOffUi();
        SlowDiskSim.Touch(path);
        uint attributes = GetFileAttributes(Long(path));
        if (attributes == 0xFFFFFFFF) return PathKind.Missing;
        return (attributes & AttributeDirectory) != 0 ? PathKind.Folder : PathKind.File;
    }
}
