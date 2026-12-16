using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

/// <summary>One file a large view can show: where it is and what the folder's list knows about it.</summary>
public sealed record ViewerItem(string Path, string Name, MediaKind Kind, long Size = 0) {
    public FileFacts? PlaylistOriginal { get; init; }
    public FileFacts? Seen { get; init; }
    /// <summary>Where a video starts when it is opened (the scene of the cover that was opened); null for its beginning.</summary>
    public double? StartMs { get; init; }
    /// <summary>The cover it was opened from (the one marked among its covers); 0 for none.</summary>
    public long CoverId { get; init; }
    /// <summary>Taken as one picture whatever it holds (a picture made outside, to make a thumbnail from).</summary>
    public bool OnePicture { get; init; }
}

/// <summary>What a thumbnail puts on its original when that is looked at: its adjustments, its spots, its turn and (when chosen)
/// its crop/zoom. The size is the original's, as the records know it (0: not known).</summary>
public sealed record CoverLook(AdjustValues Adjust, AdjustSpots Spots, double Turn, int Width = 0, int Height = 0, CropFraction? Crop = null) {
    /// <summary>The original as it is.</summary>
    public static readonly CoverLook Plain = new(AdjustValues.None, AdjustSpots.None, 0);
    public bool HasLook => !Adjust.IsIdentity || Spots.Shows;
    public bool HasCrop => Crop is { IsEmpty: false } c && !IsWhole(c);
    public bool IsPlain => !HasLook && Turn == 0 && !HasCrop;

    static bool IsWhole(CropFraction c) =>
        Math.Abs(c.X) <= 0.001 && Math.Abs(c.Y) <= 0.001 && Math.Abs(c.Width - 1) <= 0.001 && Math.Abs(c.Height - 1) <= 0.001;

    /// <summary>A thumbnail cut from a picture made outside says nothing about the original: the original as it is.</summary>
    public static CoverLook Of(CoverRecord cover, ItemRecord? item) =>
        cover.IsOutside ? Plain : new(cover.Adjust.Clamped(), cover.Spots, cover.Rotation, item?.Width ?? 0, item?.Height ?? 0,
            cover.Crop.IsEmpty || IsWhole(cover.Crop) ? null : cover.Crop);
}

/// <summary>A thumbnail's own picture on C: that may show in its place while its original opens: the file, where it
/// was cut from the scene, and the original's size as the records know it (upright).</summary>
public sealed record SceneStill(string File, CropFraction Crop, int Width, int Height);

/// <summary>
/// "Make this scene a cover" (the / key), handed to the window: which original, where in it, which part of the
/// picture, how it is turned and adjusted, and the video's own scene (upright, nothing put on it). For a photo
/// there is no scene: whoever makes the cover reads the file.
/// </summary>
public sealed record CoverShot(string Path, double? SceneMs, CropFraction Crop, double Turn, AdjustValues Adjust, AdjustSpots Spots, RawFrame? Frame, double DurationMs);

/// <summary>"Save the part as a moving picture" (the ; key): the part, and the picture as it shows.</summary>
public sealed record GifShot(string Path, Part Part, CropFraction Crop, double Turn, AdjustValues Adjust, AdjustSpots Spots, int Width, int Height, double Speed);

/// <summary>"Cut the part into a new file" (the ] key): which video and which part, and the subtitles shown when they are to be
/// drawn into it (null: none).</summary>
public sealed record CutShot(string Path, Part Part, SubtitleBurn? Burn = null, FileFacts? Seen = null);

/// <summary>A new video to be made from this one: parts taken out, a part kept, a box kept.</summary>
public sealed record EditShot(string Path, VideoEdit Edit, bool? Replace = null);

/// <summary>The photo whose original is to be cut to the box, and the box as the view keeps it.</summary>
public sealed record PhotoCutShot(string Path, DrawnArea Box, FileFacts? Seen = null);

