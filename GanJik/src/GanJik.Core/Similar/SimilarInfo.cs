using System.Globalization;

namespace GanJik.Core;

/// <summary>
/// What the similar-photo collection tells about each file, so the person can judge for themselves: size and type,
/// the dates, how a file differs from the one suggested to keep, and why that one was suggested. Words only, from
/// what is known about the files (a picture comparison would guess wrong too often: recompressed copies differ a
/// little everywhere).
/// </summary>
public static class SimilarInfo {
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Day(DateTime when) => when.ToString("yyyy-MM-dd", Inv);
    public static string Minute(DateTime when) => when.ToString("yyyy-MM-dd HH:mm", Inv);
    public static string Kind(SimilarFile file) => FileKinds.FormatOf(file.Name) is { Length: > 0 } f ? f : "?";
    public static string Resolution(SimilarFile file) => file.Width > 0 ? file.Width.ToString(Inv) + "×" + file.Height.ToString(Inv) : "";

    /// <summary>The lines over the bottom of a tile: resolution · type · size, the date, and (exact) the folder or
    /// (nearly the same) how it differs from the suggested one. The drive the file is on (196) leads the line that can
    /// best give way to it when the tile is narrow (each line is cut short on its own): the folder's line for exact
    /// copies, the date's for nearly the same photos (their last line is what the tile is for).</summary>
    public static string TileLines(SimilarGroup group, SimilarFile file, int covers, string drive = "") {
        var first = new List<string>();
        if (file.Width > 0) first.Add(Resolution(file));
        first.Add(Kind(file) + " " + FileTexts.Bytes(file.Size).Replace(' ', '\u00A0'));
        string text = string.Join(" · ", first);
        string date = file.Taken > DateTime.MinValue ? SimilarTexts.TakenOn.Format(Day(file.Taken)) : SimilarTexts.ModifiedOn.Format(Day(file.Modified));
        text += "\n" + (!group.Exact && drive.Length > 0 ? drive + " · " + date : date);
        if (covers > 0) text += " · " + SimilarTexts.CoversCount.Format(covers);
        string? differs = group.Exact ? drive.Length > 0 ? Where(drive, file.Folder) : SimilarTexts.FolderLine.Format(PathText.NameOf(file.Folder)) : Difference(group, file);
        if (differs != null) text += "\n" + differs;
        return text;
    }

    /// <summary>"External (E:) › 사진": the drive, then the folder's own name (the drive alone for its top folder).</summary>
    public static string Where(string drive, string folder) {
        string name = PathText.NameOf(folder);
        if (drive.Length == 0) return name;
        string trimmed = PathText.TrimEnd(folder);
        return trimmed.Length == 3 && trimmed[1] == ':' ? drive : drive + " › " + name;
    }

    public static string? Difference(SimilarGroup group, SimilarFile file) {
        var keep = group.Keep;
        if (keep == null || ReferenceEquals(file, keep)) return group.Exact ? null : SimilarTexts.ComparedWith.Now;
        return Versus(file, keep, true);
    }

    /// <summary>How this file differs from another one of its group. In the compare window "compare side by side" is left out.</summary>
    public static string Versus(SimilarFile file, SimilarFile keep, bool suggestCompare) {
        string look = suggestCompare ? SimilarTexts.CompareIt.Now : "";
        if (file.Width <= 0 || keep.Width <= 0) return SimilarTexts.SizeUnknown.Now + look;
        double a = SimilarFiles.Aspect(file), b = SimilarFiles.Aspect(keep);
        if (Math.Abs(a - b) / b > 0.02) return SimilarTexts.OtherShape.Now;
        if (file.Pixels < keep.Pixels) return SimilarTexts.Smaller.Format(Resolution(file));
        if (file.Pixels > keep.Pixels) return SimilarTexts.Bigger.Format(Resolution(file));
        if (!string.Equals(Kind(file), Kind(keep), StringComparison.OrdinalIgnoreCase)) return SimilarTexts.OtherType.Format(Kind(file));
        // Same size and type: whether the picture itself differs shows in the fingerprints (a watermark, text or a
        // colour change moves a few bits; saving again with other settings usually moves none).
        if (file.HasHash && keep.HasHash && SimilarFiles.Distance(file.Hash, keep.Hash) > 0) return SimilarTexts.PictureDiffers.Now + look;
        if (file.Size < keep.Size * 0.9) return SimilarTexts.MoreCompressed.Now;
        if (file.Size > keep.Size * 1.1) return SimilarTexts.LessCompressed.Now;
        return SimilarTexts.SavedAgain.Now;
    }

