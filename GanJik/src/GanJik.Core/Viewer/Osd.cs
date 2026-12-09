namespace GanJik.Core;

/// <summary>What a place inside the video does when it is clicked.</summary>
public enum OsdHit {
    None, Seek, Volume, Mute, Play, Previous, Next, Album, CoverWindow, SetCover, Controls, Close, Bar,
    TitleBar, TitleMinimize, TitleWindowed, TitleClose, AreaDone, AreaOne, AreaTwo, AreaThree, AreaFree, AreaMore,
    /// <summary>[Crop the original to this box] in the row under the box, for a photo; for a video, [Keep only this box as
    /// a new file] (23).</summary>
    AreaCut,
    /// <summary>A photo's [Keep only this box as a new file], and its [Shape and size].</summary>
    AreaNew, AreaSize,
    /// <summary>The line in the corner that can be clicked ("minimize the folder window now").</summary>
    Offer,
    /// <summary>The scissors in the bar: a video's part into a new file, a photo's original to a box.</summary>
    Cut,
    /// <summary>A part marked to be taken out, red on the seek line: a click keeps it after all.</summary>
    Removed,
    /// <summary>[Take this part out] and [New file without them], beside the scissors while they have something to do.</summary>
    RemovePart, RemoveSave,
    /// <summary>Multi-part join (207-8): [Add this part], [N parts] list popup, and [Join into a new file], in the bar row.</summary>
    PickPart, PickedList, JoinPicked,
    /// <summary>One of the five brightness types in the bar's row while their list is open: which one, <see
    /// cref="OsdLayout.StyleAt"/>.</summary>
    StyleChoice,
    /// <summary>Compact background-queue progress chip in the top-right corner (click opens QueueWindow).</summary>
    WorkChip,
    /// <summary>[Reduce lag] in the small window that comes up in the corner by the bar when a lag was judged.</summary>
    LagFix,
    /// <summary>The X of that small window: it goes, and does not come up again for this file.</summary>
    LagHintClose,
}

/// <summary>One button of the row under a box that is being drawn.</summary>
public readonly record struct AreaButton(OsdHit Hit, string Text, bool Chosen, bool Pale = false);

/// <summary>
/// The list of the five brightness types, in the bar's row in place of its buttons while it is open: what it says
/// before them, their names (and shorter ones for a narrow window), the one in force when it opened (✓), the one
/// showing now, the words beside the one that may lag, and the line said when the brightness is 0 ("" for none).
/// </summary>
public sealed record StyleRow(string Label, IReadOnlyList<string> Names, IReadOnlyList<string> ShortNames, int Checked, int At, int LagAt, string Lag, string Hint);

/// <summary>Everything that decides what is drawn inside the video at one moment. Made by the player's worker.</summary>
public sealed record OsdState {
    public SizeD Size { get; init; }
    /// <summary>Screen scale × "text and button size": every size below is multiplied by it.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>The keys those two buttons have now ("." and "/"); "" for none.</summary>
    public string CoverWindowKey { get; init; } = ".";
    public string SetCoverKey { get; init; } = "/";
    /// <summary>The keys of the file before and the file after ("K" and "L"); "" for none.</summary>
    public string PreviousKey { get; init; } = "K";
    public string NextKey { get; init; } = "L";
    public string FileName { get; init; } = "";
    /// <summary>"3 / 120": where the file is among the ones being looked through.</summary>
    public string Count { get; init; } = "";
    public bool HasPrevious { get; init; }
    public bool HasNext { get; init; }

    /// <summary>A video, a GIF or a moving WebP is on (it has a length and can be paused).</summary>
    public bool Motion { get; init; }
    /// <summary>A photo is on: the bar is the same as a video's, with what a photo has no use for drawn pale.</summary>
    public bool Still { get; init; }
    public double PositionMs { get; init; }
    public double DurationMs { get; init; }
    public bool Paused { get; init; }
    public bool HasSound { get; init; }
    public double Volume { get; init; } = 100;
    public bool Muted { get; init; }
    public double AudioDelay { get; init; }
    public double? PartStartMs { get; init; }
    public double? PartEndMs { get; init; }
    /// <summary>Where the part really begins when it is cut with the quality as it is (the key picture before its start),
    /// when that is before the start: shown pale beside the start's mark. Null: it begins at the start.</summary>
    public double? CutStartMs { get; init; }

    public bool BarVisible { get; init; }
    /// <summary>The bar is drawn light: the large view's colors are light and the bar has its own strip under the picture
    /// in a window. Over the picture, and in full screen, it is dark whatever the colors.</summary>
    public bool LightBar { get; init; }
    public bool TitleVisible { get; init; }
    public OsdHit Hot { get; init; }
    public OsdHit Pressed { get; init; }
    /// <summary>The name of the button under the pointer, once the pointer has rested on it.</summary>
    public string Tip { get; init; } = "";
    /// <summary>What work behind is doing ("saving…"), shown in the bar; "" for none.</summary>
    public string Work { get; init; } = "";
    /// <summary>Compact non-intrusive background queue progress chip shown in the top-right corner; "" when idle.</summary>
    public string WorkChip { get; init; } = "";
    /// <summary>True when the unified queue is paused (changes the chip's indicator dot color).</summary>
    public bool WorkChipPaused { get; init; }
    /// <summary>True when finished jobs contain errors (highlights the chip in red/orange).</summary>
    public bool WorkChipError { get; init; }

    public IReadOnlyList<(string Label, string Value)> Info { get; init; } = [];
    public string Note { get; init; } = "";
    public double NoteOpacity { get; init; }
    /// <summary>A line that stays until something replaces it (loading, could not open).</summary>
    public string Status { get; init; } = "";
    /// <summary>A line in the corner that can be clicked: what it says, and the underlined words that do it; "" for none.</summary>
    public string Offer { get; init; } = "";
    public string OfferAction { get; init; } = "";
    public double OfferOpacity { get; init; }
    /// <summary>The line keeps clear of where the full-screen title bar comes down, whether that is down or not: the
    /// pointer going to the line never has the title bar come between.</summary>
    public bool OfferUnderTitle { get; init; }

    public bool AreaAvailable { get; init; }
    public bool AreaEditing { get; init; }
    public bool AreaEnlarged { get; init; }
    /// <summary>A box is drawn and stands ready (not being drawn or changed): [Set as the thumbnail] says the box.</summary>
    public bool BoxReady { get; init; }
    /// <summary>The file on screen can be cut (a video, or a JPG or PNG photo as itself): the scissors are not pale.</summary>
    public bool CutCan { get; init; }
    /// <summary>The parts of the video marked to be taken out, in order.</summary>
    public IReadOnlyList<RemovedMark> Removed { get; init; } = [];
    /// <summary>The parts of the video picked to be joined in order (207-8).</summary>
    public IReadOnlyList<Part> Picked { get; init; } = [];
    /// <summary>What the scissors say: [Set a part] (a video), [Crop to a box] (a photo).</summary>
    public string CutLabel { get; init; } = "";
    /// <summary>The button is a photo's [Crop to a box]: drawn as scissors where it has no room for its words. Otherwise it is
    /// [Set a part], also used to repeat a part, drawn as a part on a line ([—]).</summary>
    public bool CutPhoto { get; init; }
    /// <summary>The key of [Set a part] ("'"); "" for none (or on a photo).</summary>
    public string CutKey { get; init; } = "";
    /// <summary>A part is begun on a video: [Throw this part away] and [Keep only this part as a new file] are beside the
    /// scissors, pale until <see cref="PartReady"/>.</summary>
    public bool PartButtons { get; init; }
    /// <summary>The part is whole and not the whole video: the two buttons work.</summary>
    public bool PartReady { get; init; }
    /// <summary>The keys of the two buttons ("\" and "]"); "" for none.</summary>
    public string DiscardKey { get; init; } = "";
    public string KeepPartKey { get; init; } = "";
    /// <summary>Which of <see cref="Removed"/> is under the pointer (-1: none).</summary>
    public int HotRemoved { get; init; } = -1;
    /// <summary>The list of brightness types, in the bar's row while it is open; null while it is not.</summary>
    public StyleRow? Styles { get; init; }
    /// <summary>Which of the list's types is under the pointer (-1: none).</summary>
    public int HotStyle { get; init; } = -1;
    /// <summary>The file could not be opened: said large in the middle, with a small line under it ("": opened).</summary>
    public string Unopened { get; init; } = "";
    public string UnopenedNote { get; init; } = "";
    /// <summary>The box's corners on screen (clockwise from its top left), or null for no box.</summary>
    public PointD[]? AreaCorners { get; init; }
    /// <summary>The box's shape in words ("9:16"), said at its corner while it is drawn; "" for none.</summary>
    public string AreaShapeName { get; init; } = "";
    /// <summary>The box can be changed: its corner pieces and bars are drawn.</summary>
    public bool AreaHandles { get; init; }
    /// <summary>The handle of the box under the pointer, or the one that is held.</summary>
    public FrameEdges AreaHot { get; init; }
    /// <summary>The box is being moved or resized.</summary>
    public bool AreaThirds { get; init; }
    /// <summary>Where the row under the box goes (its top left), or null while it is not shown.</summary>
    public PointD? AreaDoneAt { get; init; }
    public IReadOnlyList<AreaButton> AreaRow { get; init; } = [];
    /// <summary>The lines of the spots that are being drawn, and the chosen one's handles.</summary>
    public IReadOnlyList<SpotLook.Piece> Spots { get; init; } = [];
    /// <summary>The line being drawn to level the picture, from where the press was to the pointer; null for none.</summary>
    public (PointD From, PointD To)? LevelLine { get; init; }
    /// <summary>What to do while the way to level with a line is on (one short line at the top); "" while it is not.</summary>
    public string LevelHint { get; init; } = "";
    /// <summary>What is outside the box stays as bright as it is (the picture zooms with the frame).</summary>
    public bool AreaBright { get; init; }
    /// <summary>A thumbnail that is there already is being changed: the button that sets it saves the change.</summary>
    public bool CoverSaves { get; init; }
    /// <summary>A thumbnail is being made here: its own row has [Save] and the fold, so the two thumbnail buttons of the
    /// bar, which would do the same, are not there.</summary>
    public bool CoverOpen { get; init; }

    /// <summary>The scene under the pointer on the seek bar, or null when the pointer is not on it.</summary>
    public double? PreviewMs { get; init; }
    public double PreviewX { get; init; }
    /// <summary>The size of the small picture shown above the bar for that time (0: none yet).</summary>
    public SizeD PreviewPicture { get; init; }
    /// <summary>Pixels at the left and right edges of the video covered by a column of thumbnails or made files floating over
    /// it (full screen). The small picture above the seek bar and its tip are kept out from under them.</summary>
    public double PreviewCoverLeft { get; init; }
    public double PreviewCoverRight { get; init; }
    /// <summary>A lag was judged a moment ago and LagAutoHint is on: the small window with a line, [Reduce lag] and X, in the corner
    /// by the bar's right end (the bar itself has no button for it).</summary>
    public bool ShowLagFix { get; init; }
}

