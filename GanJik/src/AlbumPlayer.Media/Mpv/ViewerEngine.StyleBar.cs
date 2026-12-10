using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// The list of the five brightness types in the bar's row. The list of 180 opened only in the column of a thumbnail
// being made, so while a file was only looked at the 4 key went on to the next type as before, and with the
// brightness at 0 nothing showed of it. Now, while no thumbnail's column shows its own list, the five types take the
// bar's row in place of its buttons: no new row, nothing over the picture, the seek line stays. It is chosen the 180
// way: pointing at a type or ← → (↑ ↓) shows it at once; a click, Enter or 1 to 5 chooses it and closes; Esc puts
// back the type from before; the 4 key again goes to the next one; another key, or a press anywhere else, closes it
// with what shows. While spots are drawn the types are the spot's, as the [밝기 종류] buttons say.
public sealed partial class ViewerEngine {
    bool styleOpen, styleHint, styleClickClosed;
    LightStyle styleBefore;
    int hotStyle = -1;

    // The type the list is about: the chosen spot's (or the next one's) while spots are drawn, else the whole picture's.
    LightStyle StyleNow => spots.Editing ? spots.Style : style;

    /// <summary>The 4 key with the list chosen, while no thumbnail's column shows its own list (any thread): the five types open in
    /// the bar's row; open already, the next one. With no bar (full screen with the bar out of sight, a window too low for it) nothing
    /// is put over the picture: the next type, said in a line, as before.</summary>
    public void OpenStyleBar() => session.Post(() => {
        if (styleOpen) { StyleGo(1); return; }
        Arrange();
        if (!barVisible) { Run("brightnessStyle"); return; }
        styleBefore = StyleNow;
        styleHint = (spots.Editing ? spots.Field(0) : level) == 0;
        styleOpen = true;
        if (hot != OsdHit.None) SetHot(OsdHit.None);
        HidePreview();
        dirty = true;
        // (Where the row has no room for the line, it is said in the corner.)
        Arrange();
        // (A pointer resting where a type comes to lie does not show that type until it moves to another one.)
        hotStyle = pointerInside ? layout.StyleAt(pointer) : -1;
        if (styleHint && layout.StyleHint.IsEmpty) Note(StyleHintWords());
        Publish();
    });

    /// <summary>
    /// A key while the list is open (the screen thread asks; nothing waits, the player's worker does the rest): true when it is the
    /// list's. <paramref name="styleKey"/>: the key is the one that opens the list (the 4 key), which goes to the next type. Another key
    /// closes the list with what shows and goes on to do its own work.
    /// </summary>
    public bool StyleBarKey(KeyCode key, KeyMods mods, bool repeat, bool styleKey) {
        if (styleKey) { if (!repeat) session.Post(() => StyleGo(1)); return true; }
        if (mods == KeyMods.None) {
            switch (key) {
                case KeyCode.Left: case KeyCode.Up: session.Post(() => StyleGo(-1)); return true;
                case KeyCode.Right: case KeyCode.Down: session.Post(() => StyleGo(1)); return true;
                case KeyCode.Enter: if (!repeat) session.Post(() => CloseStyleBar(back: false)); return true;
                case KeyCode.Escape: if (!repeat) session.Post(() => CloseStyleBar(back: true)); return true;
            }
            int digit = key is >= KeyCode.D1 and <= KeyCode.D5 ? key - KeyCode.D1 : key is >= KeyCode.NumPad1 and <= KeyCode.NumPad5 ? key - KeyCode.NumPad1 : -1;
            if (digit >= 0) { if (!repeat) session.Post(() => StyleChoose(digit)); return true; }
        }
        session.Post(() => CloseStyleBar(back: false));
        return false;
    }

    /// <summary>The list closes with what shows (a press elsewhere in the window; any thread).</summary>
    public void CloseStyleList() => session.Post(() => CloseStyleBar(back: false));

    /// <summary>For the checks: the list of types is open in the bar.</summary>
    public bool StyleBarForChecks => styleOpen;

    // The type before or after the one showing (round the ends), shown at once.
    void StyleGo(int step) {
        if (!styleOpen) return;
        int count = Light.Order.Length, at = Math.Max(0, Array.IndexOf(Light.Order, StyleNow));
        PutStyle(Light.Order[((at + step) % count + count) % count]);
    }

