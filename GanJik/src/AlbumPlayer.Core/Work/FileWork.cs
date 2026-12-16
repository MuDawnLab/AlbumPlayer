using System.Globalization;
using System.Text;

namespace AlbumPlayer.Core;

/// <summary>What was answered when a file with the same name was already in the folder a file goes to.</summary>
public enum ConflictChoice { Replace = 1, Skip = 2, KeepBoth = 3 }

/// <summary>
/// Rules for recognizing an original again after it was edited where it is (the old app's
/// OriginalLocator.SizeNear, with its numbers unchanged).
/// </summary>
public static class OriginalRules {
    const long MB = 1024 * 1024;

    /// <summary>
    /// A tag editor (Mp3tag and the like) may save a video as a new file under the same name, so both its file
    /// number and its content change. Same drive, same place, nearly the same size: it is still this original.
    /// "Nearly" depends on the file, and on whether it grew or shrank. A picture saved again (turned, its details
    /// edited) changes by up to about half; a small video may get a cover picture put in; a big video keeps the
    /// room it always had. Nothing shrinks to less than half and is still the same file, and an empty file never
    /// is. (64 MB either way for everything once let a 1 MB photo pass for a 60 MB file that had taken its name.)
    /// </summary>
    public static bool SizeNear(string? name, long before, long now) {
        if (now <= 0 || before <= 0) return false;
        bool video = name != null && FileKinds.IsVideo(name);
        long room = !video ? Math.Max(2 * MB, before / 2) : before < 64 * MB ? Math.Max(8 * MB, before) : Math.Max(64 * MB, before / 10);
        if (now >= before) return now - before <= room;
        return before - now <= Math.Min(room, before / 2);
    }

    /// <summary>Two file names whose endings say they can hold the same picture (".jpg", ".jpeg" and ".jfif" are one).</summary>
    public static bool SameKindOfName(string a, string b) {
        string x = Path.GetExtension(a), y = Path.GetExtension(b);
        if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase)) return true;
        return IsJpeg(x) && IsJpeg(y);
    }

    static bool IsJpeg(string extension) =>
        extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".jfif", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Is the file a list shows at a record's place the file of that record, as far as a list can tell: the same number, or
    /// the same size and time (or nothing was known of the file yet)? No means only that it is worth a look: it may have
    /// been saved again where it is.
    /// </summary>
    public static bool LooksSame(ItemRecord record, long size, long modifiedFt, long createdFt, ulong fileId) =>
        fileId != 0 && record.FileId != 0
            ? record.FileId == fileId && (record.CreatedFt == createdFt || record.Size == size && record.ModifiedFt == modifiedFt)
            : record.Size == size && record.ModifiedFt == modifiedFt && (record.CreatedFt == 0 || createdFt == 0 || record.CreatedFt == createdFt) ||
              record is { Size: 0, ModifiedFt: 0, FileId: 0 };

    /// <summary>The same where nothing can be looked at: without numbers, a file of nearly the record's size passes too. One
    /// this says no to is not tied to anything by a guess.</summary>
    public static bool MayBeSame(ItemRecord record, long size, long modifiedFt, long createdFt, ulong fileId) =>
        LooksSame(record, size, modifiedFt, createdFt, fileId) || (fileId == 0 || record.FileId == 0) && SizeNear(record.Place.Name, record.Size, size);

    /// <summary>
    /// May the covers and tags of a file that is no longer at its place go on to this other file, found by its
    /// file number (8.5 of the design)? Only when nothing is at the old place, the size and the time it was made
    /// are the same, and no second name leads to the same file. The number itself is trusted only where the
    /// caller got it from a local NTFS drive (0 otherwise). This decides only where covers and tags point; whether
    /// an original may be deleted is never decided here.
    /// </summary>
    public static bool MayFollow(ItemRecord record, bool oldPlaceHasFile, long newSize, long newCreatedFt, ulong newFileId, uint newLinks) =>
        !oldPlaceHasFile && record.FileId != 0 && newFileId == record.FileId && newSize == record.Size &&
        newCreatedFt == record.CreatedFt && newLinks <= 1;

    /// <summary>Why a name can't be given to a file or folder, or null when it is fine.</summary>
    public static LocalText? NameProblem(string name) {
        if (string.IsNullOrWhiteSpace(name)) return FileTexts.NameEmpty;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return FileTexts.NameBadChars;
        if (name.EndsWith('.') || name.EndsWith(' ')) return FileTexts.NameEndsBad;
        return null;
    }
}