    /// <summary>Why the suggested file was picked: the first rule in which it beat the next one.</summary>
    public static string? KeepReason(SimilarGroup group) {
        var keep = group.Keep;
        var next = group.Files.Count > 1 ? group.Files[1] : null;
        if (keep == null || next == null) return null;
        if (!group.Exact) {
            if (keep.Pixels > next.Pixels) {
                string why = SimilarTexts.WhyPixels.Now;
                if (!keep.HasCover && group.Files.Any(f => f.HasCover)) why += " " + SimilarTexts.WhyPixelsCovers.Now;
                return why;
            }
            if (keep.HasCover && !next.HasCover) return SimilarTexts.WhySameSizeCover.Now;
        }
        if (group.Exact && keep.HasCover && !next.HasCover) return SimilarTexts.WhyCover.Now;
        if (group.Exact && !SimilarFiles.Throwaway(keep.Folder) && SimilarFiles.Throwaway(next.Folder))
            return (keep.HasCover ? SimilarTexts.WhyAmong.Now : "") + SimilarTexts.WhyPlace.Now;
        string among = group.Exact && keep.HasCover ? SimilarTexts.WhyAmong.Now : "";
        if (!group.Exact) {
            long mine = group.Files.Sum(o => (long)SimilarFiles.Distance(keep.Hash, o.Hash)), theirs = group.Files.Sum(o => (long)SimilarFiles.Distance(next.Hash, o.Hash));
            if (mine < theirs) return among + SimilarTexts.WhyLikeOthers.Now;
        }
        if (keep.ModifiedFt > next.ModifiedFt) return among + (group.Exact ? SimilarTexts.WhyNewestCopy : SimilarTexts.WhyNewest).Now;
        return among + SimilarTexts.WhyFirst.Now;
    }

    public static string Rule(bool exact) => (exact ? SimilarTexts.RuleExact : SimilarTexts.RuleNear).Now;

    /// <summary>The card shown when the mouse rests on a tile: everything known about the file.</summary>
    public static string Card(SimilarGroup group, SimilarFile file, int covers, string drive = "") {
        var lines = new List<string> { file.Name, "" };
        if (file.Width > 0) lines.Add(SimilarTexts.CardResolution.Format(Resolution(file)));
        lines.Add(SimilarTexts.CardType.Format(Kind(file), FileTexts.Bytes(file.Size)));
        if (file.Taken > DateTime.MinValue) lines.Add(SimilarTexts.CardTaken.Format(Minute(file.Taken)));
        if (file.Modified > DateTime.MinValue) lines.Add(SimilarTexts.CardModified.Format(Minute(file.Modified)));
        if (file.Created > DateTime.MinValue) lines.Add(SimilarTexts.CardCreated.Format(Minute(file.Created)));
        if (drive.Length > 0) lines.Add(SimilarTexts.CardDrive.Format(drive));
        lines.Add(SimilarTexts.CardFolder.Format(file.Folder));
        if (covers > 0) lines.Add(SimilarTexts.CardCovers.Format(covers));
        lines.Add("");
        if (group.Exact) lines.Add(SimilarTexts.CardExact.Now);
        else {
            lines.Add(SimilarTexts.CardNear.Now);
            if (!ReferenceEquals(file, group.Keep) && Difference(group, file) is { } d) lines.Add(SimilarTexts.CardVersus.Format(d));
        }
        if (ReferenceEquals(file, group.Keep) && KeepReason(group) is { } why) lines.Add(SimilarTexts.CardWhy.Format(why));
        if (file.IsPicture || group.Exact) lines.Add(SimilarTexts.CardKeys.Now);
        return string.Join("\n", lines);
    }

    /// <summary>"E:\Photos — 12" lines for the questions: the five folders with the most files, then how many more.</summary>
    public static string ByFolder(IEnumerable<SimilarFile> files) {
        var counted = files.GroupBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).Select(g => (Folder: g.Key, Count: g.Count())).OrderByDescending(t => t.Count).ToList();
        string text = string.Join("\n", counted.Take(5).Select(t => "  · " + SimilarTexts.FolderCount.Format(t.Folder, t.Count)));
        if (counted.Count > 5) text += "\n  · " + SimilarTexts.MoreFolders.Format(counted.Count - 5);
        return text;
    }
}
