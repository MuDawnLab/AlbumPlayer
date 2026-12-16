using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// The original of a photo cut to the box drawn on it, in place (P, [Cut the original] under the box and in the
// controls). The view only asks: the window has it done behind (the file is let go of meanwhile and opened again when
// it is over) and says how it went. Ctrl+Z asks for it to be put back while the old photo is in the Recycle Bin.
public sealed partial class ViewerEngine {
    bool photoCutting;
    // What is being done to the photo is [Keep only this box as a new file] (the bar's line says so).
    bool photoNewFile;
    // The photo this view cut last, while the cut can be put back (Ctrl+Z, [Undo]).
    string? undoablePath;

    /// <summary>The photo to cut (raised on the worker); answered with <see cref="PhotoCutEnded"/>.</summary>
    public event Action<PhotoCutShot>? PhotoCutAsked;
    /// <summary>Only the box of this photo into a new file, the original staying as it is (raised on the worker); answered
    /// with <see cref="PhotoNewFileEnded"/>.</summary>
    public event Action<PhotoCutShot>? PhotoNewFileAsked;
    /// <summary>Ctrl+Z on this photo: the last cut of it is to be put back (raised on the worker); answered with <see cref="PhotoCutEnded"/>.</summary>
    public event Action<string>? UndoCutAsked;

    // A photo of a kind that can be cut, shown as itself (not a thumbnail of it), with a box on it.
    bool CanCutOriginal => coverShown == null && index < items.Count && items[index].Kind == MediaKind.Photo
        && PhotoCut.KindOf(items[index].Path) != PhotoCut.Kind.None && area.Area != null;

    void CutOriginal() {
        // (On a video the same key and button keep the box in a new file.)
        if (index < items.Count && coverShown == null && FileKinds.IsVideo(items[index].Path)) { CutBox(); return; }
        if (index >= items.Count || PhotoCutAsked == null || photoCutting) return;
        var item = items[index];
        if (item.Kind != MediaKind.Photo || coverShown != null) { Note(PhotoCutTexts.OnlyPhotos.Now); return; }
        if (PhotoCut.KindOf(item.Path) == PhotoCut.Kind.None) { Note(PhotoCutTexts.NotThisKind.Format(Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant())); return; }
        var box = area.Available ? enlargedArea ?? area.Area : null;
        if (box == null || !loaded || failed) { Note(PhotoCutTexts.NoBox.Now); return; }
        if (enlargedArea == null && BoxIsWholePhoto) { Note(PhotoCutTexts.WholeFirst.Now); return; }
        if (area.Editing) area.StopEditing(AreaViewNow);
        photoCutting = true;
        photoNewFile = false;
        ShowWork();
        Note(PhotoCutTexts.Begun.Now);
        PhotoCutAsked(new PhotoCutShot(item.Path, box, SeenForEdit));
    }

    // [Keep only this box as a new file] under a photo's box: the same checks as cutting the original.
    void PhotoBoxToNewFile() {
        if (index >= items.Count || PhotoNewFileAsked == null || photoCutting) return;
        var item = items[index];
        if (item.Kind != MediaKind.Photo || coverShown != null) { Note(PhotoCutTexts.OnlyPhotos.Now); return; }
        if (PhotoCut.KindOf(item.Path) == PhotoCut.Kind.None) { Note(PhotoCutTexts.NotThisKind.Format(Path.GetExtension(item.Path).TrimStart('.').ToUpperInvariant())); return; }
        var box = area.Available ? enlargedArea ?? area.Area : null;
        if (box == null || !loaded || failed) { Note(PhotoCutTexts.NoBox.Now); return; }
        if (enlargedArea == null && BoxIsWholePhoto) { Note(PhotoCutTexts.WholeFirst.Now); return; }
        if (area.Editing) area.StopEditing(AreaViewNow);
        photoCutting = true;
        photoNewFile = true;
        ShowWork();
        Note(PhotoCutTexts.NewFileBegun.Now);
        PhotoNewFileAsked(new PhotoCutShot(item.Path, box, SeenForEdit));
    }

    /// <summary>
    /// The new file of a photo's box is made, or could not be (any thread): what the corner says ("": nothing), with
    /// <paramref name="action"/> at its end when there is one ([Original to Recycle Bin]). The box stays: the original is as it was.
    /// </summary>
    public void PhotoNewFileEnded(string words, string action = "", Action? run = null) => session.Post(() => {
        photoCutting = false;
        photoNewFile = false;
        ShowWork();
        if (action.Length > 0 && run != null && words.Length > 0 && !offerOn) ActionLine(words, action, run);
        else Note(words);
    });

    void UndoCut() {
        if (index >= items.Count || UndoCutAsked == null || photoCutting) return;
        photoCutting = true;
        ShowWork();
        UndoCutAsked(items[index].Path);
    }

    // Ctrl+Z brings back the box that was just cleared; with none to bring back, on the photo this view has just cut, it puts the
    // cut back. True: it did that.
    bool UndoCutInstead(bool repeat) {
        if (undoablePath is not { } cut || deletedArea != null || area.Area != null || index >= items.Count || !PathText.Same(items[index].Path, cut)) return false;
        if (!repeat) UndoCut();
        return true;
    }

    /// <summary>
    /// It is over (any thread). <paramref name="done"/>: the photo at <paramref name="path"/> is another one now (cut, or put back), so
    /// the box that was drawn on the old one goes, if it is still the one shown. <paramref name="undo"/>: it was cut, and Ctrl+Z puts it
    /// back. What the corner says ("": nothing), with [Undo] at its end then.
    /// </summary>
    public void PhotoCutEnded(string path, bool done, string words, bool undo = false) => session.Post(() => {
        photoCutting = false;
        photoNewFile = false;
        // (A cut that was put back has nothing to undo any more; a new cut can be undone.)
        if (done) undoablePath = undo ? path : null;
        bool shown = index < items.Count && PathText.Same(items[index].Path, path);
        if (done && shown) {
            LeaveAreaView();
            area.Clear();
            deletedArea = null;
        }
        ShowWork();
        if (undo && shown && words.Length > 0 && !offerOn) ActionLine(words, PhotoCutTexts.Undo.Now, UndoCut);
        else Note(words);
    });
}
