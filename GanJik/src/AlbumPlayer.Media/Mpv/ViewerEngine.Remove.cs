using System.Diagnostics.CodeAnalysis;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// A part of a video thrown away, or kept by itself: the part set with [Set a part] (or ', or two right-clicks on the
// bar) shows on the bar, and the bottom row has [Throw this part away] (\) and [Keep only this part as a new file]
// (]) beside [Set a part], pale until the part is whole. Thrown away, the video is made again without it, and by the
// setting that new file takes the original's place (the old one goes to the Recycle Bin, Ctrl+Z puts it back). And a
// video's box: [Keep only this box as a new file] under the box, or P, with only the part when one is set. The window
// has it made and says how it went, as for a part kept as a new file: CutProgress and CutEnded.
public sealed partial class ViewerEngine {
    // The last thing begun here was a new file of this kind (the bar's line says "making a new file" rather than "cutting the part").
    bool editing;
    // Parts picked from the current video to join into one new file in order.
    readonly List<Part> pickedParts = new();

    /// <summary>A new video to be made from the one on screen (raised on the worker); answered with <see cref="CutEnded"/>.</summary>
    public event Action<EditShot>? EditAsked;
    /// <summary>The part to throw away (raised on the worker); answered with <see cref="CutEnded"/>, and with <see cref="PhotoCutEnded"/>
    /// when the new file took the original's place (its [Undo] and Ctrl+Z put it back).</summary>
    public event Action<CutShot>? DiscardAsked;

    // An unidentifiable file must never pass a later comparison with a real file.
    FileFacts SeenForEdit => openedFile is { IsCompletedSuccessfully: true, Result: { } seen } ? seen : new(-1, 0, 0, 0);

    bool VideoOnScreen => index < items.Count && coverShown == null && Motion && FileKinds.IsVideo(items[index].Path);

    // The two buttons are in the bottom row from the moment a part is begun on a video shown as itself.
    bool PartButtonsShown => VideoOnScreen && part.Start.HasValue;
    // The part is the whole video: nothing would be thrown away or kept apart.
    bool PartIsAll => part.AsPart is { } p && p.StartMs <= 50 && p.EndMs >= durationMs - 50;
    bool PartReady => VideoOnScreen && part.Whole && !PartIsAll;

    // The tip of either button: while it is pale, first what makes it work.
    string PartButtonTip(LocalText tip) => PartReady ? tip.Now : (PartIsAll ? CutTexts.PartIsAll : CutTexts.PartNotEnded).Now + " · " + tip.Now;

    // A video shown as itself, with a box on it: the box's row has [Keep only this box as a new file].
    bool CanCutBox => VideoOnScreen && area.Area != null;

    // Whether the part can be thrown away or kept apart now; says why not.
    bool PartUsable() {
        if (index >= items.Count || !loaded || failed) return false;
        // (Something else is shown in the original's place: its times are not the original's.)
        if (coverShown != null) { Note(CutTexts.EntryTipThumbnail.Now); return false; }
        if (!FileKinds.IsVideo(items[index].Path)) { Note(CutTexts.OnlyVideos.Now); return false; }
        if (!part.Whole) { Note(PartNoneWords()); return false; }
        if (PartIsAll) { Note(CutTexts.PartIsAll.Now); return false; }
        return true;
    }

    void DiscardPart() {
        if (DiscardAsked == null || !PartUsable()) return;
        // (Sent already: once is enough. One that failed or was stopped lets it be sent again.)
        if (PartWasSent) { Note(CutTexts.AlreadySent.Now); return; }
        partSent = (items[index].Path, part.Start!.Value, part.End!.Value);
        cutting++;
        editing = true;
        ShowWork();
        var burn = BurnNow();
        Note(CutTexts.DiscardBegun.Now + BurnWords(burn));
        dirty = true;
        Publish();
        DiscardAsked(new CutShot(items[index].Path, part.AsPart!.Value, burn, SeenForEdit));
    }

    bool EditableNow([NotNullWhen(true)] out ViewerItem? item) {
        item = null;
        if (index >= items.Count || !loaded || failed || EditAsked == null) return false;
        if (!VideoOnScreen) { Note(CutTexts.OnlyVideos.Now); return false; }
        item = items[index];
        return true;
    }

    // Exports the selected crop box of a video into a new file, applying the active clip range as well when set.
    void CutBox(bool? replace = null) {
        if (!EditableNow(out var item)) return;
        var box = area.Available ? enlargedArea ?? area.Area : null;
        if (box == null) { Note(PhotoCutTexts.NoBox.Now); return; }
        if (area.Editing) area.StopEditing(AreaViewNow);
        var within = replace.HasValue ? null : part.AsPart;
        if (EditRules.Kept([], durationMs, within).Count == 0) { Note(EditTexts.NothingLeft.Now); return; }
        var burn = BurnNow();
        AskEdit(new EditShot(item.Path, new VideoEdit { Removed = [], Within = within, Crop = box.Crop, Turn = box.Turn, Burn = burn }, replace), EditTexts.BoxBegun.Now + BurnWords(burn));
    }

