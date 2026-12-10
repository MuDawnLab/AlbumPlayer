using System.Runtime.InteropServices;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// One drive's Windows Recycle Bin: how much is in it, and emptying it. From the official pages (Microsoft Learn):
/// SHQueryRecycleBin gives the size and the number of items of the Recycle Bin of the drive named; SHEmptyRecycleBin
/// empties it, and with no path, the Recycle Bins of all drives. That is why the drive is always named here, and only
/// as "X:\" (anything else is refused before Windows is asked). No flag is given: Windows asks the person itself, in
/// its own box, before anything is deleted (SHERB_NOCONFIRMATION, which would skip that box, is never used), and shows
/// its own progress. Emptying deletes the files for good.
/// </summary>
public static unsafe partial class RecycleBin {
    [StructLayout(LayoutKind.Sequential)]
    struct QueryInfo { public uint Size; public long Bytes, Items; }

    [LibraryImport("shell32.dll", EntryPoint = "SHQueryRecycleBinW", StringMarshalling = StringMarshalling.Utf16)] private static partial int SHQueryRecycleBin(string root, QueryInfo* info);
    [LibraryImport("shell32.dll", EntryPoint = "SHEmptyRecycleBinW", StringMarshalling = StringMarshalling.Utf16)] private static partial int SHEmptyRecycleBin(nint owner, string root, uint flags);
    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)] private static partial uint GetDriveType(string root);

    const uint DriveFixed = 3;
    // The flags given to SHEmptyRecycleBin: none (Windows asks first, shows how it goes, plays its sound).
    const uint AskFirst = 0;
    const int Cancelled = unchecked((int)0x800704C7), Aborted = unchecked((int)0x80004004);

    /// <summary>"X:\" and nothing else: one drive's root.</summary>
    public static bool IsDriveRoot(string? root) => root is { Length: 3 } && char.IsAsciiLetterUpper(root[0]) && root[1] == ':' && root[2] == '\\';

    /// <summary>The root of the drive a path is on ("E:\"), or null when it is not on a drive with a letter.</summary>
    public static string? RootOf(string path) =>
        path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' ? char.ToUpperInvariant(path[0]) + @":\" : null;

    /// <summary>Whether the drive keeps a Recycle Bin: a drive inside the computer or a hard drive plugged in from
    /// outside. A network drive, a memory stick, a disc have none. A letter that stands for a folder (subst) is said to be
    /// fixed too, but its bin is the one of the drive behind it, which emptying it might empty whole (not confirmed:
    /// Microsoft's page does not say how a substituted root is taken), so it has none here either (다). (Windows is asked
    /// only what kind of drive it is and what the letter stands for, from its own tables: nothing on it is
    /// read.)</summary>
    public static bool HasBin(string root) => IsDriveRoot(root) && GetDriveType(root) == DriveFixed && Volumes.StandsFor(root) == null;

    /// <summary>How many items and bytes are in the drive's Recycle Bin; null when Windows did not say. It reads the drive (a sleeping
    /// hard drive wakes): never on the screen thread.</summary>
    public static (long Items, long Bytes)? Query(string root) {
        IoGuard.AssertOffUi();
        if (!IsDriveRoot(root)) return null;
        var info = new QueryInfo { Size = (uint)sizeof(QueryInfo) };
        int result = SHQueryRecycleBin(root, &info);
        return result == 0 ? (info.Items, info.Bytes) : null;
    }

    /// <summary>How emptying went: what was in it before and after (null when Windows did not say), and Windows' answer.</summary>
    public readonly record struct Emptied((long Items, long Bytes)? Before, (long Items, long Bytes)? After, int Result) {
        /// <summary>The person said no in Windows' box (or there was nothing to do).</summary>
        public bool Declined => Result is Cancelled or Aborted || Result == 0 && Before is { } b && After is { } a && a.Items == b.Items;
        /// <summary>Windows said it went, and nothing is left in it (or how much is left could not be asked).</summary>
        public bool Done => Result == 0 && !Declined && After is not { Items: > 0 };
    }

    /// <summary>
    /// Empties the Recycle Bin of this one drive, on a thread of its own (the screen and the video go on). Windows asks the person first in
    /// its own box over <paramref name="owner"/>; nothing is deleted when they say no.
    /// </summary>
    public static Task<Emptied> Empty(nint owner, string root) {
        if (!IsDriveRoot(root)) throw new ArgumentException("not one drive's root", nameof(root));
        var done = new TaskCompletionSource<Emptied>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => {
            try {
                var before = Query(root);
                int result = SHEmptyRecycleBin(owner, root, AskFirst);
                done.TrySetResult(new Emptied(before, Query(root), result));
            } catch (Exception problem) { done.TrySetException(problem); }
        }) { IsBackground = true, Name = "Recycle Bin" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>Windows' own words for an answer that is not success (in the language Windows speaks).</summary>
    public static string Why(int result) => Marshal.GetExceptionForHR(result)?.Message ?? "";
}
