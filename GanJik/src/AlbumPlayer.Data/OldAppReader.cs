using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using AlbumPlayer.Core;

namespace AlbumPlayer.Data;

/// <summary>A folder of the old app (LoveMyShelf): one the person added there, or one a cover or a tag was made in.</summary>
/// <param name="Records">The folder its records are in ("…\Folders\folder-0123…").</param>
/// <param name="Source">The folder itself, as the old app wrote it ("E:\사진\여행"); "" for photos kept inside the program (a way of long ago).</param>
/// <param name="Volume">The serial number of the drive it was on when the old app last looked; 0: never noted.</param>
/// <param name="Place">Its place in the list at the left there (0, 1, 2 …); -1: it was not shown there.</param>
public sealed record OldAppFolder(string Records, string Source, uint Volume, int Place) {
    public bool Shown => Place >= 0;
}

/// <summary>What the old app wrote down of an original, to find it again (origin.xml).</summary>
public sealed record OldAppOrigin(string Path, long Length, uint Volume, ulong Id, long Birth, byte[]? Signature);

/// <summary>A cover as the old app's record says it (photo.xml), with its values in this program's own forms.</summary>
public sealed record OldAppCover {
    /// <summary>The folder its record is in. While the old app has its drive elsewhere the record waits in a folder of its own.</summary>
    public required string Folder { get; init; }
    public required OldAppFolder Album { get; init; }
    /// <summary>The name of the small picture in that folder ("grid-….jpg"): a new one each time the cover was saved.</summary>
    public required string Revision { get; init; }
    /// <summary>When it was made (ticks, UTC), as the record says; 0 when an old record does not.</summary>
    public long MadeTicks { get; init; }
    /// <summary>The name of the original.</summary>
    public required string Name { get; init; }
    public required CropFraction Crop { get; init; }
    public double Rotation { get; init; }
    /// <summary>The frame's shape in pixels, width over height (9:16 for covers made before 1.0.9).</summary>
    public required double Aspect { get; init; }
    public AdjustValues Adjust { get; init; }
    public string Drawings { get; init; } = "";
    /// <summary>Where the scene is, as far as the old app knew (0 for a photo too); null: not known.</summary>
    public double? SceneMs { get; init; }
    /// <summary>The copy of a picture made outside, in the record's folder; "" otherwise.</summary>
    public string Picture { get; init; } = "";
    public double? Rank { get; init; }
    public bool Hidden { get; init; }
    /// <summary>Which of the covers of its original it was there (0 first), hidden ones after the shown ones.</summary>
    public int Order { get; init; }
    public string CoverFile { get; init; } = "";
    public string UpscaleFile { get; init; } = "";
    public bool UseUpscale { get; init; }
    public string MotionFile { get; init; } = "";
    /// <summary>The seconds of a GIF cover before and after the cover's scene, when they were written down.</summary>
    public double MotionBefore { get; init; }
    public double MotionAfter { get; init; }
    public OldAppOrigin? Origin { get; init; }
    /// <summary>The record's own text.</summary>
    public string Xml { get; init; } = "";

    /// <summary>
    /// The part a GIF cover moved in there, in milliseconds of the video, as the old app made it (Motion.cs: from the
    /// scene less "before", never before the video's start, to the scene plus "after"). Null: it was no GIF cover, its
    /// record says nothing of the part (made before that was written down), or there is no scene.
    /// </summary>
    public (double FromMs, int LengthMs)? GifPart(double? scene) {
        if (MotionFile.Length == 0 || MotionBefore + MotionAfter <= 0 || scene is not { } at) return null;
        double from = Math.Max(0, at - MotionBefore * 1000), to = at + MotionAfter * 1000;
        int length = (int)Math.Round(to - from);
        return length > 0 ? (from, length) : null;
    }

    public string Thumb => System.IO.Path.Combine(Folder, Revision);
    public string PictureFile => Picture.Length == 0 ? "" : System.IO.Path.Combine(Folder, Picture);
    public bool IsOutside => Picture.Length > 0;
}

/// <summary>An original's tags. The mark is what Windows called the file when they were put on it (0 where it is not known).</summary>
public sealed record OldAppTags(OldAppFolder Album, string Name, IReadOnlyList<string> Tags, uint Volume, ulong Id, long Birth, long Length);