    void StyleChoose(int index) {
        if (!styleOpen || index < 0 || index >= Light.Order.Length) return;
        PutStyle(Light.Order[index]);
        CloseStyleBar(back: false);
    }

    // Closed with what shows, or (Esc) with the type from before it opened.
    void CloseStyleBar(bool back) {
        if (!styleOpen) return;
        if (back) PutStyle(styleBefore);
        styleOpen = false;
        hotStyle = -1;
        if (hot == OsdHit.StyleChoice) SetHot(OsdHit.None);
        dirty = true;
        Publish();
    }

    // A type shown: the chosen spot's (or the next one's) while spots are drawn, else the whole picture's.
    void PutStyle(LightStyle to) {
        if (spots.Editing) {
            if (spots.Style == to) return;
            spots.SetStyle(to);
            SpotsChanged();
            return;
        }
        if (style == to) return;
        BeginStyleFade(to);
        dirty = true;
        Publish();
    }

    // What the bar's row shows while the list is open; null while it is not.
    StyleRow? StyleRowNow() {
        if (!styleOpen) return null;
        var order = Light.Order;
        var names = new string[order.Length];
        var shortNames = new string[order.Length];
        for (int i = 0; i < order.Length; i++) {
            names[i] = ViewerTexts.StyleName(order[i]).Now;
            shortNames[i] = order[i] switch {
                LightStyle.Dark => ViewerTexts.StyleDarkShort.Now, LightStyle.Even => ViewerTexts.StyleEvenShort.Now, _ => names[i],
            };
        }
        return new StyleRow(ViewerTexts.StyleBarLabel.Now, names, shortNames, Array.IndexOf(order, styleBefore), Array.IndexOf(order, StyleNow),
            -1, ViewerTexts.StyleListLag.Now, styleHint ? StyleHintWords() : "");
    }

    // "W·E로 밝기를 바꾸면 차이가 보여요", with the keys darker and brighter have now.
    string StyleHintWords() {
        var keys = new List<string>();
        foreach (string id in new[] { "darker", "brighter" }) if (KeyNow(id) is { Length: > 0 } key) keys.Add(key);
        if (keys.Count == 0) return ViewerTexts.StyleBarHintNoKey.Now;
        return ViewerTexts.StyleBarHint.Format(L.IsKorean ? string.Join("·", keys) + Ro(keys[^1]) : string.Join(L.P("·", " or "), keys));
    }

    // The tip of a type of the list: its whole name where the row shows it shorter.
    string StyleTip() {
        if (hotStyle < 0 || hotStyle >= Light.Order.Length) return "";
        return layout.StyleNames > 0 ? ViewerTexts.StyleName(Light.Order[hotStyle]).Now : "";
    }

    // The pointer on a type shows it at once (its tip comes after a while, as any tip of the bar).
    void StylePointed(int at) {
        if (at == hotStyle) return;
        hotStyle = at;
        tipShown = false;
        tipUntil = 0;
        tipAt = at >= 0 && StyleTip().Length > 0 ? Now + 650 : 0;
        dirty = true;
        if (at >= 0 && styleOpen) PutStyle(Light.Order[at]);
    }

    // A press while the list is open: on a type, it is that type's (chosen when let go); anywhere else the list closes with what shows,
    // and the press goes on to do its own work. True: the press is done with (the second press of a double click on a type, which has
    // closed the list already, does nothing to what lies there now).
    bool StylePressed(HostMouse kind, PointD p) {
        if (kind == HostMouse.LeftDouble && styleClickClosed) { styleClickClosed = false; return true; }
        styleClickClosed = false;
        if (!styleOpen) return false;
        if (layout.HitAt(p) != OsdHit.StyleChoice) { CloseStyleBar(back: false); return false; }
        // (A right-click on a type does nothing.)
        return kind == HostMouse.RightUp;
    }

    // A type clicked: chosen, and the list closes.
    void StyleClicked(PointD p) {
        int at = layout.StyleAt(p);
        if (at < 0) return;
        StyleChoose(at);
        styleClickClosed = true;
    }
}