/// <summary>What the window around a player gives it. The player calls these on its own worker thread.</summary>
public sealed class ViewerHost {
    /// <summary>The video area's native window.</summary>
    public required VideoHost Video { get; init; }
    /// <summary>The settings as they are now (a snapshot: read from memory, never the database).</summary>
    public required Func<SettingsSnapshot> Settings { get; init; }
    /// <summary>The subtitle file that goes with a video, looked up in the folder list that is in memory; null for none.</summary>
    public Func<string, string?> FindSubtitle { get; init; } = _ => null;
    /// <summary>The same asked of the disk (the folder's list is not in memory, or has none). Called on that drive's disk worker
    /// (<see cref="OnDisk"/>), never on the player's.</summary>
    public Func<string, string?> FindSubtitleOnDisk { get; init; } = _ => null;
    public Action<string, string>? SubtitleOpened { get; init; }
    /// <summary>The scene of a video's thumbnail, from the records in memory; null for none. (A video that is come to from
    /// another one starts a second before it.)</summary>
    public Func<string, double?> SceneOf { get; init; } = _ => null;
    /// <summary>What a thumbnail puts on this file, from the records in memory; null for nothing. True: it is the file the large
    /// view is opened on (the thumbnail it was opened from); false: it is come to from another one (its first thumbnail).</summary>
    public Func<ViewerItem, bool, CoverLook?> LookOf { get; init; } = (_, _) => null;
    /// <summary>Runs work that reads or writes a path on that drive's own disk worker.</summary>
    public required Action<string, Action> OnDisk { get; init; }
    /// <summary>The scenes of all of a video's thumbnails (ms), from the records in memory; empty for none.</summary>
    public Func<string, IReadOnlyList<double>> ScenesOf { get; init; } = _ => [];
    /// <summary>Runs work that only reads a path on that drive's own disk worker, after everything else it has to do. Null: nothing is
    /// read that way.</summary>
    public Action<string, Action>? Behind { get; init; }
    /// <summary>The picture of the thumbnail a video was opened from, when it may show in its place while the video opens: a thumbnail
    /// at the scene it opens at, with no adjustments, spots or turn, cut from inside the scene. Null otherwise. From the records in
    /// memory; nothing is read.</summary>
    public Func<ViewerItem, SceneStill?> StillOf { get; init; } = _ => null;
    /// <summary>When the user chose to open a file's thumbnail large first (<see cref="AppSettings.OpenPhotoView"/> /
    /// <see cref="AppSettings.OpenMotionView"/>), returns the thumbnail picture file to open in place of the original; null opens the original.</summary>
    public Func<ViewerItem, string?>? CoverToOpen { get; init; }
    /// <summary>Wakes the drive a file is on, behind (a small read, nothing written; at most once in a while for the same drive). Called
    /// on the player's worker; it never waits.</summary>
    public Action<string> WakeDrive { get; init; } = _ => { };
    /// <summary>Whether the program read the drive a path is on within the last minute (from memory: the drive is not asked).</summary>
    public Func<string, bool> DriveReadLately { get; init; } = _ => false;
    /// <summary>Preloads the head (and MP4/MOV/M4V tail metadata) of the next same-drive video into OS cache once, behind.</summary>
    public Action<string, string, int>? PreloadNextVideo { get; init; }
    /// <summary>The folder with GanJik's fonts as files (mpv reads them), or "" when they could not be put there.</summary>
    public string FontsFolder { get; init; } = "";
    /// <summary>Run on the player's worker before the player is made: what it reads when it starts (the font files) is there
    /// after it. Null: it is there already.</summary>
    public Action? MakeReady { get; init; }
    /// <summary>A folder of GanJik's own for small working files (shader texts, the subtitle copy the player reads).</summary>
    public required string WorkFolder { get; init; }
    /// <summary>The one folder newly made files go to when they can't be put beside their original.</summary>
    /// <summary>The one folder for new files, as it is chosen now.</summary>
    public required Func<string> NewFilesFolder { get; init; }
    /// <summary>Where a new file meant for this folder is tried, in order (the folder itself first).</summary>
    public required Func<string, string[]> NewFilePlaces { get; init; }
    public string ShaderCacheFolder { get; init; } = "";
    /// <summary>Where a part of this video that begins here really begins when it is cut with the quality as it is (the key picture
    /// before it), read behind; null when that can't be told. Called on the player's worker; it never waits.</summary>
    public Func<string, double, Task<double?>>? CutStartOf { get; init; }
    /// <summary>The copy to play this original from, as the list says (null: none; nothing is read from the drive).</summary>
    public Func<string, PlayCopy?> CopyOf { get; init; } = _ => null;
    /// <summary>Where a copy's file is.</summary>
    public Func<PlayCopy, string> CopyFile { get; init; } = copy => copy.Name;
    /// <summary>The copy of this original was played (true), or no longer matches the original and is to go (false). Any thread.</summary>
    public Action<string, bool> CopyUsed { get; init; } = (_, _) => { };
    /// <summary>A 4K video stuttered on this computer (the player's worker): the window may have a copy made behind.</summary>
    public Action<StruggledVideo>? Struggled { get; init; }
    /// <summary>Remembered audio sync delay (seconds) for a video path; 0 when none.</summary>
    public Func<string, double> AudioSyncOf { get; init; } = _ => 0;
    /// <summary>Saves a video's audio sync delay (seconds; 0 deletes the remembered value).</summary>
    public Action<string, double> SaveAudioSync { get; init; } = (_, _) => { };
}