/// <summary>Where things are inside the video: the same places are drawn and hit.</summary>
public sealed class OsdLayout {
    public readonly List<(OsdHit Hit, RectD Rect)> Regions = new();
    public RectD Bar, Track, VolumeTrack, TitleBar, Time, CaptionArea, Done, Offer, WorkChip;
    /// <summary>The offer's underlined words are on a line of their own (the window is narrow).</summary>
    public bool OfferTwoLines;
    /// <summary>What is in the bar but does nothing for the file that is on (a photo's seek line, a silent video's volume).</summary>
    public readonly HashSet<OsdHit> Pale = new();
    public double TrackY;
    /// <summary>Where the seek-bar preview's small picture goes (the player lays it there); empty for none.</summary>
    public RectD Preview;
    public double U = 1;
    public bool ShowVolume, ShowCaption, ShowTimeTotal;
    /// <summary>The cut button shows its word alone (wide enough); when false it shows the scissors icon alone.</summary>
    public bool CutWords;
    /// <summary>The album button shows its word alone (wide enough); when false it shows the grid icon alone.</summary>
    public bool AlbumWords;
    /// <summary>What the part's buttons say: with their keys where there is room, else short.</summary>
    public string DiscardWords = "", KeepPartWords = "", PickWords = "", PickedListWords = "", JoinPickedWords = "";
    /// <summary>The small window that says the video stuttered (empty: not shown); its line ("" where the window is too narrow for
    /// it) and what its [Reduce lag] says ("렉 줄이기" or short "렉").</summary>
    public RectD LagHint;
    public string LagHintWords = "", LagFixWords = "";
    /// <summary>Where each part marked to be taken out can be clicked, in the order of <see cref="OsdState.Removed"/>.</summary>
    public readonly List<RectD> RemovedBands = new();

    /// <summary>Which part marked to be taken out is at this place (-1: none).</summary>
    public int RemovedAt(PointD p) {
        for (int i = RemovedBands.Count - 1; i >= 0; i--) if (RemovedBands[i].Contains(p)) return i;
        return -1;
    }

    /// <summary>Where each brightness type of the open list can be clicked, in <see cref="Light.Order"/>'s order.</summary>
    public readonly List<RectD> StyleBands = new();
    /// <summary>How the types are named in the row: 0 in full, 1 shorter, 2 only by their number (a narrow window).</summary>
    public int StyleNames;
    /// <summary>Where the row's own words are (empty: not shown, no room): what it is before the types, the words beside the one that
    /// may lag, and the line said when the brightness is 0.</summary>
    public RectD StyleLabel, StyleLag, StyleHint;

    /// <summary>Which brightness type of the open list is at this place (-1: none).</summary>
    public int StyleAt(PointD p) {
        for (int i = 0; i < StyleBands.Count; i++) if (StyleBands[i].Contains(p)) return i;
        return -1;
    }

    public OsdHit HitAt(PointD p) {
        // Later regions lie on top of earlier ones.
        for (int i = Regions.Count - 1; i >= 0; i--) if (Regions[i].Rect.Contains(p)) return Pale.Contains(Regions[i].Hit) ? OsdHit.Bar : Regions[i].Hit;
        return OsdHit.None;
    }

    public RectD Of(OsdHit hit) {
        foreach (var (h, rect) in Regions) if (h == hit) return rect;
        return RectD.Empty;
    }

    /// <summary>The time a place on the seek bar means.</summary>
    public double TimeAt(double x, double durationMs) =>
        Track.Width <= 0 ? 0 : Math.Clamp((x - Track.Left) / Track.Width, 0, 1) * durationMs;

    /// <summary>The volume (0..100) a place on the volume line means.</summary>
    public double VolumeAt(double x) => VolumeTrack.Width <= 0 ? 0 : Math.Clamp((x - VolumeTrack.Left) / VolumeTrack.Width, 0, 1) * 100;
}

/// <summary>The four layers mpv draws, each a list of ASS events; "" removes a layer.</summary>
public sealed record OsdFrame(string Area, string Bar, string Corner, string Title) {
    /// <summary>Where the things drawn in all four layers lie (pixels of the video area), worked out only when asked.</summary>
    public Func<IEnumerable<RectD>> Parts { get; init; } = () => [];
}

/// <summary>
/// Draws the large view's controls inside the video (design 7.3): the bar (seek line, time, volume, buttons,
/// their tips), the marked part, the "where to cut" box, the corner note, the file information and the full-screen
/// title bar. It is plain arithmetic: given a state it says where everything is (<see cref="Layout"/>) and what
/// to draw (<see cref="Draw"/>), so the place that is drawn and the place that is hit are the same numbers.
/// </summary>
public sealed class OsdRenderer {
    public static readonly OsdColor Accent = new(0x4C, 0x9A, 0xFF);
    /// <summary>The parts taken out of a video.</summary>
    public static readonly OsdColor Cutaway = new(0xE5, 0x48, 0x4D);
    /// <summary>The parts picked to be joined into one video (207-8).</summary>
    public static readonly OsdColor Picked = new(0x30, 0xB8, 0x7A);
    static readonly OsdColor Panel = new(0x10, 0x12, 0x15, 0.82), Text = new(255, 255, 255, 0.96), Dim = new(255, 255, 255, 0.62);

    readonly ITextMeasure measure;
    public OsdRenderer(ITextMeasure? measure = null) { this.measure = measure ?? EstimatedText.Instance; }

    public const double BarHeight = 78, TitleHeight = 32, FontSize = 16, SmallFont = 14;

    public static double BarHeightFor(double scale) => Math.Round(BarHeight * scale);

    double W(string text, double size, bool bold = false) => measure.Width(text, size, bold);

    /// <summary>Two layouts of the bar (the same state at two widths) have the same things in them: nothing of the wider
    /// one is gone or shorter in the narrower one. (A column beside the video may only be open where this holds.)</summary>
    public static bool SameThings(OsdLayout wide, OsdLayout narrow) {
        if (wide.ShowVolume != narrow.ShowVolume || wide.ShowCaption != narrow.ShowCaption || wide.ShowTimeTotal != narrow.ShowTimeTotal || wide.Time.Width != narrow.Time.Width) return false;
        foreach (var (hit, _) in wide.Regions) if (narrow.Of(hit).IsEmpty) return false;
        return true;
    }