    /// <summary>One more was begun from here another way ([Make it exactly]); answered with <see cref="CutEnded"/> (any thread).</summary>
    public void EditBegun(bool boxed, int joinedParts = 0) => session.Post(() => {
        cutting++;
        editing = true;
        ShowWork();
        Note(joinedParts > 0 ? EditTexts.PickedBegun.Format(joinedParts) : (boxed ? EditTexts.BoxBegun : CutTexts.DiscardBegun).Now);
    });

    // ----- multi-part picking & joining -----

    void PickPart() {
        if (!PartUsable()) return;
        var chosen = part.AsPart!.Value;
        pickedParts.Add(chosen);
        part.Clear();
        ApplyPartLoop(false);
        partSent = null;
        Note(EditTexts.PickedAdded.Format(pickedParts.Count, TimeText.Stamp(chosen.StartMs), TimeText.Stamp(chosen.EndMs)));
        dirty = true;
        Publish();
    }

    void JoinPickedNow() => TakePicked(oneByOne: false);

    internal void PickPartForChecks() => session.Post(PickPart);

    // The picked parts (and the part set now, when it has both ends) go to be joined into one new file, or saved one by one.
    void TakePicked(bool oneByOne) {
        if (!EditableNow(out var item)) return;
        var list = new List<Part>(pickedParts);
        bool includeCurrent = PartReady && part.AsPart is { } currentPart;
        if (includeCurrent) list.Add(part.AsPart!.Value);
        if (list.Count == 0) { Note(EditTexts.PickedNone.Now); return; }
        pickedParts.Clear();
        if (includeCurrent) {
            part.Clear();
            ApplyPartLoop(false);
            partSent = null;
        }
        var burn = BurnNow();
        AskEdit(new EditShot(item.Path, new VideoEdit { Kept = list, OneByOne = oneByOne, Burn = burn }),
            (oneByOne ? EditTexts.SplitBegun : EditTexts.PickedBegun).Format(list.Count) + BurnWords(burn));
    }

    /// <summary>Saves each picked part (plus the current complete part, if any) as a new video file of its own (any thread).</summary>
    public void SplitPickedParts() => session.Post(() => TakePicked(oneByOne: true));

    /// <summary>Joins the picked parts (plus the current complete part, if any) into one new video file (any thread).</summary>
    public void JoinPickedParts() => session.Post(JoinPickedNow);

    /// <summary>Seeks to the start of a picked part (any thread).</summary>
    public void JumpToPickedPart(int at) => session.Post(() => {
        if (!VideoOnScreen || at < 0 || at >= pickedParts.Count) return;
        SeekTo(pickedParts[at].StartMs);
        Publish();
    });

    /// <summary>Moves a picked part from <paramref name="from"/> to <paramref name="to"/> in the join order (any thread).</summary>
    public void MovePickedPart(int from, int to) => session.Post(() => {
        if (from < 0 || from >= pickedParts.Count || to < 0 || to >= pickedParts.Count || from == to) return;
        var item = pickedParts[from];
        pickedParts.RemoveAt(from);
        pickedParts.Insert(to, item);
        dirty = true;
        Publish();
    });

    /// <summary>Removes one picked part from the list (any thread).</summary>
    public void RemovePickedPart(int at) => session.Post(() => {
        if (at < 0 || at >= pickedParts.Count) return;
        pickedParts.RemoveAt(at);
        Note(pickedParts.Count == 0 ? EditTexts.PickedCleared.Now : EditTexts.PickedRemoved.Format(pickedParts.Count));
        dirty = true;
        Publish();
    });

    /// <summary>Clears all picked parts (any thread).</summary>
    public void ClearPickedParts() => session.Post(() => {
        if (pickedParts.Count == 0) return;
        pickedParts.Clear();
        Note(EditTexts.PickedCleared.Now);
        dirty = true;
        Publish();
    });

    void AskEdit(EditShot shot, string words) {
        cutting++;
        editing = true;
        ShowWork();
        Note(words);
        dirty = true;
        Publish();
        EditAsked!(shot with { Edit = shot.Edit with { Seen = SeenForEdit } });
    }

    /// <summary>
    /// The file at <paramref name="old"/> was replaced by a new one made from it, now at <paramref name="now"/> (the same path, unless it
    /// has another ending), or put back (any thread; before the file is taken back). The list follows the path, and the file on screen
    /// opens where it was, moved by <paramref name="map"/> (the old video's times in the new one); its part goes (it was thrown away).
    /// </summary>
    public void FileReplaced(string old, string now, Func<double, double>? map, FileFacts? facts = null) => session.Post(() => {
        // Only a successful replacement can rebind the original file, even when the name stayed the same.
        if (items.Any(i => PathText.Same(i.Path, old)))
            items = items.Select(i => PathText.Same(i.Path, old) ? i with {
                Path = now, Name = PathText.NameOf(now), Size = facts?.Size ?? i.Size, Seen = facts,
                PlaylistOriginal = i.PlaylistOriginal != null ? facts : null
            } : i).ToList();
        if (index >= items.Count || !PathText.Same(items[index].Path, now)) return;
        if (letGo && map != null && letGoAt > 0) letGoAt = Math.Max(0, map(letGoAt));
        part.Clear();
        pickedParts.Clear();
        ApplyPartLoop(false);
        partSent = null;
        dirty = true;
        Publish();
    });
}