public enum ViewerAsk {
    PartTimes,
    /// <summary>Open the controls window at this place of the screen (pixels).</summary>
    ShowControls,
    ShowAdjustPanel, ShowSubtitleExplorer, ShowAudioSync,
    /// <summary>The small window with the box's shape and size, above this place of the screen (pixels): a photo's [Shape
    /// and size] under its box.</summary>
    AreaSize,
    /// <summary>The small window with the list of picked parts to join, above [N parts] in the bar.</summary>
    PickedParts,
    /// <summary>The [Reduce lag] window, above [Reduce lag] in the small window that comes up when a lag was judged.</summary>
    LagFix,
    Close, ToggleFullScreen, LeaveFullScreen, Minimize, ToggleOnTop, MinimizeFolderWindows, OpenGuide, OpenAlbum, OpenQueue, CoverWindow,
    /// <summary>"Make a cover" (step 4 opens the cover window from here).</summary>
    MakeCover,
    /// <summary>The thumbnail being made is to be saved, or given up.</summary>
    SaveCover, CancelCover,
    /// <summary>The file is about to be left while a thumbnail is being made and not saved: the person is asked
    /// (the answer goes back through <see cref="ViewerEngine.AnswerCover"/>).</summary>
    ConfirmCover,
    /// <summary>The original on screen is to go to the Recycle Bin.</summary>
    Recycle,
    /// <summary>The file is about to be left while its subtitle has changes that are not saved: the person is
    /// asked (the answer goes back through <see cref="ViewerEngine.AnswerLeave"/>).</summary>
    ConfirmSubtitle,
    /// <summary>The cover's own picture that was to be shown can't be read.</summary>
    CoverUnreadable,
    /// <summary>The file on screen was made from another one: that one is asked for, at the scene it was made at.</summary>
    SourceScene,
    /// <summary>The brightness formula's column is to be opened ([See the formula] after W or E).</summary>
    LightFormula,
    /// <summary>The player has stopped for good: the window may be destroyed now.</summary>
    Ended,
    /// <summary>The file came to its end and the settings say the next file comes (answered by <see cref="ViewerEngine.NextAfterEnd"/>,
    /// or <see cref="ViewerEngine.PlayAgain"/> while something is made in the window).</summary>
    EndNext,
    /// <summary>The file came to its end and the settings say the viewer closes (or <see cref="ViewerEngine.PlayAgain"/>).</summary>
    EndClose,
}