    public OsdLayout Layout(OsdState s) {
        var l = new OsdLayout { U = s.Scale };
        double u = s.Scale, width = s.Size.Width, height = s.Size.Height;
        if (width <= 0 || height <= 0) return l;
        double font = FontSize * u;

        if (s.TitleVisible) {
            l.TitleBar = new RectD(0, 0, width, Math.Round(TitleHeight * u));
            l.Regions.Add((OsdHit.TitleBar, l.TitleBar));
            double b = Math.Round(46 * u), x = width;
            foreach (var hit in new[] { OsdHit.TitleClose, OsdHit.TitleWindowed, OsdHit.TitleMinimize }) {
                x -= b;
                l.Regions.Add((hit, new RectD(x, 0, b, l.TitleBar.Height)));
            }
        }

        // (The underlined words may stand alone: "go to that scene of the original".)
        if (s.Offer.Length > 0 || s.OfferAction.Length > 0) {
            double offerX = Math.Round(14 * u), offerTop = Math.Round(12 * u) + (s.OfferUnderTitle || s.TitleVisible ? Math.Round(TitleHeight * u) : 0), line = Math.Round(font * 1.42);
            // mpv may draw the words wider than they measure (about 6% once, cause not found): the choice of two lines and the
            // place that can be clicked allow a tenth more. (The words themselves can't lie over each other: one line is one text
            // that mpv lays out, see DrawCorner.)
            const double spare = 1.1;
            double words = s.Offer.Length > 0 ? W(s.Offer, font, true) : 0, between = s.Offer.Length > 0 ? W("  ", font, true) : 0, action = W(s.OfferAction, font, true), around = Math.Round(4 * u);
            l.OfferTwoLines = offerX + (words + between + action) * spare > width - offerX;
            l.Offer = l.OfferTwoLines ? new RectD(offerX - around, offerTop - around, Math.Ceiling(Math.Max(words, action) * spare) + around * 2, line * 2 + around * 2)
                : new RectD(offerX - around, offerTop - around, Math.Ceiling((words + between + action) * spare) + around * 2, line + around * 2);
            l.Regions.Add((OsdHit.Offer, l.Offer));
        }

        if (s.AreaDoneAt is { } done) {
            var size = AreaRowSize(s.AreaRow, u);
            l.Done = new RectD(done.X, done.Y, size.Width, size.Height);
            // (The row's own ground: a press between two buttons draws nothing.)
            l.Regions.Add((OsdHit.Bar, l.Done));
            double x = done.X + Math.Round(4 * u), tall = size.Height - Math.Round(8 * u);
            foreach (var button in s.AreaRow) {
                double wide = AreaButtonWidth(button, u);
                l.Regions.Add((button.Hit, new RectD(x, done.Y + Math.Round(4 * u), wide, tall)));
                x += wide + Math.Round(4 * u);
            }
        }

        if (s.WorkChip.Length > 0) {
            double chipFont = SmallFont * u;
            double dotRoom = Math.Round(14 * u), padX = Math.Round(12 * u), chipH = Math.Round(26 * u);
            double maxChipW = Math.Max(Math.Round(120 * u), width * 0.48);
            double chipW = Math.Min(maxChipW, Math.Ceiling(W(s.WorkChip, chipFont) * 1.06) + dotRoom + padX * 2);
            double chipX = Math.Max(Math.Round(14 * u), width - Math.Round(14 * u) - chipW);
            double chipY = Math.Round(12 * u) + (s.TitleVisible ? Math.Round(TitleHeight * u) : 0);
            l.WorkChip = new RectD(chipX, chipY, chipW, chipH);
            l.Regions.Add((OsdHit.WorkChip, l.WorkChip));
        }

        if (s.ShowLagFix) LayoutLagHint(l, s, u, width, height, font);

        if (!s.BarVisible) return l;
        double barHeight = BarHeightFor(u), top = height - barHeight, pad = Math.Round(12 * u), gap = Math.Round(6 * u);
        l.Bar = new RectD(0, top, width, barHeight);
        l.Regions.Add((OsdHit.Bar, l.Bar));
        double rowY = top + Math.Round(51 * u), buttonHeight = Math.Round(30 * u);
        RectD Button(double x, double w) => new(x, rowY - buttonHeight / 2, w, buttonHeight);

        // The list of brightness types has the row to itself while it is open: no new row, nothing over the picture. The seek
        // line above it stays as it is.
        if (s.Styles is { } styles) {
            LayoutStyles(l, styles, u, width, pad, gap, rowY, buttonHeight);
            LayoutTrack(l, s, top, width, pad);
            return l;
        }

        // 1) Center group: K / L (Previous, optional count caption, Next) fixed at the exact horizontal center of the window.
        double closeWidth = W(ViewerTexts.Close.Now, font) + Math.Round(22 * u);
        double controlsWidth = Math.Round(34 * u);
        double playWidth = Math.Round(36 * u), muteWidth = Math.Round(30 * u), volLine = Math.Round(78 * u);
        double iconBtnW = Math.Round(34 * u);
        double arrow = Math.Max(Math.Round(40 * u), Math.Ceiling(Math.Max(W(BackWords(s), font), W(OnWords(s), font))) + Math.Round(16 * u));
        bool hasNav = s.HasPrevious || s.HasNext || s.Count.Length > 0;
        double navStart = width / 2, navEnd = width / 2, navGroup = 0, captionWidth = 0;
        if (hasNav) {
            string caption = Caption(s);
            double wantCap = CaptionRoom(caption, font);
            bool capAllowed = wantCap >= Math.Round(40 * u);
            double withCapW = arrow * 2 + (capAllowed ? wantCap + gap * 4 : gap);
            double plainW = arrow * 2 + gap;
            double capStart = Math.Round(width / 2 - withCapW / 2);
            double capEnd = capStart + withCapW;
            double plainStart = Math.Round(width / 2 - plainW / 2);
            double plainEnd = plainStart + plainW;
            double rightMin = closeWidth + gap + controlsWidth + (!s.CoverOpen ? gap + iconBtnW : 0);
            double leftMin = pad + playWidth + gap + TimeWidth(TimeText.Stamp(0), font) + gap * 2 + muteWidth + gap + iconBtnW + gap;
            if (capAllowed && capStart >= leftMin && capEnd <= width - pad - rightMin - gap) {
                l.ShowCaption = true;
                captionWidth = wantCap;
                navGroup = withCapW;
                navStart = capStart;
                navEnd = capEnd;
            } else if (plainStart >= pad + playWidth + gap && plainEnd <= width - pad - closeWidth - gap - controlsWidth - gap) {
                l.ShowCaption = false;
                navGroup = plainW;
                navStart = plainStart;
                navEnd = plainEnd;
            } else {
                hasNav = false;
            }
        }
        if (hasNav) {
            l.Regions.Add((OsdHit.Previous, Button(navStart, arrow)));
            if (l.ShowCaption) l.CaptionArea = new RectD(navStart + arrow + gap * 2, rowY - buttonHeight / 2, captionWidth, buttonHeight);
            l.Regions.Add((OsdHit.Next, Button(navStart + navGroup - arrow, arrow)));
        }

        // 2) Right end: close, controls, cut (text only when wide, scissors icon only when narrow), part buttons, thumbnails.
        // Never crosses centerEnd + gap so K/L stays locked at center regardless of right-side width.
        double right = width - pad;
        double rightLimit = hasNav ? navEnd + gap : pad + playWidth + gap;
        right -= closeWidth;
        l.Regions.Add((OsdHit.Close, Button(right, closeWidth)));
        right -= controlsWidth + gap;
        l.Regions.Add((OsdHit.Controls, Button(right, controlsWidth)));
        // ([Set as the thumbnail] is as wide as the wider of its two names, so nothing moves when the name changes.)
        string screenName = WithKey(CoverTexts.SetNow, s.SetCoverKey), boxName = WithKey(CoverTexts.SetBoxNow, s.SetCoverKey);
        var named = new[] {
            (OsdHit.SetCover, W(boxName, font) > W(screenName, font) ? boxName : screenName),
            (OsdHit.CoverWindow, WithKey(CoverTexts.OpenWindow, s.CoverWindowKey)),
        };
        if (!s.CoverOpen) {
            string cutLabel = CutText(s);
            // Text only when wide enough (no scissors icon beside text); scissors icon only when narrow.
            double small = iconBtnW, wide = W(cutLabel, font) + Math.Round(22 * u);
            bool AllFit(double from) {
                foreach (var (_, words) in named) {
                    double one = W(words, font) + Math.Round(22 * u);
                    if (from - one - gap < rightLimit) return false;
                    from -= one + gap;
                }
                return true;
            }
            double cut = !s.PartButtons && s.Picked.Count == 0 && AllFit(right - wide - gap) ? wide : small;
            if (right - cut - gap >= rightLimit) {
                right -= cut + gap;
                l.Regions.Add((OsdHit.Cut, Button(right, cut)));
                l.CutWords = cut == wide;
            }
            bool hasPicked = s.Picked.Count > 0;
            if (s.PartButtons || hasPicked) {
                string listLong = s.Picked.Count == 1 ? EditTexts.PickedListOne.Now : EditTexts.PickedList.Format(s.Picked.Count);
                string listShort = EditTexts.PickedListShort.Format(s.Picked.Count);
                // Order in this list is right-to-left (closest to the cut button first).
                var buttons = new List<(OsdHit Hit, string Long, string Short)>(5);
                if (s.PartButtons) {
                    buttons.Add((OsdHit.PickPart, EditTexts.Pick.Now, EditTexts.PickShort.Now));
                    buttons.Add((OsdHit.RemoveSave, WithKey(CutTexts.Button, s.KeepPartKey), CutTexts.ButtonShort.Now));
                    buttons.Add((OsdHit.RemovePart, WithKey(CutTexts.Discard, s.DiscardKey), CutTexts.DiscardShort.Now));
                }
                if (hasPicked) {
                    buttons.Add((OsdHit.JoinPicked, EditTexts.JoinPicked.Now, EditTexts.JoinPickedShort.Now));
                    buttons.Add((OsdHit.PickedList, listLong, listShort));
                }
                double Need(IEnumerable<(OsdHit Hit, string Long, string Short)> list, bool longOnes) =>
                    list.Sum(b => W(longOnes ? b.Long : b.Short, font) + Math.Round(22 * u) + gap);
                bool longOnes = right - Need(buttons, true) >= rightLimit;
                bool fit = longOnes || right - Need(buttons, false) >= rightLimit;
                if (!fit && s.PartButtons && hasPicked) {
                    buttons = buttons.Where(b => b.Hit is OsdHit.PickPart or OsdHit.JoinPicked or OsdHit.PickedList).ToList();
                    fit = right - Need(buttons, false) >= rightLimit;
                }
                if (fit) {
                    foreach (var b in buttons) {
                        string words = longOnes ? b.Long : b.Short;
                        switch (b.Hit) {
                            case OsdHit.RemovePart: l.DiscardWords = words; break;
                            case OsdHit.RemoveSave: l.KeepPartWords = words; break;
                            case OsdHit.PickPart: l.PickWords = words; break;
                            case OsdHit.PickedList: l.PickedListWords = words; break;
                            case OsdHit.JoinPicked: l.JoinPickedWords = words; break;
                        }
                        double one = W(words, font) + Math.Round(22 * u);
                        right -= one + gap;
                        l.Regions.Add((b.Hit, Button(right, one)));
                    }
                }
            }
        }
        foreach (var (hit, words) in named) {
            if (s.CoverOpen) continue;
            double wide = W(words, font) + Math.Round(22 * u);
            if (right - wide - gap < rightLimit) break;
            right -= wide + gap;
            l.Regions.Add((hit, Button(right, wide)));
        }

        // 3) Album button immediately to the left of K/L (or to the left of the right-side buttons when there is only 1 file).
        // Text only when wide enough; grid icon only when narrow (no icon+text together).
        double albumAnchorRight = hasNav ? navStart - gap : right - gap;
        double albumTextW = W(ViewerTexts.AlbumButton.Now, font) + Math.Round(22 * u);
        double leftBaseMin = pad + playWidth + gap + TimeWidth(TimeText.Stamp(0), font) + gap * 2 + muteWidth + gap;
        double leftWithVol = leftBaseMin + volLine + gap;
        // Show text only when the window has comfortable room for left controls + album text; otherwise grid icon only.
        bool albumUseText = albumAnchorRight - albumTextW >= leftWithVol + gap && width >= Math.Round(980 * u);
        double albumW = albumUseText ? albumTextW : iconBtnW;
        double albumLeft = albumAnchorRight;
        if (albumAnchorRight - albumW >= pad + playWidth + gap) {
            albumLeft = albumAnchorRight - albumW;
            l.AlbumWords = albumUseText;
            l.Regions.Add((OsdHit.Album, Button(albumLeft, albumW)));
        }

        // 4) Left end: play, time, mute, volume slider (bounded by albumLeft - gap so nothing overlaps).
        // Audio sync button was moved to the right-click Sound section.
        if (!s.Motion) { l.Pale.Add(OsdHit.Play); l.Pale.Add(OsdHit.Seek); }
        if (!s.Motion || !s.HasSound) { l.Pale.Add(OsdHit.Mute); l.Pale.Add(OsdHit.Volume); }
        double leftLimit = albumLeft - gap;
        double left = pad;
        {
            if (left + playWidth <= leftLimit) {
                l.Regions.Add((OsdHit.Play, Button(left, playWidth)));
                left += playWidth + gap;
            }
            string total = TimeText.Stamp(s.DurationMs);
            double one = TimeWidth(total, font), both = one * 2 + W(" / ", font);
            l.ShowTimeTotal = left + both + gap * 2 + muteWidth + Math.Round(2 * u) + volLine <= leftLimit;
            double timeWidth = l.ShowTimeTotal ? both : one;
            if (left + timeWidth <= leftLimit) {
                l.Time = new RectD(left, rowY - buttonHeight / 2, timeWidth, buttonHeight);
                left += timeWidth + gap * 2;
            }
            if (left + muteWidth <= leftLimit) {
                l.Regions.Add((OsdHit.Mute, Button(left, muteWidth)));
                left += muteWidth + Math.Round(2 * u);
                if (left + volLine <= leftLimit) {
                    l.ShowVolume = true;
                    l.VolumeTrack = new RectD(left + Math.Round(4 * u), rowY - Math.Round(2 * u), volLine - Math.Round(8 * u), Math.Round(4 * u));
                    l.Regions.Add((OsdHit.Volume, new RectD(left, rowY - buttonHeight / 2, volLine, buttonHeight)));
                    left += volLine + gap;
                }
            }
        }

        LayoutTrack(l, s, top, width, pad);
        return l;
    }