/// <summary>
/// What a queued file job carries besides its places, kept as text in the journal row: the answer given to a
/// same-name question, what the file it was about looked like, the name to give back on an undo.
/// </summary>
public sealed record JobOptions {
    /// <summary>The answer to "a file with this name is already there"; null when none was there when it was queued.</summary>
    public ConflictChoice? Decided { get; init; }
    /// <summary>The same-name file the answer was about: its size and time, so that another file that turns up
    /// there later is not replaced. -1 when nothing was seen.</summary>
    public long SeenSize { get; init; } = -1;
    public long SeenModifiedFt { get; init; }
    public ulong SeenFileId { get; init; }
    /// <summary>Undo only: the name the file had before the move that is being undone gave it another one.</summary>
    public string RestoreName { get; init; } = "";
    /// <summary>This job puts files back (Ctrl+Z).</summary>
    public bool Undo { get; init; }
    /// <summary>After the copy, read it back from the drive and compare it with the original.</summary>
    public bool Verify { get; init; }
    /// <summary>The folder the file goes into is made first if it is not there yet.</summary>
    public bool MakeFolder { get; init; }
    /// <summary>The whole folder moves in one step inside its drive.</summary>
    public bool WholeFolder { get; init; }
    /// <summary>What the queue window calls the batch this job belongs to.</summary>
    public string Title { get; init; } = "";
    /// <summary>The file is the cut original of a photo that takes its place: the record at the place stays with the new
    /// file, and its thumbnails are moved onto it by this, instead of going to the Recycle Bin with the old one.</summary>
    public PhotoCrop? Cropped { get; init; }
    /// <summary>The file is a video made from the original that takes its place: the record at the place stays with the
    /// new file, and its thumbnails' times are moved onto it by this.</summary>
    public VideoTrim? Trimmed { get; init; }

    const char Separator = '\u001f';

    public string ToText() {
        var text = new StringBuilder();
        void Add(string key, string value) {
            if (text.Length > 0) text.Append(Separator);
            text.Append(key).Append('=').Append(value);
        }
        var culture = CultureInfo.InvariantCulture;
        if (Decided != null) Add("d", ((int)Decided.Value).ToString(culture));
        if (SeenSize >= 0) { Add("ss", SeenSize.ToString(culture)); Add("sm", SeenModifiedFt.ToString(culture)); }
        if (SeenFileId != 0) Add("si", SeenFileId.ToString(culture));
        if (RestoreName.Length > 0) Add("r", RestoreName);
        if (Undo) Add("u", "1");
        if (Verify) Add("v", "1");
        if (MakeFolder) Add("m", "1");
        if (WholeFolder) Add("w", "1");
        if (Title.Length > 0) Add("t", Title);
        if (Cropped != null) Add("c", Cropped.ToText());
        if (Trimmed != null) Add("k", Trimmed.ToText());
        return text.ToString();
    }

    public static JobOptions Parse(string? text) {
        var options = new JobOptions();
        if (string.IsNullOrEmpty(text)) return options;
        var culture = CultureInfo.InvariantCulture;
        foreach (string pair in text.Split(Separator)) {
            int cut = pair.IndexOf('=');
            if (cut <= 0) continue;
            string key = pair[..cut], value = pair[(cut + 1)..];
            switch (key) {
                case "d":
                    if (int.TryParse(value, NumberStyles.Integer, culture, out int choice) && choice is >= 1 and <= 3) options = options with { Decided = (ConflictChoice)choice };
                    break;
                case "ss": if (long.TryParse(value, NumberStyles.Integer, culture, out long size)) options = options with { SeenSize = size }; break;
                case "sm": if (long.TryParse(value, NumberStyles.Integer, culture, out long time)) options = options with { SeenModifiedFt = time }; break;
                case "si": if (ulong.TryParse(value, NumberStyles.Integer, culture, out ulong id)) options = options with { SeenFileId = id }; break;
                case "r": options = options with { RestoreName = value }; break;
                case "u": options = options with { Undo = value == "1" }; break;
                case "v": options = options with { Verify = value == "1" }; break;
                case "m": options = options with { MakeFolder = value == "1" }; break;
                case "w": options = options with { WholeFolder = value == "1" }; break;
                case "t": options = options with { Title = value }; break;
                case "c": options = options with { Cropped = PhotoCrop.Parse(value) }; break;
                case "k": options = options with { Trimmed = VideoTrim.Parse(value) }; break;
            }
        }
        return options;
    }
}

/// <summary>What a file looked like when it was looked at: enough to tell later whether it is still that file.</summary>
public readonly record struct FileFacts(long Size, long ModifiedFt, long CreatedFt, ulong FileId) {
    public static FileFacts Of(ItemRecord item) => new(item.Size, item.ModifiedFt, item.CreatedFt, item.FileId);
    public static FileFacts Of(FileEntry file) => new(file.Size, file.ModifiedFt, file.CreatedFt, file.FileId);
}