/// <summary>What to do with subtitle changes that are not saved when their file is left.</summary>
public enum LeaveChoice { Save, Discard, Stay }

public readonly record struct ViewerRequest(ViewerAsk Ask, int X = 0, int Y = 0);

/// <summary>The scene on screen, as it is handed on (design P11): the file, the moment, the part, how the picture
/// is turned, zoomed and moved, how it is adjusted, and the box drawn on it. The seek-bar preview, "save as new
/// JPG" and (from step 4) the cover window are all given this and nothing else.</summary>
public sealed record SceneNow(string Path, double? TimeMs, Part? Part, ViewPose Pose, AdjustValues Adjust, DrawnArea? Area, CropFraction Visible, double UprightAspect);

/// <summary>The spots adjusted on their own, as the panel and the column show them: whether one can be drawn here, whether they
/// are being drawn, whether one is chosen, its shape and values (or those the next one begins with), and how many there are.</summary>
public sealed record SpotStatus(bool Available, bool Editing, bool Chosen, SpotShape Shape, AdjustValues Values, int Feather, LightStyle Style, int Count, bool CanUndo, bool CanUndoAuto) {
    public static readonly SpotStatus None = new(false, false, false, SpotShape.Box, default, AdjustSpot.FirstFeather, LightStyle.Soft, 0, false, false);

    public static SpotStatus Of(SpotModel s, bool available, bool canUndoAuto) =>
        new(available, s.Editing, s.HasChosen, s.Shape, s.Values, s.Feather, s.Style, s.Kept.All.Count, s.CanUndo, canUndoAuto);
}

/// <summary>
/// What the window around a player shows of it: an unchanging picture of its state, swapped for a new one when
/// something changes. The controls window, the adjust panel and the title read this; none of them asks the player.
/// </summary>
public sealed record ViewerStatus {
    public static readonly ViewerStatus Empty = new();