public enum OldAppTrouble { Damaged, InsideTheProgram }

/// <summary>Everything the old app keeps, read once. Nothing of it was changed or held.</summary>
public sealed record OldAppData {
    public List<OldAppFolder> Folders { get; } = new();
    public List<OldAppCover> Covers { get; } = new();
    public List<OldAppTags> Tags { get; } = new();
    /// <summary>Records that could not be read (their folders), and why.</summary>
    public List<(OldAppTrouble Why, string Folder)> Troubles { get; } = new();
    /// <summary>The shape of the grid's cells there ("9:16", "3:4", "1:1"); null when it is not known.</summary>
    public string? TileShape { get; set; }
}

/// <summary>
/// Reads the records of the old app. Only reads: every file is opened so that the old app, which may be running, can go on
/// writing, renaming and deleting it meanwhile. One record that can't be read is noted, and the rest is read. (The old app's
/// Store.cs, SharedCoverFiles.cs, Tags.cs, OriginalLocator.cs and DriveLinks.cs say what is written where.)
/// </summary>
public static class OldAppReader {
    /// <summary>
    /// The places the old app keeps its records in on this computer, those that are there: its own folder (the ZIP and the
    /// installer), and that of a Store package. Only asked by the program itself in its own place (never by a check).
    /// </summary>
    public static IReadOnlyList<string> RealRoots() {
        IoGuard.AssertOffUi();
        var roots = new List<string>();
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        try { if (local.Length > 0) Add(Path.Combine(local, "LoveMyShelf")); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        try {
            string packages = Path.Combine(local, "Packages");
            if (local.Length > 0 && Directory.Exists(packages))
                foreach (string package in Directory.EnumerateDirectories(packages, "*LoveMyShelf*")) Add(Path.Combine(package, "LocalState"));
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        return roots;

        void Add(string data) { if (HasRecords(data)) roots.Add(data); }
    }

    /// <summary>Is there anything of the old app in this folder? (One look at the folder of its records.)</summary>
    public static bool HasRecords(string data) {
        try {
            string folders = Path.Combine(data, "Folders");
            return Directory.Exists(folders) && Directory.EnumerateDirectories(folders).Any();
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return false; }
    }

    static FileStream Shared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    // A record is replaced as a whole while the old app saves it: for a moment it is not there.
    static string ReadText(string path) {
        for (int tries = 0; ; tries++) {
            try {
                using var stream = Shared(path);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            } catch (IOException) when (tries < 3) { Thread.Sleep(30); }
        }
    }

    // (A record's own text: no outside files and no entities are ever followed.)
    static XElement Parse(string text) {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 64 * 1024 * 1024 });
        return XElement.Load(reader);
    }