    // The seek line at the top of the bar, the parts taken out on it, and the small picture of the place pointed at above the bar.
    static void LayoutTrack(OsdLayout l, OsdState s, double top, double width, double pad) {
        double u = s.Scale;
        {
            double x0 = pad + Math.Round(2 * u), x1 = width - pad - Math.Round(2 * u);
            l.TrackY = top + Math.Round(16 * u);
            l.Track = new RectD(x0, l.TrackY - Math.Round(2 * u), Math.Max(1, x1 - x0), Math.Round(4 * u));
            l.Regions.Add((OsdHit.Seek, new RectD(0, top, width, Math.Round(30 * u))));
            // The parts taken out lie on the seek line (a click on one keeps it after all); a short one is still wide enough to hit.
            if (s.Motion && s.DurationMs > 0) {
                foreach (var mark in s.Removed) {
                    double a = x0 + Math.Clamp(mark.StartMs / s.DurationMs, 0, 1) * (x1 - x0), b = x0 + Math.Clamp(mark.EndMs / s.DurationMs, 0, 1) * (x1 - x0);
                    double least = Math.Round(10 * u);
                    if (b - a < least) { double middle = (a + b) / 2; a = middle - least / 2; b = middle + least / 2; }
                    var band = new RectD(a, l.TrackY - Math.Round(8 * u), b - a, Math.Round(16 * u));
                    l.RemovedBands.Add(band);
                    l.Regions.Add((OsdHit.Removed, band));
                }
            }
            if (s.Motion && s.PreviewMs.HasValue && s.PreviewPicture.Width > 0) {
                double pw = s.PreviewPicture.Width, ph = s.PreviewPicture.Height;
                // Just the picture, above the bar, with its time inside it (the old app's SeekPreview).
                double px = ClearOfColumns(s, s.PreviewX - pw / 2, pw, width);
                l.Preview = new RectD(Math.Round(px), Math.Max(0, Math.Round(top - 8 * u - ph)), pw, ph);
            }
        }
    }

    // Where a thing w wide that would start at x goes along the video's width: inside the edges, and out from under the
    // columns floating at the sides in full screen (they are windows over the video, so what mpv draws there is hidden).
    // Where the room between the columns is narrower than the thing, only the edges count.
    static double ClearOfColumns(OsdState s, double x, double w, double width) {
        double edge = 4 * s.Scale, lo = edge + Math.Max(0, s.PreviewCoverLeft), hi = width - edge - Math.Max(0, s.PreviewCoverRight) - w;
        return hi >= lo ? Math.Clamp(x, lo, hi) : Math.Clamp(x, edge, Math.Max(edge, width - edge - w));
    }