    public int Index { get; init; }
    public int Count { get; init; }
    public ViewerItem? Item { get; init; }
    public bool Loaded { get; init; }
    /// <summary>The first scene of the file is on screen.</summary>
    public bool Showing { get; init; }
    public bool Failed { get; init; }
    /// <summary>A video, a GIF or a moving WebP (it has a length).</summary>
    public bool Motion { get; init; }
    public bool Paused { get; init; }
    public double PositionMs { get; init; }
    public double DurationMs { get; init; }
    public bool HasSound { get; init; }
    public double Volume { get; init; } = 100;
    public bool Muted { get; init; }
    public double Speed { get; init; } = 1;
    public AdjustValues Adjust { get; init; }
    /// <summary>The spots adjusted on their own.</summary>
    public AdjustSpots Spots { get; init; } = AdjustSpots.None;
    public SpotStatus Spot { get; init; } = SpotStatus.None;
    public LightStyle Style { get; init; }
    /// <summary>The list of brightness types is open in the bar's row: the keys it takes go to it.</summary>
    public bool StyleBarOpen { get; init; }
    /// <summary>The brightness rule's numbers on screen are a thumbnail's own, put on with its look when it was opened (and they are
    /// not the ones set in the options): the formula says so. False again once the person sets numbers.</summary>
    public bool CoverNumbers { get; init; }
    public bool CanUndoLook { get; init; }
    public bool CanUndoAuto { get; init; }
    /// <summary>The controls window's [Reset] of the speed, the turn, the zoom and the subtitles' size was pressed and nothing
    /// changed since: pressed again, it brings back what was there.</summary>
    public bool CanUndoSpeed { get; init; }
    public bool CanUndoTurn { get; init; }
    public bool CanUndoZoom { get; init; }
    public bool CanUndoSubSize { get; init; }
    public int Turn { get; init; }
    public double Zoom { get; init; } = 1;
    public double? PartStartMs { get; init; }
    public double? PartEndMs { get; init; }
    public bool PartRepeat { get; init; } = true;
    /// <summary>The part covers the whole video: there is nothing to throw away or keep apart.</summary>
    public bool PartAll { get; init; }
    /// <summary>A video is on as itself (not a thumbnail of it): a part of it can be thrown away or kept, and its box kept.</summary>
    public bool VideoOn { get; init; }
    /// <summary>Parts picked from the current video to join into one new file, in order.</summary>
    public IReadOnlyList<Part> PickedParts { get; init; } = [];
    public bool AreaAvailable { get; init; }
    public bool AreaEditing { get; init; }
    public bool DrawingThumbnail { get; init; }
    public bool AreaEnlarged { get; init; }
    /// <summary>A drawn box stands ready: it is not being drawn or changed.</summary>
    public bool BoxReady => Cover != null || AreaAvailable && (AreaEnlarged || Area != null && !AreaEditing);
    public bool AreaLocked { get; init; }
    public double AreaShape { get; init; }
    public DrawnArea? Area { get; init; }
    /// <summary>The picture on screen, upright, in its own pixels (0 while not known): what a box's numbers are of.</summary>
    public int PictureWidth { get; init; }
    public int PictureHeight { get; init; }
    public string VideoCodec { get; init; } = "";
    public double VideoFps { get; init; }
    public bool VideoHdr { get; init; }
    public long DroppedFrames { get; init; }
    public string HwDec { get; init; } = "";
    /// <summary>The thumbnail being made here; null while none is.</summary>
    public CoverNow? Cover { get; init; }
    /// <summary>The thumbnail that is being made gets another picture: it is on its way, and <see cref="Cover"/> is there again with it.</summary>
    public bool CoverComing { get; init; }
    public double UprightAspect { get; init; }
    public bool ClearVoice { get; init; }
    public int ClearVoiceLevel { get; init; } = 50;
    public SubtitleFile? Subtitle { get; init; }
    /// <summary>Counts up whenever the subtitle's lines or times changed (the explorer redraws).</summary>
    public int SubtitleVersion { get; init; }
    /// <summary>The subtitle has changes that are not saved yet.</summary>
    public bool SubtitleDirty { get; init; }
    public bool HasOwnSubtitle { get; init; }
    public bool SubtitlesVisible { get; init; } = true;
    public int SubtitlePercent { get; init; } = 100;
    public double SubtitleDelay { get; init; }
    public double AudioDelay { get; init; }
    public bool InfoOn { get; init; }
    /// <summary>Why the video stuttered last, in plain words (empty: it has not).</summary>
    public string Stutter { get; init; } = "";
    /// <summary>One thing that may help with it, chosen from the settings as they are now (empty: nothing to say).</summary>
    public string StutterHelp { get; init; } = "";
    /// <summary>A 4K video plays and the program's other work is to rest meanwhile.</summary>
    public bool FourK { get; init; }
    /// <summary>A cover's own picture is on screen instead of its original ("show the cover").</summary>
    public bool CoverView { get; init; }
    /// <summary>A file made from the original is on in its place (<see cref="CoverView"/> is true as well): its path.</summary>
    public string? MadeView { get; init; }
    public Task<FileFacts?>? OpenedFile { get; init; }
    /// <summary>The file on screen was made from another one, which is known (the way back to it is offered).</summary>
    public bool HasSource { get; init; }
    public bool FullScreen { get; init; }
    /// <summary>The window stays above all others.</summary>
    public bool OnTop { get; init; }
    public string Speaker { get; init; } = "";
    /// <summary>The speakers Windows has now: what mpv calls each, and its name.</summary>
    public IReadOnlyList<(string Device, string Name)> Speakers { get; init; } = [];
}
