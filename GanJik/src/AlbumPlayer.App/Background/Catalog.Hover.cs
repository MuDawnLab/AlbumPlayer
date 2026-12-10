using System.Collections.Concurrent;
using System.IO;
using Avalonia.Threading;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;

namespace AlbumPlayer.App.Background;

/// <summary>What the tile player plays for a tile without a thumbnail: the address and options it opens, what holds
/// the file in memory (let go of a moment after the player was stopped), and what the file has to be before anything
/// of it is shown (a video; null for a GIF or WebP, which was looked at here).</summary>
public sealed record HoverMove(string Address, string Options, IDisposable Held, TileCheck? Check);

// A tile without a thumbnail whose original is a moving GIF, a moving WebP or a short video moves while the mouse
// rests on it, from its beginning, without sound. The original is read whole into memory, on its drive's own line and
// after what that drive reads for the screen, and the player goes round from there: the drive is not read again, and
// the file is not held open while it moves.
public sealed partial class Catalog {
    /// <summary>The biggest original that moves in its tile: it is read whole into memory, and let go of when the mouse leaves.</summary>
    public const long HoverMostBytes = 96L << 20;
    // A video is read only when it is no bigger than this for each second it may last (100 Mbit/s): a longer one is told by its
    // size alone, and its drive is not read.
    const long HoverBytesPerSecond = 12_500_000;

    // What was learned of originals the mouse rested on, while the program runs (asked again when the file's size or time is
    // another): how long a video is (ms; 0 when that is not what keeps it still), and that it never moves.
    readonly ConcurrentDictionary<string, (long Size, long ModifiedFt, double Ms, bool Still)> hoverSeen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// May this tile move by its original when the mouse rests on it? Asked on the screen thread, of what is in memory only: a tile
    /// without a thumbnail whose original is a GIF, a WebP or a video no longer than <paramref name="seconds"/> (0: no video), not too
    /// big, not known to stay still, on a drive that is awake, while no video plays in a large view.
    /// </summary>
    public bool MayMoveOriginal(Tile tile, int seconds) {
        if (closed || tile.Cover != null || tile.Similar != null || Playing.Busy) return false;
        var file = tile.File;
        bool video = file.Kind == MediaKind.Video;
        bool picture = file.Kind == MediaKind.Animation || FileKinds.ExtensionOf(file.Name).Equals(".webp", StringComparison.OrdinalIgnoreCase);
        if (!video && !picture) return false;
        long most = video ? Math.Min(HoverMostBytes, seconds * HoverBytesPerSecond) : HoverMostBytes;
        if (file.Size <= 0 || file.Size > most) return false;
        string path = tile.Path;
        if (hoverSeen.TryGetValue(path, out var seen) && seen.Size == file.Size && seen.ModifiedFt == file.ModifiedFt && (seen.Still || video && seen.Ms > seconds * 1000.0)) return false;
        // (A video whose record knows its length.)
        if (video && tile.ItemId != 0 && model.Item(tile.ItemId) is { DurationMs: > 0 } item && item.Size == file.Size && item.DurationMs > seconds * 1000L) return false;
        if (VolumeTable.LetterOf(path) is { } letter && ejectingLetters.ContainsKey(letter)) return false;
        return Awake(path);
    }

    /// <summary>What was learned of an original that was to move: how long it is (ms; 0: not known), or that it never moves.</summary>
    public void NoteHover(Tile tile, double ms, bool still) {
        if (!still && ms <= 0) return;
        hoverSeen[tile.Path] = (tile.File.Size, tile.File.ModifiedFt, ms, still);
        if (hoverSeen.Count > 20000) hoverSeen.Clear();
    }

    /// <summary>
    /// Reads the original of a tile the mouse rests on, behind: after what its drive reads for the screen, on its drive's own line, whole
    /// into memory. Answers on the screen thread with what the tile player plays, or with null (it does not move; what was found is
    /// remembered). Given up the moment <paramref name="stop"/> is, also in the middle of reading.
    /// </summary>
    /// <param name="width">The size it is drawn at (screen pixels), with the shape of the tile's still picture.</param>
    /// <param name="under">The color the tile's still picture lies on (0xAARRGGBB): what is see-through in a GIF or WebP lies on it too.</param>
    public void ReadToMove(Tile tile, int width, int height, uint under, int seconds, CancellationToken stop, Action<HoverMove?> answer) {
        string path = tile.Path;
        long size = tile.File.Size, modified = tile.File.ModifiedFt;
        bool video = tile.File.Kind == MediaKind.Video;
        string extension = FileKinds.ExtensionOf(tile.Name).ToString();
        _ = Task.Run(async () => {
            HoverMove? made = null;
            try {
                // Not before what its drive reads for the screen: the tiles' pictures, a folder's list.
                while (Tiles.Running(path) || Disk.IsWanted(path)) await Task.Delay(40, stop).ConfigureAwait(false);
                made = await Disk.Run(path, WorkRank.Soon, () => Read(), stop).ConfigureAwait(false);
            } catch (OperationCanceledException) { }
            catch (Exception problem) { ErrorLog.Quiet(problem); }
            Dispatcher.UIThread.Post(() => answer(made));
        });

        HoverMove? Read() {
            stop.ThrowIfCancellationRequested();
            SlowDiskSim.Touch(path);
            byte[] bytes;
            try {
                // (Opened so that the file can be renamed, moved or deleted even while it is read.)
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                // Another file by now, or changed: nothing is known of it, and nothing is remembered.
                if (file.Length != size || file.Length > HoverMostBytes || File.GetLastWriteTimeUtc(file.SafeFileHandle).ToFileTimeUtc() != modified) return null;
                bytes = GC.AllocateUninitializedArray<byte>((int)file.Length);
                Span<byte> head = bytes.AsSpan(0, Math.Min(bytes.Length, 32));
                int at = file.ReadAtLeast(head, head.Length, false);
                // A WebP that does not move is told by its first bytes: the rest is not read.
                if (!video && at >= 21 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8) && !MovingPicture.LooksMoving(head)) { Still(); return null; }
                while (at < bytes.Length) {
                    stop.ThrowIfCancellationRequested();
                    int n = file.Read(bytes, at, Math.Min(1 << 20, bytes.Length - at));
                    if (n <= 0) return null;
                    at += n;
                }
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
            if (video) {
                var held = new HeldBytes(bytes, extension);
                return new HoverMove(held.Address, "", held, new TileCheck(seconds * 1000.0, width / (double)height));
            }
            var moving = MovingPicture.ForTile(bytes, width, height, under);
            // (One picture only, or not a picture that moves: it stays still. Of another shape than its still picture, which Windows
            // made without the see-through edges of its first picture: it stays still too, rather than move in another place.)
            if (moving == null || Math.Abs(moving.Width / (double)moving.Height / (width / (double)height) - 1) > 0.02) {
                moving?.Dispose();
                Still();
                return null;
            }
            return new HoverMove(moving.Address, moving.LoadOptions, moving, null);
        }

        void Still() {
            hoverSeen[path] = (size, modified, 0, true);
            if (hoverSeen.Count > 20000) hoverSeen.Clear();
        }
    }
}