    /// <summary>The words of one type's button in the list: its key, its name as the room allows, and ✓ on the one in force when the
    /// list opened.</summary>
    public static string StyleWords(StyleRow row, int i, int names) =>
        (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + (names == 0 ? " " + row.Names[i] : names == 1 ? " " + row.ShortNames[i] : "") + (i == row.Checked ? " ✓" : "");

    // The list of brightness types in the bar's row, from its left: what it is, the five types, the words beside the one that may lag,
    // the line for a brightness of 0. In a narrower window the names get shorter, then what it is goes, then only numbers are left (their
    // tips say the whole names); the line for a brightness of 0 goes last of all (the player says it in the corner then).
    void LayoutStyles(OsdLayout l, StyleRow row, double u, double width, double pad, double gap, double rowY, double buttonHeight) {
        double font = FontSize * u, small = SmallFont * u, between = Math.Round(14 * u), room = width - pad * 2;
        double ButtonWidth(int i, int names) => Math.Max(Math.Round(30 * u), W(StyleWords(row, i, names), font) + Math.Round(20 * u));
        double Buttons(int names) {
            double sum = 0;
            for (int i = 0; i < row.Names.Count; i++) sum += ButtonWidth(i, names) + (i > 0 ? gap : 0);
            return sum;
        }
        // (mpv may draw words a little wider than they measure,: the words standing free are given a tenth more.)
        const double spare = 1.1;
        double label = W(row.Label, font) * spare, hint = row.Hint.Length > 0 ? W(row.Hint, font) * spare : 0;
        // (The line stays in the row, off the picture: the names get shorter for it, then what it is goes, then only numbers are left.
        // Only where not even the numbers and the line fit is the line said in the corner.)
        (int Names, bool Label, bool Hint)[] tries = [(0, true, true), (1, true, true), (1, false, true), (2, true, true), (2, false, true),
            (0, true, false), (1, true, false), (1, false, false), (2, true, false), (2, false, false)];
        int names = 2;
        bool withLabel = false, withHint = false;
        foreach (var (n, labelled, hinted) in tries) {
            if (hinted && hint <= 0) continue;
            if ((labelled ? label + between : 0) + Buttons(n) + (hinted ? between + hint : 0) > room) continue;
            (names, withLabel, withHint) = (n, labelled, hinted);
            break;
        }
        l.StyleNames = names;
        double x = pad;
        if (withLabel) {
            l.StyleLabel = new RectD(x, rowY - buttonHeight / 2, label, buttonHeight);
            x += label + between;
        }
        for (int i = 0; i < row.Names.Count; i++) {
            if (i > 0) x += gap;
            double one = ButtonWidth(i, names);
            var band = new RectD(x, rowY - buttonHeight / 2, one, buttonHeight);
            l.StyleBands.Add(band);
            l.Regions.Add((OsdHit.StyleChoice, band));
            x += one;
        }
        double end = pad + room - (withHint ? between + hint : 0);
        // (The words beside the one that may lag, small, only where they fit; its tip says them always.)
        double lag = row.Lag.Length > 0 && row.LagAt >= 0 && row.LagAt == row.Names.Count - 1 ? W(row.Lag, small) * spare : 0;
        if (lag > 0 && x + gap + lag <= end) {
            l.StyleLag = new RectD(x + gap, rowY - buttonHeight / 2, lag, buttonHeight);
            x += gap + lag;
        }
        if (withHint) l.StyleHint = new RectD(x + between, rowY - buttonHeight / 2, hint, buttonHeight);
    }

    // The small window that says the video stuttered: in the corner by the bar's right end, just above where the bar is whether
    // it shows or not (so it does not move when the bar comes and goes), and out from under a column floating at the side in full
    // screen. Left to right: the amber dot and its line, [Reduce lag], X. Where the window is narrow the line goes first, then
    // [Reduce lag] is shortened; the X always stays.
    void LayoutLagHint(OsdLayout l, OsdState s, double u, double width, double height, double font) {
        const double spare = 1.1;
        double pad = Math.Round(6 * u), gap = Math.Round(6 * u), tall = Math.Round(28 * u), edge = Math.Round(14 * u);
        double coverLeft = Math.Max(0, s.PreviewCoverLeft), coverRight = Math.Max(0, s.PreviewCoverRight);
        string words = ViewerTexts.LagHintWords.Now, longName = ViewerTexts.LagFixButton.Now, shortName = ViewerTexts.LagFixShort.Now;
        double wordsWidth = Math.Round(16 * u) + Math.Ceiling(W(words, font) * spare);
        double ButtonWidth(string name) => Math.Ceiling(W(name, font) * spare) + Math.Round(20 * u);
        double Whole(bool withWords, string name) => pad + (withWords ? wordsWidth + gap : 0) + ButtonWidth(name) + gap + tall + pad;
        double room = width - edge * 2 - coverLeft - coverRight;
        bool withWords = Whole(true, longName) <= room;
        string name = withWords || Whole(false, longName) <= room ? longName : shortName;
        double w = Whole(withWords, name), h = tall + pad * 2;
        if (w > width - Math.Round(8 * u)) return;
        double x = Math.Max(Math.Round(4 * u) + coverLeft, width - edge - coverRight - w);
        x = Math.Min(x, width - Math.Round(4 * u) - w);
        double y = Math.Max((s.TitleVisible ? Math.Round(TitleHeight * u) : 0) + Math.Round(4 * u), height - BarHeightFor(u) - Math.Round(10 * u) - h);
        l.LagHint = new RectD(Math.Round(x), Math.Round(y), w, h);
        l.LagHintWords = withWords ? words : "";
        l.LagFixWords = name;
        // (The card's own ground: a press between its buttons does nothing.)
        l.Regions.Add((OsdHit.Bar, l.LagHint));
        double buttonLeft = l.LagHint.Left + pad + (withWords ? wordsWidth + gap : 0), buttonTop = l.LagHint.Top + pad;
        l.Regions.Add((OsdHit.LagFix, new RectD(buttonLeft, buttonTop, ButtonWidth(name), tall)));
        l.Regions.Add((OsdHit.LagHintClose, new RectD(l.LagHint.Right - pad - tall, buttonTop, tall, tall)));
    }

    // Drawn in the area layer, under the bar's layer, so a button's tip from the bar goes over it.
    void DrawLagHint(Ass ass, OsdState s, OsdLayout l) {
        if (l.LagHint.IsEmpty) return;
        double u = s.Scale, font = FontSize * u, middle = l.LagHint.Top + l.LagHint.Height / 2, radius = Math.Round(6 * u);
        var amber = new OsdColor(0xF5, 0x9E, 0x0B);
        ass.RoundRect(l.LagHint, Math.Round(8 * u), Panel);
        if (l.LagHintWords.Length > 0) {
            double dotX = l.LagHint.Left + Math.Round(6 * u) + Math.Round(5 * u);
            ass.Circle(new PointD(dotX, middle), Math.Round(3.5 * u), amber);
            ass.Text(l.LagHintWords, new PointD(dotX + Math.Round(9 * u), middle), font, Text, anchor: 4);
        }
        var fix = l.Of(OsdHit.LagFix);
        ass.RoundRect(fix, radius, s.Pressed == OsdHit.LagFix ? amber.With(0.42) : s.Hot == OsdHit.LagFix ? amber.With(0.32) : amber.With(0.22));
        ass.Text(l.LagFixWords, new PointD(fix.Left + fix.Width / 2, middle), font, Text, anchor: 5);
        var close = l.Of(OsdHit.LagHintClose);
        if (s.Hot == OsdHit.LagHintClose || s.Pressed == OsdHit.LagHintClose)
            ass.RoundRect(close, radius, OsdColor.White.With(s.Pressed == OsdHit.LagHintClose ? 0.26 : 0.15));
        double cx = close.Left + close.Width / 2, arm = Math.Round(4.5 * u), thick = 1.6 * u;
        ass.Line(new PointD(cx - arm, middle - arm), new PointD(cx + arm, middle + arm), thick, Text);
        ass.Line(new PointD(cx - arm, middle + arm), new PointD(cx + arm, middle - arm), thick, Text);
    }

    static string WithKey(LocalText words, string key) => words.Now + KeyNames.Behind(key);
    static string WithKey(string words, string key) => words + KeyNames.Behind(key);
    static string CutText(OsdState s) => WithKey(s.CutLabel.Length > 0 ? s.CutLabel : CutTexts.Entry.Now, s.CutKey);

    // Scissors standing up, drawn (the font mpv uses may not have ✂): two rings below, their blades crossing above them.
    static void Scissors(Ass ass, PointD at, double u, OsdColor color) {
        double ring = 2.9 * u, hole = 1.5 * u, spread = 3.6 * u, low = 4.6 * u;
        foreach (int side in new[] { -1, 1 }) {
            var middle = new PointD(at.X + side * spread, at.Y + low);
            // (The hole goes round the other way, so it stays clear.)
            ass.Shape([RoundPoints(middle, ring, back: false), RoundPoints(middle, hole, back: true)], color);
            ass.Line(new PointD(middle.X - side * ring * 0.35, middle.Y - ring * 0.9), new PointD(at.X - side * 3.2 * u, at.Y - 8 * u), 1.6 * u, color);
        }
    }

    // A part of a video, drawn: a line with a bracket closing it at each end, [—], as wide and as thick as the scissors' strokes.
    static void PartIcon(Ass ass, PointD at, double u, OsdColor color) {
        double half = Math.Round(7 * u), high = Math.Round(6 * u), stroke = Math.Max(1, Math.Round(1.6 * u)), tick = Math.Round(3 * u);
        double left = Math.Round(at.X - half), right = Math.Round(at.X + half) - stroke, top = Math.Round(at.Y - high), tall = high * 2;
        foreach (var (x, inward) in new[] { (left, 1), (right, -1) }) {
            ass.Rect(new RectD(x, top, stroke, tall), color);
            double tickX = inward > 0 ? x : x + stroke - tick;
            ass.Rect(new RectD(tickX, top, tick, stroke), color);
            ass.Rect(new RectD(tickX, top + tall - stroke, tick, stroke), color);
        }
        ass.Rect(new RectD(left, Math.Round(at.Y - stroke / 2), right + stroke - left, stroke), color);
    }

    // 2x2 album grid icon, shown ONLY when the bar is too narrow for the text label (never combined with text).
    static void GridIcon(Ass ass, PointD at, double u, OsdColor color) {
        double cell = Math.Round(5.5 * u), gap = Math.Round(2.5 * u), r = Math.Round(1.2 * u);
        double total = cell * 2 + gap;
        double x0 = Math.Round(at.X - total / 2), y0 = Math.Round(at.Y - total / 2);
        for (int row = 0; row < 2; row++)
            for (int col = 0; col < 2; col++)
                ass.RoundRect(new RectD(x0 + col * (cell + gap), y0 + row * (cell + gap), cell, cell), r, color);
    }

    static PointD[] RoundPoints(PointD middle, double radius, bool back) {
        const int count = 20;
        var points = new PointD[count];
        for (int i = 0; i < count; i++) {
            double a = (back ? -i : i) * Math.PI * 2 / count;
            points[i] = new PointD(middle.X + Math.Cos(a) * radius, middle.Y + Math.Sin(a) * radius);
        }
        return points;
    }

    public static string Caption(OsdState s) => s.Count;

    static string BackWords(OsdState s) => s.PreviousKey.Length == 0 ? "‹" : "‹ " + s.PreviousKey;
    static string OnWords(OsdState s) => s.NextKey.Length == 0 ? "›" : s.NextKey + " ›";

    // "3 / 120" takes the room of "888 / 888": the arrows stay where they are from file to file.
    double CaptionRoom(string caption, double font) {
        int slash = caption.IndexOf('/');
        string widest = slash < 0 ? caption : caption[(slash + 1)..].Trim() + " / " + caption[(slash + 1)..].Trim();
        double w = 0;
        foreach (char c in widest) w += char.IsAsciiDigit(c) ? DigitWidth(font) : W(c.ToString(), font);
        return Math.Max(w, W(caption, font));
    }

    double AreaButtonWidth(AreaButton button, double u) =>
        Math.Max(Math.Round(30 * u), W(button.Text, FontSize * u, button.Hit == OsdHit.AreaDone) + Math.Round(18 * u));

    /// <summary>The size of the row under a box that is being drawn, for whoever places it.</summary>
    public SizeD AreaRowSize(IReadOnlyList<AreaButton> row, double u) =>
        new(row.Sum(b => AreaButtonWidth(b, u) + Math.Round(4 * u)) + Math.Round(4 * u), Math.Round(38 * u));

    // Digits each take the same room, so a running time does not shake the things beside it.
    double DigitWidth(double font) => W("0", font) + font * 0.02;
    double TimeWidth(string stamp, double font) {
        double digit = DigitWidth(font), width = 0;
        foreach (char c in stamp) width += char.IsAsciiDigit(c) ? digit : W(c.ToString(), font);
        return width;
    }

    void DrawTime(Ass ass, string stamp, double x, double y, double font, OsdColor color) {
        double digit = DigitWidth(font);
        foreach (char c in stamp) {
            double w = char.IsAsciiDigit(c) ? digit : W(c.ToString(), font);
            ass.Text(c.ToString(), new PointD(x + w / 2, y), font, color, anchor: 5);
            x += w;
        }
    }

    public OsdFrame Draw(OsdState s, OsdLayout l) {
        Ass area = DrawArea(s, l), corner = DrawCorner(s, l);
        DrawLagHint(area, s, l);
        Ass? bar = s.BarVisible ? DrawBar(s, l) : null, title = s.TitleVisible ? DrawTitle(s, l) : null;
        return new(area.ToString(), bar?.ToString() ?? "", corner.ToString(), title?.ToString() ?? "") {
            Parts = () => area.Parts.Concat(bar?.Parts ?? []).Concat(corner.Parts).Concat(title?.Parts ?? []),
        };
    }

    /// <summary>
    /// The bar's colors. Dark: white drawings on the dark panel, as it always was. Light: the light title bar's own colors
    /// (App.axaml, Light): the panel #ECEEF1 like the bar above the picture, words #333D4B on it (9.4:1), the paler words
    /// #5B6573 (5.1:1), and the drawings dark where they were white; the faint fills (the line's ground, a button's back)
    /// are fainter still on light, as Raised (#E6E8EC) is to Paper. A tip stays a box of its own above the bar, light with
    /// dark words.
    /// </summary>
    readonly record struct BarColors(OsdColor Panel, OsdColor Text, OsdColor Dim, OsdColor Ink, double WashScale, OsdColor TipBack) {
        /// <summary>A drawing that was white (the played part, the knob).</summary>
        public OsdColor Strong(double opacity) => Ink.With(opacity);
        /// <summary>A faint fill that was white at this opacity (the line's ground, a button's back).</summary>
        public OsdColor Wash(double opacity) => Ink.With(opacity * WashScale);
    }

    static readonly BarColors DarkBar = new(Panel, Text, Dim, OsdColor.White, 1, new OsdColor(0x1A, 0x1C, 0x20, 0.94));
    static readonly BarColors LightBarColors = new(new OsdColor(0xEC, 0xEE, 0xF1), new OsdColor(0x33, 0x3D, 0x4B), new OsdColor(0x5B, 0x65, 0x73),
        new OsdColor(0x33, 0x3D, 0x4B), 0.6, new OsdColor(0xF4, 0xF5, 0xF7, 0.97));

    static OsdColor Back(BarColors c, OsdState s, OsdHit hit) => s.Pressed == hit ? c.Wash(0.26) : s.Hot == hit ? c.Wash(0.15) : c.Wash(0);

    Ass DrawBar(OsdState s, OsdLayout l) {
        var ass = new Ass(measure);
        double u = s.Scale, font = FontSize * u, radius = Math.Round(6 * u);
        var c = s.LightBar ? LightBarColors : DarkBar;
        OsdColor Text = c.Text, Dim = c.Dim;
        ass.Rect(l.Bar, c.Panel);
        double rowY = l.Bar.Top + Math.Round(51 * u);

        if (l.Track.Width > 0 && s.Still) ass.RoundRect(new RectD(l.Track.Left, l.TrackY - Math.Round(2 * u), l.Track.Width, Math.Round(4 * u)), Math.Round(2 * u), c.Wash(0.14));
        if (l.Track.Width > 0 && !s.Still) {
            double part = s.DurationMs > 0 ? Math.Clamp(s.PositionMs / s.DurationMs, 0, 1) : 0;
            bool hot = s.Hot == OsdHit.Seek || s.Pressed == OsdHit.Seek;
            double thick = Math.Round((hot ? 6 : 4) * u), y = l.TrackY - thick / 2;
            // The marked part: a pale band around the line from its start to its end, closed by a short bar at each mark.
            double X(double ms) => l.Track.Left + Math.Clamp(s.DurationMs > 0 ? ms / s.DurationMs : 0, 0, 1) * l.Track.Width;
            // Picked parts to join (207-8): green bands along the seek line inside the bar, with subtle end ticks to tell them apart.
            if (s.Picked.Count > 0 && s.DurationMs > 0) {
                double band = Math.Round(12 * u), least = Math.Round(3 * u), tickW = Math.Round(1.5 * u), tickH = Math.Round(14 * u);
                foreach (var kept in s.Picked) {
                    double a = X(kept.StartMs), b = X(kept.EndMs), w = Math.Max(least, b - a);
                    ass.RoundRect(new RectD(a, l.TrackY - band / 2, w, band), Math.Round(2 * u), Picked.With(0.32));
                    ass.RoundRect(new RectD(a - tickW / 2, l.TrackY - tickH / 2, tickW, tickH), Math.Round(0.75 * u), Picked.With(0.85));
                    ass.RoundRect(new RectD(a + w - tickW / 2, l.TrackY - tickH / 2, tickW, tickH), Math.Round(0.75 * u), Picked.With(0.85));
                }
            }
            if (s.PartStartMs.HasValue && s.PartEndMs.HasValue && s.PartEndMs > s.PartStartMs)
                ass.RoundRect(new RectD(X(s.PartStartMs.Value), l.TrackY - Math.Round(7 * u), X(s.PartEndMs.Value) - X(s.PartStartMs.Value), Math.Round(14 * u)), Math.Round(2 * u), Accent.With(0.34));
            // Where a cut with the quality as it is really begins: a pale band from there to the start, and a pale short bar.
            if (s.CutStartMs is { } cut && s.PartStartMs is { } begins && cut < begins) {
                ass.RoundRect(new RectD(X(cut), l.TrackY - Math.Round(5 * u), Math.Max(1, X(begins) - X(cut)), Math.Round(10 * u)), Math.Round(2 * u), Accent.With(0.16));
                ass.RoundRect(new RectD(X(cut) - Math.Round(1 * u), l.TrackY - Math.Round(7 * u), Math.Round(2 * u), Math.Round(14 * u)), Math.Round(1 * u), Accent.With(0.5));
            }
            ass.RoundRect(new RectD(l.Track.Left, y, l.Track.Width, thick), thick / 2, c.Wash(0.28));
            ass.RoundRect(new RectD(l.Track.Left, y, Math.Max(thick, l.Track.Width * part), thick), thick / 2, c.Strong(0.95));
            // The parts taken out: red on the line and a red band around it; what stays all the same when it is made with the
            // quality as it is (the key picture before the part's end) is pale red. The one under the pointer is stronger.
            for (int i = 0; i < s.Removed.Count && i < l.RemovedBands.Count; i++) {
                var mark = s.Removed[i];
                bool over = s.Hot == OsdHit.Removed && s.HotRemoved == i;
                double a = X(mark.StartMs), b = X(mark.EndMs), stays = mark.StaysFromMs is { } from ? Math.Max(a, X(from)) : b;
                double band = Math.Round(14 * u), least = Math.Round(2 * u);
                if (stays - a > 0.5 || stays >= b) {
                    double w = Math.Max(least, stays - a);
                    ass.RoundRect(new RectD(a, l.TrackY - band / 2, w, band), Math.Round(2 * u), Cutaway.With(over ? 0.5 : 0.32));
                    ass.Rect(new RectD(a, y, w, thick), Cutaway.With(0.95));
                }
                if (b - stays > 0.5) {
                    ass.RoundRect(new RectD(stays, l.TrackY - band / 2, b - stays, band), Math.Round(2 * u), Cutaway.With(over ? 0.24 : 0.14));
                    ass.Rect(new RectD(stays, y, b - stays, thick), Cutaway.With(0.42));
                }
            }
            foreach (double? mark in new[] { s.PartStartMs, s.PartEndMs })
                if (mark.HasValue) ass.RoundRect(new RectD(X(mark.Value) - Math.Round(1.5 * u), l.TrackY - Math.Round(9 * u), Math.Round(3 * u), Math.Round(18 * u)), Math.Round(1.5 * u), Accent);
            ass.Circle(new PointD(l.Track.Left + l.Track.Width * part, l.TrackY), Math.Round((hot ? 8 : 6.5) * u), c.Strong(1));
        }

        foreach (var (hit, rect) in l.Regions) {
            switch (hit) {
                case OsdHit.Play: {
                    ass.RoundRect(rect, radius, Back(c, s, hit));
                    double cx = rect.Left + rect.Width / 2, r = Math.Round(7 * u);
                    var playing = s.Still ? Dim.With(0.35) : Text;
                    if (s.Paused || s.Still) ass.Polygon([new(cx - r * 0.75, rowY - r), new(cx + r, rowY), new(cx - r * 0.75, rowY + r)], playing);
                    else {
                        ass.Rect(new RectD(cx - r * 0.85, rowY - r, r * 0.6, r * 2), playing);
                        ass.Rect(new RectD(cx + r * 0.25, rowY - r, r * 0.6, r * 2), playing);
                    }
                    break;
                }
                case OsdHit.Mute: {
                    ass.RoundRect(rect, radius, Back(c, s, hit));
                    double cx = rect.Left + rect.Width / 2 - 2 * u, r = 5.5 * u;
                    var color = s.Still || !s.HasSound && l.Pale.Contains(hit) && s.DurationMs > 0 ? Dim.With(0.35) : s.Muted ? Dim : Text;
                    ass.Polygon([new(cx - r, rowY - r * 0.45), new(cx - r * 0.35, rowY - r * 0.45), new(cx + r * 0.45, rowY - r * 1.1), new(cx + r * 0.45, rowY + r * 1.1),
                        new(cx - r * 0.35, rowY + r * 0.45), new(cx - r, rowY + r * 0.45)], color);
                    if (s.Muted) {
                        ass.Line(new PointD(cx + r * 0.95, rowY - r * 0.55), new PointD(cx + r * 2.0, rowY + r * 0.55), 1.6 * u, color);
                        ass.Line(new PointD(cx + r * 2.0, rowY - r * 0.55), new PointD(cx + r * 0.95, rowY + r * 0.55), 1.6 * u, color);
                    } else ass.Line(new PointD(cx + r * 1.15, rowY - r * 0.5), new PointD(cx + r * 1.15, rowY + r * 0.5), 1.6 * u, color);
                    break;
                }
                case OsdHit.Volume: {
                    double level = s.Muted ? 0 : Math.Clamp(s.Volume / 100, 0, 1);
                    var track = l.VolumeTrack;
                    double opacity = s.Still || !s.HasSound && s.DurationMs > 0 ? 0.35 : s.Muted ? 0.45 : 1;
                    ass.RoundRect(track, track.Height / 2, c.Wash(0.28 * opacity));
                    ass.RoundRect(new RectD(track.Left, track.Top, Math.Max(track.Height, track.Width * level), track.Height), track.Height / 2, c.Strong(0.95 * opacity));
                    ass.Circle(new PointD(track.Left + track.Width * level, rowY), Math.Round((s.Hot == hit || s.Pressed == hit ? 7 : 5.5) * u), c.Strong(opacity));
                    break;
                }
                case OsdHit.Previous: case OsdHit.Next: {
                    bool can = hit == OsdHit.Previous ? s.HasPrevious : s.HasNext;
                    if (can) ass.RoundRect(rect, radius, Back(c, s, hit));
                    ass.Text(hit == OsdHit.Previous ? BackWords(s) : OnWords(s), new PointD(rect.Left + rect.Width / 2, rowY), font, can ? Text : Dim.With(0.35), anchor: 5);
                    break;
                }
                case OsdHit.Album: {
                    ass.RoundRect(rect, radius, s.Hot == hit || s.Pressed == hit ? Back(c, s, hit) : c.Wash(0.09));
                    if (l.AlbumWords) ass.Text(ViewerTexts.AlbumButton.Now, new PointD(rect.Left + rect.Width / 2, rowY), font, Text, anchor: 5);
                    else GridIcon(ass, new PointD(rect.Left + rect.Width / 2, rowY), u, Text);
                    break;
                }
                case OsdHit.CoverWindow: case OsdHit.SetCover: case OsdHit.Close: {
                    ass.RoundRect(rect, radius, s.Hot == hit || s.Pressed == hit ? Back(c, s, hit) : c.Wash(0.09));
                    string words = hit switch {
                        OsdHit.CoverWindow => WithKey(CoverTexts.OpenWindow, s.CoverWindowKey),
                        OsdHit.SetCover => WithKey(s.CoverSaves ? CoverTexts.SaveChange : s.BoxReady ? CoverTexts.SetBoxNow : CoverTexts.SetNow, s.SetCoverKey), _ => ViewerTexts.Close.Now,
                    };
                    ass.Text(words, new PointD(rect.Left + rect.Width / 2, rowY), font, Text, anchor: 5);
                    break;
                }
                case OsdHit.Controls: {
                    ass.RoundRect(rect, radius, s.Hot == hit || s.Pressed == hit ? Back(c, s, hit) : c.Wash(0.09));
                    double cx = rect.Left + rect.Width / 2;
                    for (int i = -1; i <= 1; i++) ass.Circle(new PointD(cx + i * 6 * u, rowY), 1.7 * u, Text);
                    break;
                }
                case OsdHit.RemovePart: case OsdHit.RemoveSave: case OsdHit.PickPart: {
                    // (Pale until the part is whole and not the whole video; the tip says why, and a click says it too.)
                    ass.RoundRect(rect, radius, s.Hot == hit || s.Pressed == hit ? Back(c, s, hit) : c.Wash(0.09));
                    string words = hit == OsdHit.RemovePart ? l.DiscardWords : hit == OsdHit.RemoveSave ? l.KeepPartWords : l.PickWords;
                    ass.Text(words, new PointD(rect.Left + rect.Width / 2, rowY), font, s.PartReady ? Text : Dim.With(0.45), anchor: 5);
                    break;
                }
                case OsdHit.PickedList: {
                    ass.RoundRect(rect, radius, s.Pressed == hit ? Picked.With(0.36) : s.Hot == hit ? Picked.With(0.28) : Picked.With(0.18));
                    ass.Text(l.PickedListWords, new PointD(rect.Left + rect.Width / 2, rowY), font, Text, anchor: 5);
                    break;
                }
                case OsdHit.JoinPicked: {
                    ass.RoundRect(rect, radius, s.Pressed == hit ? Accent.With(0.42) : s.Hot == hit ? Accent.With(0.32) : Accent.With(0.22));
                    ass.Text(l.JoinPickedWords, new PointD(rect.Left + rect.Width / 2, rowY), font, Text, anchor: 5);
                    break;
                }
                case OsdHit.Cut: {
                    // (Pale for a file that can't be cut; it still says why, on its tip and when pressed.)
                    // Text only when wide enough; an icon only when narrow (never both together): scissors for a photo's box,
                    // a part on a line for a video's part.
                    var color = s.CutCan ? Text : Dim.With(0.45);
                    ass.RoundRect(rect, radius, s.Hot == hit || s.Pressed == hit ? Back(c, s, hit) : c.Wash(0.09));
                    if (l.CutWords) ass.Text(CutText(s), new PointD(rect.Left + rect.Width / 2, rowY), font, color, anchor: 5);
                    else if (s.CutPhoto) Scissors(ass, new PointD(rect.Left + rect.Width / 2, rowY), u, color);
                    else PartIcon(ass, new PointD(rect.Left + rect.Width / 2, rowY), u, color);
                    break;
                }
            }
        }
        if (s.Styles is { } styles) DrawStyles(ass, s, l, styles, c, rowY);
        if (l.Time.Width > 0) {
            string now = TimeText.Stamp(s.PositionMs);
            DrawTime(ass, now, l.Time.Left, rowY, font, s.Still ? Dim.With(0.35) : Text);
            if (l.ShowTimeTotal) {
                double x = l.Time.Left + TimeWidth(now, font);
                ass.Text(" / ", new PointD(x, rowY), font, s.Still ? Dim.With(0.35) : Dim, anchor: 4);
                DrawTime(ass, TimeText.Stamp(s.DurationMs), x + W(" / ", font), rowY, font, s.Still ? Dim.With(0.35) : Dim);
            }
        }
        if (l.ShowCaption) {
            string caption = Caption(s);
            bool fits = W(caption, font) <= l.CaptionArea.Width + 0.5;
            ass.Text(caption, fits ? new PointD(l.CaptionArea.Left + l.CaptionArea.Width / 2, rowY) : new PointD(l.CaptionArea.Left, rowY), font, Text,
                anchor: fits ? 5 : 4, clip: l.CaptionArea);
        }
        if (s.Work.Length > 0) {
            // Work behind says how far it is here, in the bar, never over the picture.
            double w = W(s.Work, SmallFont * u) + Math.Round(16 * u), h = Math.Round(20 * u);
            ass.Text(s.Work, new PointD(l.Bar.Right - Math.Round(14 * u), l.Bar.Top + Math.Round(34 * u)), SmallFont * u, Dim, anchor: 6);
            _ = w; _ = h;
        }
        if (s.Tip.Length > 0 && s.Hot is OsdHit.Seek or OsdHit.Removed) {
            // The seek line's own tip (how a part is marked on it) goes above the small picture of the place pointed at, or
            // above the bar while that has not come (the old app's seek.ToolTip).
            double w = W(s.Tip, SmallFont * u) + Math.Round(18 * u), h = Math.Round(26 * u);
            double top = (l.Preview.Width > 0 ? l.Preview.Top : l.Bar.Top) - h - Math.Round(8 * u);
            double x = ClearOfColumns(s, s.PreviewX - w / 2, w, s.Size.Width);
            if (top >= 0) {
                ass.RoundRect(new RectD(x, top, w, h), Math.Round(6 * u), c.TipBack);
                ass.Text(s.Tip, new PointD(x + w / 2, top + h / 2), SmallFont * u, Text, anchor: 5);
            }
        }
        if (s.Tip.Length > 0 && s.Hot != OsdHit.None) {
            // (The five types of the list are one kind of place: the tip goes over the one pointed at.)
            var over = s.Hot != OsdHit.StyleChoice ? l.Of(s.Hot) : s.HotStyle >= 0 && s.HotStyle < l.StyleBands.Count ? l.StyleBands[s.HotStyle] : RectD.Empty;
            if (!over.IsEmpty && s.Hot is not (OsdHit.Seek or OsdHit.Removed or OsdHit.Bar or OsdHit.TitleMinimize or OsdHit.TitleWindowed or OsdHit.TitleClose or OsdHit.Offer or OsdHit.WorkChip)) {
                double w = W(s.Tip, SmallFont * u) + Math.Round(18 * u), h = Math.Round(26 * u);
                double x = Math.Clamp(over.Left + over.Width / 2 - w / 2, 4 * u, Math.Max(4 * u, s.Size.Width - w - 4 * u)), y = over.Top - h - Math.Round(8 * u);
                ass.RoundRect(new RectD(x, y, w, h), Math.Round(6 * u), c.TipBack);
                ass.Text(s.Tip, new PointD(x + w / 2, y + h / 2), SmallFont * u, Text, anchor: 5);
            }
        }
        return ass;
    }

    // The list of brightness types in the bar's row: the one showing now filled with the accent and dark words (as [Done]
    // under a box), the one pointed at lit as any button of the bar, ✓ on the one in force when the list opened.
    void DrawStyles(Ass ass, OsdState s, OsdLayout l, StyleRow row, BarColors c, double rowY) {
        double u = s.Scale, font = FontSize * u, radius = Math.Round(6 * u);
        if (!l.StyleLabel.IsEmpty) ass.Text(row.Label, new PointD(l.StyleLabel.Left, rowY), font, c.Dim, anchor: 4);
        for (int i = 0; i < l.StyleBands.Count && i < row.Names.Count; i++) {
            var rect = l.StyleBands[i];
            bool at = i == row.At, hot = s.Hot == OsdHit.StyleChoice && s.HotStyle == i;
            ass.RoundRect(rect, radius, at ? hot ? new OsdColor(0x6A, 0xAC, 0xFF) : Accent : hot ? c.Wash(0.15) : c.Wash(0.09));
            ass.Text(StyleWords(row, i, l.StyleNames), new PointD(rect.Left + rect.Width / 2, rowY), font, at ? new OsdColor(0x10, 0x12, 0x15) : c.Text, anchor: 5);
        }
        if (!l.StyleLag.IsEmpty) ass.Text(row.Lag, new PointD(l.StyleLag.Left, rowY), SmallFont * u, c.Dim, anchor: 4);
        if (!l.StyleHint.IsEmpty) ass.Text(row.Hint, new PointD(l.StyleHint.Left, rowY), font, c.Text, anchor: 4);
    }

    Ass DrawTitle(OsdState s, OsdLayout l) {
        var ass = new Ass(measure);
        double u = s.Scale, h = l.TitleBar.Height;
        ass.Rect(l.TitleBar, Panel);
        double buttons = 0;
        foreach (var (hit, rect) in l.Regions) {
            if (hit is not (OsdHit.TitleMinimize or OsdHit.TitleWindowed or OsdHit.TitleClose)) continue;
            buttons += rect.Width;
            if (s.Hot == hit || s.Pressed == hit) ass.Rect(rect, hit == OsdHit.TitleClose ? new OsdColor(0xC4, 0x2B, 0x1C, 0.95) : OsdColor.White.With(0.16));
            double cx = rect.Left + rect.Width / 2, cy = h / 2, r = 5 * u, t = 1.3 * u;
            if (hit == OsdHit.TitleClose) {
                ass.Line(new PointD(cx - r, cy - r), new PointD(cx + r, cy + r), t, Text);
                ass.Line(new PointD(cx + r, cy - r), new PointD(cx - r, cy + r), t, Text);
            } else if (hit == OsdHit.TitleMinimize) ass.Line(new PointD(cx - r, cy + 1 * u), new PointD(cx + r, cy + 1 * u), t, Text);
            else {
                // "Back to a window": four corners pointing inward (the title bar's own drawing for it).
                double a = 5.5 * u, b = 2.5 * u;
                foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) }) {
                    ass.Line(new PointD(cx + sx * a, cy + sy * b), new PointD(cx + sx * b, cy + sy * b), t, Text);
                    ass.Line(new PointD(cx + sx * b, cy + sy * b), new PointD(cx + sx * b, cy + sy * a), t, Text);
                }
            }
        }
        var clip = new RectD(0, 0, Math.Max(0, s.Size.Width - buttons - 8 * u), h);
        ass.Text(s.FileName, new PointD(Math.Round(12 * u), h / 2), SmallFont * u, Text, anchor: 4, clip: clip);
        // The name of the title bar's button under the pointer, below it (the old app's title bar had the same tips).
        if (s.Tip.Length > 0 && s.Hot is (OsdHit.TitleMinimize or OsdHit.TitleWindowed or OsdHit.TitleClose) && !l.Of(s.Hot).IsEmpty) {
            var over = l.Of(s.Hot);
            double w = W(s.Tip, SmallFont * u) + Math.Round(18 * u), tall = Math.Round(26 * u);
            double x = Math.Clamp(over.Left + over.Width / 2 - w / 2, 4 * u, Math.Max(4 * u, s.Size.Width - w - 4 * u)), y = h + Math.Round(6 * u);
            ass.RoundRect(new RectD(x, y, w, tall), Math.Round(6 * u), new OsdColor(0x1A, 0x1C, 0x20, 0.94));
            ass.Text(s.Tip, new PointD(x + w / 2, y + tall / 2), SmallFont * u, Text, anchor: 5);
        }
        return ass;
    }

    /// <summary>A line of text as the lines it takes when it may be this wide at most: broken after a space where there is
    /// one, else wherever it has to be.</summary>
    public List<string> Wrapped(string text, double font, double most) {
        var lines = new List<string>();
        if (W(text, font) <= most) { lines.Add(text); return lines; }
        int start = 0;
        while (start < text.Length) {
            // The longest piece from here that fits (found by halving), then back to the last space in it.
            int low = 1, high = text.Length - start;
            while (low < high) {
                int middle = (low + high + 1) / 2;
                if (W(text.Substring(start, middle), font) <= most) low = middle; else high = middle - 1;
            }
            int take = low;
            if (start + take < text.Length) {
                int space = text.LastIndexOf(' ', start + take - 1, take);
                if (space > start) take = space - start + 1;
            }
            lines.Add(text.Substring(start, take).TrimEnd());
            start += take;
            while (start < text.Length && text[start] == ' ') start++;
        }
        return lines;
    }

    Ass DrawCorner(OsdState s, OsdLayout l) {
        var ass = new Ass(measure);
        double u = s.Scale, font = FontSize * u, x = Math.Round(14 * u), y = Math.Round(12 * u) + (s.TitleVisible ? l.TitleBar.Height : 0);
        double line = Math.Round(font * 1.42), outline = Math.Max(1, 1.4 * u);
        if ((s.Offer.Length > 0 || s.OfferAction.Length > 0) && s.OfferOpacity > 0 && l.Offer.Width > 0) {
            // One line that can be clicked: what it is about, then the underlined words that do it (the old app's minimizeTip).
            // On one line it is one text with the underline in it, so mpv puts the underlined words after the others itself,
            // however wide it draws them (placed by a measured width they once lay over "요."). On a narrow window the underlined
            // words have a line of their own, at the left.
            double pad = Math.Round(4 * u), left = l.Offer.Left + pad, top = l.Offer.Top + pad;
            var color = OsdColor.White.With(s.OfferOpacity);
            if (!l.OfferTwoLines) ass.TextThenUnderlined(s.Offer, s.OfferAction, new PointD(left, top), font, color, bold: true, outline: outline);
            else {
                ass.TextThenUnderlined(s.Offer, "", new PointD(left, top), font, color, bold: true, outline: outline);
                ass.TextThenUnderlined("", s.OfferAction, new PointD(left, s.Offer.Length > 0 ? top + line : top), font, color, bold: true, outline: outline);
            }
            y = Math.Max(y, l.Offer.Bottom + Math.Round(2 * u));
        }
        if (s.Info.Count > 0) {
            double labels = 0;
            foreach (var (label, _) in s.Info) labels = Math.Max(labels, W(label, font));
            // A long line (a deep folder) goes on below, as in the old app, where the text was 720 wide at most: never off
            // the edge of the video.
            double from = x + labels + Math.Round(14 * u), most = Math.Max(Math.Round(120 * u), Math.Min(Math.Round(720 * u) - labels - Math.Round(14 * u), s.Size.Width - from - x));
            foreach (var (label, value) in s.Info) {
                ass.Text(label, new PointD(x, y), font, new OsdColor(0xC8, 0xD2, 0xDC, 0.86), anchor: 7, outline: outline);
                foreach (string part in Wrapped(value, font, most)) {
                    ass.Text(part, new PointD(from, y), font, OsdColor.White.With(0.92), anchor: 7, outline: outline);
                    y += line;
                }
            }
            y += Math.Round(4 * u);
        }
        if (s.Note.Length > 0 && s.NoteOpacity > 0) {
            ass.Text(s.Note, new PointD(x, y), font, OsdColor.White.With(0.78 * s.NoteOpacity), anchor: 7, outline: outline);
            y += line;
        }
        if (s.Status.Length > 0) ass.Text(s.Status, new PointD(x, y), font, OsdColor.White.With(0.78), anchor: 7, outline: outline);
        if (s.WorkChip.Length > 0 && !l.WorkChip.IsEmpty) {
            var chip = l.WorkChip;
            bool hotChip = s.Hot == OsdHit.WorkChip || s.Pressed == OsdHit.WorkChip;
            var chipBg = s.WorkChipError
                ? (s.Pressed == OsdHit.WorkChip ? new OsdColor(0x4A, 0x1A, 0x1D, 0.96)
                    : hotChip ? new OsdColor(0x40, 0x17, 0x1A, 0.94)
                    : new OsdColor(0x32, 0x13, 0x16, 0.88))
                : (s.Pressed == OsdHit.WorkChip ? new OsdColor(0x1E, 0x22, 0x2A, 0.94)
                    : hotChip ? new OsdColor(0x1A, 0x1E, 0x25, 0.90)
                    : new OsdColor(0x10, 0x12, 0x15, 0.78));
            var dotColor = s.WorkChipError ? new OsdColor(0xF0, 0x52, 0x52, 0.98)
                : s.WorkChipPaused ? new OsdColor(0xF5, 0xA6, 0x23, 0.96)
                : Accent.With(0.96);
            ass.RoundRect(chip, chip.Height / 2, chipBg);
            double dotX = chip.Left + Math.Round(12 * u), cy = chip.Top + chip.Height / 2;
            ass.Circle(new PointD(dotX, cy), Math.Round(3.5 * u), dotColor);
            double textLeft = dotX + Math.Round(9 * u);
            var clip = new RectD(textLeft, chip.Top, Math.Max(1, chip.Right - Math.Round(10 * u) - textLeft), chip.Height);
            ass.Text(s.WorkChip, new PointD(textLeft, cy), SmallFont * u, Text, anchor: 4, clip: clip);
            if (s.Tip.Length > 0 && s.Hot == OsdHit.WorkChip) {
                double tw = W(s.Tip, SmallFont * u) + Math.Round(18 * u), th = Math.Round(26 * u);
                double tx = Math.Clamp(chip.Right - tw, 4 * u, Math.Max(4 * u, s.Size.Width - tw - 4 * u));
                double ty = chip.Bottom + Math.Round(6 * u);
                ass.RoundRect(new RectD(tx, ty, tw, th), Math.Round(6 * u), new OsdColor(0x1A, 0x1C, 0x20, 0.94));
                ass.Text(s.Tip, new PointD(tx + tw / 2, ty + th / 2), SmallFont * u, Text, anchor: 5);
            }
        }
        if (s.Unopened.Length > 0) DrawUnopened(ass, s, l);
        return ass;
    }

    // A file that could not be opened: large in the middle of the picture's room, the small line under it. There is no
    // picture then for it to lie over.
    void DrawUnopened(Ass ass, OsdState s, OsdLayout l) {
        double u = s.Scale, big = Math.Round(FontSize * 1.75 * u), small = Math.Round(FontSize * u), pad = Math.Round(22 * u);
        double top = s.TitleVisible ? l.TitleBar.Height : 0, bottom = l.Bar.Width > 0 ? l.Bar.Top : s.Size.Height;
        double most = Math.Max(Math.Round(160 * u), s.Size.Width - Math.Round(32 * u));
        var notes = s.UnopenedNote.Length > 0 ? Wrapped(s.UnopenedNote, small, most - pad * 2) : [];
        double widest = W(s.Unopened, big, true);
        foreach (string part in notes) widest = Math.Max(widest, W(part, small));
        double wide = Math.Min(most, widest + pad * 2), bigLine = Math.Round(big * 1.3), smallLine = Math.Round(small * 1.42);
        double tall = pad * 2 + bigLine + (notes.Count > 0 ? Math.Round(6 * u) + notes.Count * smallLine : 0);
        double x = Math.Round((s.Size.Width - wide) / 2), y = Math.Max(top, Math.Round(top + (bottom - top - tall) / 2));
        ass.RoundRect(new RectD(x, y, wide, tall), Math.Round(12 * u), OsdColor.Black.With(0.6));
        ass.Text(s.Unopened, new PointD(x + wide / 2, y + pad), big, OsdColor.White, anchor: 8, bold: true);
        double at = y + pad + bigLine + Math.Round(6 * u);
        foreach (string part in notes) {
            ass.Text(part, new PointD(x + wide / 2, at), small, OsdColor.White.With(0.8), anchor: 8);
            at += smallLine;
        }
    }

    Ass DrawArea(OsdState s, OsdLayout l) {
        var ass = new Ass(measure);
        if (s.AreaCorners is not { Length: 4 } corners) { DrawSpots(ass, s); DrawAreaRow(ass, s, l); DrawLevel(ass, s); return ass; }
        double u = s.Scale;
        var room = new RectD(-1, -1, s.Size.Width + 2, s.Size.Height + 2);
        if (s.AreaEnlarged) {
            // "View the cut area large": everything outside the box is black, so only the box plays.
            ass.Around(room, corners, OsdColor.Black);
            DrawSpots(ass, s);
            DrawLevel(ass, s);
            return ass;
        }
        // Outside the box is dimmed, and once drawing is done more so, with the line unbroken. While drawing it is lighter,
        // so the picture still shows.
        var look = new FrameLook(corners, u, s.AreaHandles, s.AreaHot, s.AreaThirds, new RectD(0, 0, s.Size.Width, s.Size.Height));
        if (!s.AreaBright) ass.Around(room, look.Corners, OsdColor.Black.With(s.AreaEditing ? 0x78 / 255.0 : 0x99 / 255.0));
        foreach (var piece in look.Rims) ass.Shape(piece.Shape, OsdColor.Black.With(piece.Opacity));
        foreach (var piece in look.Whites) ass.Shape(piece.Shape, OsdColor.White.With(piece.Opacity));
        if (s.AreaShapeName.Length > 0 && s.AreaEditing) {
            var box = AreaModel.Bounds(corners);
            double w = W(s.AreaShapeName, SmallFont * u) + Math.Round(14 * u), h = Math.Round(22 * u);
            double x = Math.Clamp(box.Left, 2, Math.Max(2, s.Size.Width - w - 2)), y = box.Top - h - Math.Round(8 * u);
            if (y < 2) y = Math.Max(2, box.Top + Math.Round(10 * u));
            ass.RoundRect(new RectD(x, y, w, h), h / 2, OsdColor.Black.With(0.72));
            ass.Text(s.AreaShapeName, new PointD(x + w / 2, y + h / 2), SmallFont * u, Text, anchor: 5);
        }
        DrawSpots(ass, s);
        DrawAreaRow(ass, s, l);
        DrawLevel(ass, s);
        return ass;
    }

    // Levelling with a line: the one line while it is dragged, white on a dark edge so it shows on any picture, and while
    // the way is on, what to do in a short line at the top, in the middle.
    void DrawLevel(Ass ass, OsdState s) {
        double u = s.Scale;
        if (s.LevelLine is { } line) {
            ass.Line(line.From, line.To, Math.Max(3, 3.6 * u), OsdColor.Black.With(0.55));
            ass.Line(line.From, line.To, Math.Max(1.5, 1.8 * u), OsdColor.White);
        }
        if (s.LevelHint.Length == 0) return;
        double w = W(s.LevelHint, SmallFont * u) + Math.Round(24 * u), h = Math.Round(30 * u);
        double x = Math.Max(2, Math.Round((s.Size.Width - w) / 2)), y = Math.Round(14 * u) + (s.TitleVisible ? Math.Round(TitleHeight * u) : 0);
        ass.RoundRect(new RectD(x, y, w, h), h / 2, OsdColor.Black.With(0.72));
        ass.Text(s.LevelHint, new PointD(x + w / 2, y + h / 2), SmallFont * u, Text, anchor: 5);
    }

    static void DrawSpots(Ass ass, OsdState s) {
        foreach (var piece in s.Spots) ass.Shape(piece.Shape, (piece.White ? OsdColor.White : OsdColor.Black).With(piece.Opacity));
    }

    // The small row under the box: the grid's one, two and three cells, any shape, done, and the rest.
    void DrawAreaRow(Ass ass, OsdState s, OsdLayout l) {
        if (l.Done.IsEmpty) return;
        double u = s.Scale, font = FontSize * u, radius = Math.Round(6 * u);
        ass.RoundRect(l.Done, Math.Round(9 * u), Panel with { Opacity = 0.62 });
        foreach (var button in s.AreaRow) {
            var rect = l.Of(button.Hit);
            if (rect.IsEmpty) continue;
            bool done = button.Hit == OsdHit.AreaDone, hot = s.Hot == button.Hit;
            if (done) ass.RoundRect(rect, radius, hot ? new OsdColor(0x6A, 0xAC, 0xFF) : Accent);
            else ass.RoundRect(rect, radius, button.Chosen ? Accent.With(hot ? 1 : 0.85) : hot ? OsdColor.White.With(0.2) : OsdColor.White.With(0.09));
            var middle = new PointD(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
            if (button.Hit == OsdHit.AreaMore) for (int i = -1; i <= 1; i++) ass.Circle(new PointD(middle.X + i * 6 * u, middle.Y), 1.7 * u, Text);
            else ass.Text(button.Text, middle, font, done ? new OsdColor(0x10, 0x12, 0x15) : button.Pale ? Text.With(0.45) : Text, anchor: 5, bold: done);
        }
        var over = l.Of(s.Hot);
        if (s.Tip.Length == 0 || over.IsEmpty || s.Hot is not (OsdHit.AreaOne or OsdHit.AreaTwo or OsdHit.AreaThree or OsdHit.AreaFree or OsdHit.AreaMore or OsdHit.AreaCut or OsdHit.AreaNew or OsdHit.AreaSize)) return;
        double w = W(s.Tip, SmallFont * u) + Math.Round(18 * u), h = Math.Round(26 * u);
        double x = Math.Clamp(over.Left + over.Width / 2 - w / 2, 4 * u, Math.Max(4 * u, s.Size.Width - w - 4 * u)), y = l.Done.Bottom + Math.Round(6 * u);
        if (y + h > s.Size.Height - 2) y = l.Done.Top - h - Math.Round(6 * u);
        ass.RoundRect(new RectD(x, y, w, h), radius, new OsdColor(0x1A, 0x1C, 0x20, 0.94));
        ass.Text(s.Tip, new PointD(x + w / 2, y + h / 2), SmallFont * u, Text, anchor: 5);
    }
}