    static string? Line(string path) {
        try { return File.Exists(path) ? ReadText(path) : null; }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return null; }
    }

    static string? Text(XElement x, string name) => (string?)x.Attribute(name);
    static double? Number(XElement x, string name) =>
        double.TryParse(Text(x, name), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) && double.IsFinite(n) ? n : null;
    static int Whole(XElement x, string name) => int.TryParse(Text(x, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

    /// <summary>Reads everything under this data folder (the one that holds "Folders").</summary>
    /// <param name="pause">Called between records (it waits while something more important goes on).</param>
    public static void Read(string data, OldAppData into, CancellationToken stop = default, Action? pause = null) {
        IoGuard.AssertOffUi();
        string root = Path.Combine(data, "Folders");
        if (!Directory.Exists(root)) return;
        string? shape = null;
        try {
            if (Line(Path.Combine(root, "options.xml")) is { } options) shape = Text(Parse(options), "tileShape") is "3:4" or "1:1" ? Text(Parse(options), "tileShape") : "9:16";
        } catch (Exception problem) when (problem is XmlException or IOException) { ErrorLog.Quiet(problem); }
        into.TileShape ??= shape;

        var order = (Line(Path.Combine(root, "tab-order.txt")) ?? "").Split('\n').Select(l => l.Trim('\r', ' ')).Where(l => l.Length > 0).ToList();
        var albums = new List<OldAppFolder>();
        // (The order of the old app's own list: by the records' name, then as the person arranged them.)
        foreach (string folder in Directory.GetDirectories(root).Where(f => File.Exists(Path.Combine(f, "album.txt"))).OrderBy(Path.GetFileName, StringComparer.Ordinal)) {
            string source = (Line(Path.Combine(folder, "source.txt")) ?? "").Trim();
            uint.TryParse((Line(Path.Combine(folder, "volume.txt")) ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint volume);
            albums.Add(new OldAppFolder(folder, source, volume, source.Length > 0 && !File.Exists(Path.Combine(folder, "hide-folder-tab")) ? 0 : -1));
        }
        int place = 0;
        var shown = albums.Where(a => a.Shown).Select((a, i) => (Album: a, At: i, Rank: order.IndexOf(Path.GetFileName(a.Records))))
            .OrderBy(x => x.Rank < 0 ? int.MaxValue : x.Rank).ThenBy(x => x.At).ToDictionary(x => x.Album.Records, _ => place++);
        albums = albums.Select(a => a.Shown ? a with { Place = shown[a.Records] } : a).ToList();
        into.Folders.AddRange(albums);

        foreach (var album in albums) {
            stop.ThrowIfCancellationRequested();
            ReadTags(album, into);
            var covers = new List<OldAppCover>();
            string[] records;
            try { records = Directory.GetDirectories(album.Records, "p-*"); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { into.Troubles.Add((OldAppTrouble.Damaged, album.Records)); continue; }
            foreach (string record in records) {
                stop.ThrowIfCancellationRequested();
                pause?.Invoke();
                if (!File.Exists(Path.Combine(record, "photo.xml"))) continue;
                // (Pictures that were put inside the program itself, as its first versions did: they have no original elsewhere.)
                if (album.Source.Length == 0) { into.Troubles.Add((OldAppTrouble.InsideTheProgram, record)); continue; }
                if (ReadCover(record, album, null) is { } cover) covers.Add(cover); else into.Troubles.Add((OldAppTrouble.Damaged, record));
            }
            into.Covers.AddRange(InOrder(covers));
        }

        // Records of a drive that was not there when the old app last looked: they wait in a folder of their own.
        string waiting = Path.Combine(root, "records-waiting-for-drive");
        if (Directory.Exists(waiting))
            foreach (string record in Directory.GetDirectories(waiting)) {
                stop.ThrowIfCancellationRequested();
                if (!File.Exists(Path.Combine(record, "photo.xml"))) continue;
                OldAppCover? cover = null;
                try {
                    var ticket = Parse(ReadText(Path.Combine(record, "relink.xml")));
                    uint volume = uint.Parse(Text(ticket, "volume") ?? "", NumberStyles.None, CultureInfo.InvariantCulture);
                    string relative = Text(ticket, "relative") ?? "", name = Text(ticket, "name") ?? "";
                    // (Only its drive's number and the way to it on that drive are known: "?:\…" is no drive's letter.)
                    cover = ReadCover(record, new OldAppFolder(record, @"?:\" + relative, volume, -1), name);
                } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or XmlException or FormatException or OverflowException) { ErrorLog.Quiet(problem); }
                if (cover != null) into.Covers.Add(cover); else into.Troubles.Add((OldAppTrouble.Damaged, record));
            }
    }

    // One cover's record, or null when it can't be read. The same things are refused that the old app refuses.
    static OldAppCover? ReadCover(string folder, OldAppFolder album, string? nameNow) {
        try { return FromText(ReadText(Path.Combine(folder, "photo.xml")), folder, album, nameNow, () => ReadOrigin(folder)); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }

    /// <summary>
    /// A cover as its record's own text says it: the text kept with what came in (old_cover's xml), read again without going to
    /// the old app's folder. Only what the text holds: no origin, no "hidden" mark (a file beside the record), no folder. Null
    /// when the old app would refuse it.
    /// </summary>
    public static OldAppCover? CoverOfText(string xml) => FromText(xml, "", new OldAppFolder("", "", 0, -1), null, () => null);

    static OldAppCover? FromText(string text, string folder, OldAppFolder album, string? nameNow, Func<OldAppOrigin?> origin) {
        try {
            var n = Parse(text);
            var crop = new CropFraction(Number(n, "x") ?? double.NaN, Number(n, "y") ?? double.NaN, Number(n, "w") ?? double.NaN, Number(n, "h") ?? double.NaN);
            if (!(crop.Width > 0 && crop.Height > 0 && crop.X < 1 && crop.Y < 1 && crop.X + crop.Width > 0 && crop.Y + crop.Height > 0)) return null;
            string thumb = Path.GetFileName(Text(n, "thumb") ?? ""), name = Path.GetFileName(nameNow is { Length: > 0 } ? nameNow : Text(n, "name") ?? "");
            if (thumb.Length == 0 || name.Length == 0) return null;
            // "brightness": the old white or black sheet; "soft" and "light" (See in the dark): the curves. One of the three.
            int brightness = n.Attribute("soft") != null ? Light.Encode(Whole(n, "soft"), LightStyle.Soft)
                : n.Attribute("light") != null ? Light.Encode(Whole(n, "light"), LightStyle.Dark) : Light.Encode(Whole(n, "brightness"), LightStyle.Sheet);
            double? aspect = Number(n, "aspect"), frameTime = Number(n, "frameTimeMs"), scene = Number(n, "sceneMs");
            if (scene < 0) scene = null;
            if (frameTime < 0) frameTime = null;
            int frame = Whole(n, "frame");
            string picture = "";
            try { picture = Path.GetFileName(Text(n, "picture") ?? "") ?? ""; } catch (ArgumentException) { }
            var (before, after) = MotionPart(Text(n, "motionSettings"));
            return new OldAppCover {
                Folder = folder, Album = album, Revision = thumb, Name = name, Crop = crop, Rotation = CoverPlan.NormalTurn(Number(n, "rotation") ?? 0),
                Aspect = aspect is >= 0.01 and <= 100 ? aspect.Value : 9.0 / 16,
                Adjust = new AdjustValues(brightness, Whole(n, "contrast"), Whole(n, "saturation"), Whole(n, "temp"), Whole(n, "sharp")).Clamped(),
                Drawings = Text(n, "drawings") ?? "",
                SceneMs = picture.Length > 0 ? null : frameTime ?? scene ?? (frame <= 0 ? 0 : null),
                Picture = picture, Rank = Number(n, "rank"), Hidden = folder.Length > 0 && File.Exists(Path.Combine(folder, "exclude-from-collection")),
                MadeTicks = long.TryParse(Text(n, "coverCreated"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ? ticks : 0,
                CoverFile = Text(n, "coverFile") ?? "", UpscaleFile = Text(n, "upscaleFile") ?? "", UseUpscale = Text(n, "upscaleChoice") == "upscaled",
                MotionFile = Text(n, "motionFile") ?? "", MotionBefore = before, MotionAfter = after, Origin = origin(), Xml = text,
            };
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or XmlException or FormatException or ArgumentException or OverflowException) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }

    static (double, double) MotionPart(string? settings) {
        double before = 0, after = 0;
        foreach (string part in (settings ?? "").Split(';')) {
            int cut = part.IndexOf('=');
            if (cut <= 0 || !double.TryParse(part[(cut + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value)) continue;
            if (part[..cut] == "before") before = Math.Max(0, value); else if (part[..cut] == "after") after = Math.Max(0, value);
        }
        return (before, after);
    }

    static OldAppOrigin? ReadOrigin(string folder) {
        try {
            string file = Path.Combine(folder, "origin.xml");
            if (!File.Exists(file)) return null;
            var x = Parse(ReadText(file));
            byte[]? signature = null;
            try { signature = Convert.FromBase64String(Text(x, "signature") ?? ""); if (signature.Length != 32) signature = null; } catch (FormatException) { }
            return new OldAppOrigin(Text(x, "path") ?? "", long.Parse(Text(x, "length") ?? "0", CultureInfo.InvariantCulture),
                uint.Parse(Text(x, "volume") ?? "0", CultureInfo.InvariantCulture), ulong.Parse(Text(x, "id") ?? "0", CultureInfo.InvariantCulture),
                long.Parse(Text(x, "birth") ?? "0", CultureInfo.InvariantCulture), signature);
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or XmlException or FormatException or OverflowException) { return null; }
    }

    static void ReadTags(OldAppFolder album, OldAppData into) {
        string file = Path.Combine(album.Records, "tags.xml");
        try {
            if (!File.Exists(file)) return;
            foreach (var one in Parse(ReadText(file)).Elements("file")) {
                string name = Text(one, "name") ?? "";
                var tags = one.Elements("tag").Select(t => Clean(t.Value)).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (name.Length == 0 || tags.Count == 0) continue;
                if (album.Source.Length == 0) { into.Troubles.Add((OldAppTrouble.InsideTheProgram, album.Records)); continue; }
                // "volume|id|birth|length": what Windows called the file.
                uint volume = 0; ulong id = 0; long birth = 0, length = 0;
                var mark = (Text(one, "file") ?? "").Split('|');
                if (mark.Length >= 3 && uint.TryParse(mark[0], out volume) && ulong.TryParse(mark[1], out id) && long.TryParse(mark[2], out birth)) {
                    if (mark.Length > 3) long.TryParse(mark[3], out length);
                } else { volume = 0; id = 0; birth = 0; }
                into.Tags.Add(new OldAppTags(album, name, tags, volume, id, birth, length));
            }
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or XmlException) {
            ErrorLog.Quiet(problem);
            into.Troubles.Add((OldAppTrouble.Damaged, file));
        }
    }

    // A tag as the old app keeps it: no "#" in front, one space between words, forty letters at most.
    static string Clean(string text) {
        string joined = string.Join(" ", text.Split([' ', '\t', '\r', '\n', '　'], StringSplitOptions.RemoveEmptyEntries)).TrimStart('#').Trim();
        return joined.Length > 40 ? joined[..40].Trim() : joined;
    }

    // The covers of each original in the order the old app showed them (its InCoverOrder), hidden ones after them.
    static IEnumerable<OldAppCover> InOrder(List<OldAppCover> covers) {
        foreach (var family in covers.GroupBy(c => OriginalOf(c.Folder), StringComparer.OrdinalIgnoreCase)) {
            bool Placed(OldAppCover c) => !c.Hidden && c.Rank.HasValue;
            bool arranged = family.Any(Placed), scenes = family.Where(c => !c.IsOutside).All(c => c.SceneMs.HasValue);
            int at = 0;
            foreach (var cover in family.OrderBy(c => c.Hidden ? 1 : 0)
                         .ThenBy(c => arranged ? Placed(c) ? 0 : 1 : c.IsOutside ? 0 : 1)
                         .ThenBy(c => arranged && Placed(c) ? c.Rank!.Value : 0)
                         .ThenBy(c => !arranged && scenes && !c.IsOutside ? c.SceneMs!.Value : 0)
                         .ThenBy(c => c.MadeTicks).ThenBy(c => c.Folder, StringComparer.OrdinalIgnoreCase))
                yield return cover with { Order = at++ };
        }
    }

    /// <summary>"…\p-&lt;32 letters&gt;" of "…\p-&lt;32 letters&gt;-&lt;10 letters&gt;": the covers of one original share it.</summary>
    public static string OriginalOf(string folder) {
        string name = Path.GetFileName(folder);
        return name.Length > 34 && name.StartsWith("p-", StringComparison.OrdinalIgnoreCase) ? folder[..(folder.Length - name.Length + 34)] : folder;
    }

    /// <summary>What the old app calls the records of a file of this name (its Key).</summary>
    public static string KeyOf(string fileName) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fileName.ToUpperInvariant())).AsSpan(0, 16));

    // ----- the names the old app gives its cover files -----

    /// <summary>Cover files saved beside originals ("photo_cover_0123456789abcdef.jpg") or in the cover folder
    /// ("photo-cover-0123456789abcdef.jpg"), with "-upscaled", a number and the ending (SharedCoverFiles.IsCoverFile).</summary>
    public static bool IsCoverName(string name) {
        int dot = name.LastIndexOf('.');
        if (dot <= 0 || name[(dot + 1)..].ToLowerInvariant() is not ("jpg" or "gif" or "webp" or "mp4")) return false;
        string stem = name[..dot];
        int open = stem.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && stem.EndsWith(')') && stem.Length > open + 3 && stem[(open + 2)..^1].All(char.IsAsciiDigit)) stem = stem[..open];
        if (stem.EndsWith("-upscaled", StringComparison.OrdinalIgnoreCase)) stem = stem[..^9];
        if (stem.Length < 23 || !stem[^16..].All(char.IsAsciiHexDigit)) return false;
        string mark = stem[^23..^16].ToLowerInvariant();
        return mark is "_cover_" or "-cover-";
    }
}
