using System.Runtime.InteropServices;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Media.Mpv;

// What the large view can do to what it shows: playing, the look, the turn and zoom, the part, the box,
// subtitles, the file information, saving a scene, and the seek bar's small pictures.
public sealed partial class ViewerEngine {
    // ----- playing -----

    bool stepping, stepPending;
    double stepFrom, stepCheckAt, dragSeekMs, holdPositionUntil;
    int stepDirection;

    // (byPerson: not the moment it is held for while a thumbnail is saved.)
    void TogglePause(bool byPerson = true) {
        if (!Motion) return;
        bool to = !paused;
        if (cover is { } making) {
            making.StopMoves = to && byPerson ? moves : -1;
            // (Asked before it plays on: the moment of the scene that stood still.)
            if (!to && byPerson) session.Get("time-pos", value => { if (cover == making && value is double seconds) { making.LeftMs = seconds * 1000; Publish(); } });
        }
        // (Stopped on its last scene, as the settings asked for: playing again starts it from the beginning. ViewerEngine.End.)
        if (!to && eof && endHolds && !stepping) { session.Command("seek", "0", "absolute+exact"); positionMs = 0; }
        if (!to) { EndStepping(); if (cover != null) cover.SceneMoved = true; }
        // (The part's end was marked while it stood still: playing on stays in the part. See MarkPart.)
        if (!to && partFromStartOnPlay) { partFromStartOnPlay = false; if (part.Whole && part.Repeat) SeekTo(part.Start!.Value); }
        paused = to;
        session.Set("pause", to);
        KeepSilence();
        dirty = true;
        Publish();
    }

    double refreshAt;
    // How long one picture of the video on now shows, in milliseconds (0: not known yet).
    double frameMs;

    /// <summary>Stops on the scene that shows and tells which one that is (on the worker; null for a photo).</summary>
    public void StopHere(Action<double?> there) => session.Post(() => {
        if (!Motion) { there(null); return; }
        if (!paused) TogglePause();
        double known = positionMs;
        session.Get("time-pos", value => there(value is double seconds ? seconds * 1000 : known));
    });

    /// <summary>Plays or pauses (the controls window's button).</summary>
    public void SetPaused(bool value) => session.Post(() => { if (Motion && paused != value) TogglePause(); });

    // D and F stop at the last scene instead of going round to the start: while stepping, the file does not
    // loop and stays open at its end (design 6.2). Playing again, or moving elsewhere, puts the loop back.
    void EndStepping() {
        pictureNext = 0;
        Hurry(false);
        if (!stepping) return;
        stepping = false;
        // (It goes round again, or stays on its last scene at the end, as the settings say: ViewerEngine.End.)
        ApplyEndWay(force: true);
        session.Set("framedrop", FramedropNow);
        if (eof || (durationMs > 0 && positionMs >= durationMs - 1)) { session.Command("seek", "0", "absolute+exact"); positionMs = 0; }
    }

    void SeekTo(double ms, bool exact = true) {
        if (!Motion) return;
        EndStepping();
        // (A picture that was on its way is not waited for: the move takes its place.)
        pictureStep = 0;
        pictureStepUntil = 0;
        ms = Math.Clamp(ms, 0, endsMs > 0 ? lastMs : durationMs);
        SeekBegun(exact ? ms : null);
        session.Command("seek", (ms / 1000).ToString("0.######", Inv), exact ? "absolute+exact" : "absolute+keyframes");
        // What mpv reports for a moment is still the place before the move: the bar shows where it is going.
        positionMs = ms;
        holdPositionUntil = Now + 500;
        dirty = true;
        statusStale = true;
    }

    // Where the player stands right now, asked of it once (after a move, when what it said meanwhile was not taken).
    void ReadPosition() {
        long mine = serial;
        session.Get("time-pos", value => {
            // (Another file, or another move begun meanwhile: that one's own turn comes.)
            if (mine != serial || value is not double seconds || holdPositionUntil > 0 || drag == Drag.Seek) return;
            double ms = seconds * 1000;
            if (endsMs > 0 && ms > endsMs - 0.5) ms = lastMs;
            if (Math.Abs(ms - positionMs) <= 0.01) return;
            positionMs = ms;
            dirty = true;
            Publish();
        });
    }

    /// <summary>For the checks: as if a move had been asked for whose end the player never says (the bar holds a place the
    /// video is not at).</summary>
    public void HoldPlaceForChecks(double ms) => session.Post(() => { positionMs = ms; holdPositionUntil = Now + 500; dirty = true; Publish(); });

    /// <summary>Moves to a moment of the video (the subtitle explorer, the controls window).</summary>
    public void Seek(double ms) => session.Post(() => SeekTo(ms));

    void Skip(int direction, double seconds) {
        double to = Math.Min(Math.Max(0, durationMs - 1), positionMs + direction * seconds * 1000);
        SeekTo(to);
        // (Held down, where the key is taking the video is read ahead: ViewerEngine.Lead.)
        if (LeadOn) keyLead.Note(Now, to);
    }

    /// <param name="stepMs">How far D and F go; 0 for one picture of the video at a time.</param>
    /// <param name="repeat">The key is being held down.</param>
    void StepScene(int direction, int stepMs, bool repeat = false) {
        if (drag == Drag.Seek) return;
        if (!stepping) {
            stepping = true;
            session.Set("loop-file", "no");
            session.Set("keep-open", "always");
            // (Every picture is shown, also one that comes late.)
            session.Set("framedrop", "no");
        }
        if (!paused) { paused = true; session.Set("pause", true); KeepSilence(); Publish(); }
        if (direction < 0 && positionMs <= 0.5) return;   // the first scene: nothing before it
        if (direction > 0 && endsMs > 0 && positionMs >= lastMs - 0.5) return;   // the last one: nothing after it
        // One picture at a time, or a time that is no longer than one picture (0.03 s in a video of 30 a second).
        if (stepMs <= 0 || frameMs > 0 && Math.Round(stepMs / frameMs) <= 1) { StepPicture(direction, repeat); return; }
        if (pictureStep != 0) return;
        if (!stepPending && stepCheckAt == 0) stepFrom = positionMs;
        stepDirection = direction;
        stepPending = true;
        holdPositionUntil = 0;
        double by = direction * stepMs;
        if (frameMs > 0) {
            // A whole number of the video's own pictures, the same number forward and back (at 24 pictures a second
            // a plain 0.2 s went five forward and four back; found at step 3 with a real file). The player shows
            // the first picture at or after the moment asked for, so the moment is put half a picture before the
            // one wanted: from either side that picture is then the first.
            int pictures = Math.Max(1, (int)Math.Round(stepMs / frameMs));
            by = direction * pictures * frameMs - frameMs / 2;
        } else {
            // Not told by the file: what the player has counted while playing is used from the next step on.
            long mine = serial;
            session.Get("estimated-vf-fps", value => { if (mine == serial && frameMs <= 0 && value is double perSecond && perSecond > 0.5) frameMs = 1000 / perSecond; });
        }
        if (endsMs > 0) by = Math.Min(by, lastMs - positionMs - 1);
        SeekBegun(null);
        session.Command("seek", (by / 1000.0).ToString("0.######", Inv), "relative+exact");
    }

    // ----- one picture at a time -----
    //
    // Forward, the player shows the picture that comes next: it reads on from where it is and looks for nothing, so
    // it is lighter than a move, and no picture is left out where the pictures of a file last differently long (a
    // GIF). Back, it goes to exactly the picture before. No sound is heard for it.
    //
    // The player shows that next picture when its time has come, as in playing: after a picture that shows for long (a
    // GIF, a video of a few pictures a second) it would wait that long. For those it is told to hurry, and told its own
    // speed again before it plays on. And it plays with the speaker: while the speaker is not open yet (the first
    // second of the first video), or when the picture has not come after a moment, the picture is moved to instead.
    //
    // One is on its way at a time. The player would count every one it is told and go on showing them after the key
    // was let go; so a key that is held down asks for the next only once the last has come. Keys pressed one by one
    // meanwhile are counted (a few at most), so that none of them is lost.

    // The way of the picture that is on its way (0: none), how many were asked for meanwhile (forward less back), and
    // when to stop waiting. pictureMoved: it is moved to (the end of the move is told), not played to.
    int pictureStep, pictureNext, pictureStepNumber;
    double pictureStepUntil;
    bool pictureMoved, hurried;

    void Hurry(bool on) {
        if (hurried == on) return;
        hurried = on;
        session.Set("speed", on ? 100 : speed);
    }

    void StepPicture(int direction, bool repeat) {
        if (pictureStep != 0 || stepPending) { if (!repeat) pictureNext = Math.Clamp(pictureNext + direction, -8, 8); return; }
        if (direction > 0 && eof) return;   // the last picture is up: nothing after it
        stepCheckAt = 0;
        stepFrom = positionMs;
        stepDirection = direction;
        pictureStep = direction;
        holdPositionUntil = 0;
        SeekBegun(null);
        bool played = direction > 0 && aoOpen;
        if (played) Hurry(heldGif != null || moving != null || frameMs <= 0 || frameMs > 45);
        AskPicture(played);
    }

    void AskPicture(bool played) {
        pictureMoved = !played;
        // (A picture that never comes, as after the last one of a file whose length was told wrong, is not waited for.)
        pictureStepUntil = Now + (played ? 400 : 1500);
        int mine = ++pictureStepNumber;
        void Refused(int error, object? _) { if (error < 0 && mine == pictureStepNumber) PictureStepOver(); }
        if (played) session.Command(Refused, "frame-step", "1", "mute");
        // (A move by half a picture comes to the next one. It is added to a move that is still on its way, as the one
        // right after a file is opened; the player's own "one picture on, by moving" would start from where that began.)
        else if (pictureStep > 0) session.Command(Refused, "seek", ((frameMs > 0 ? frameMs / 2 : 15) / 1000).ToString("0.######", Inv), "relative+exact");
        else session.Command(Refused, "frame-back-step");
    }

    // The picture has not come in the time given.
    void PictureLate() {
        if (pictureStep > 0 && !pictureMoved && paused) { session.Set("pause", true); AskPicture(false); }
        else PictureStepOver(waitedOut: true);
    }

    // The picture came (or none will): what waits for a move to end goes on, and so does a key pressed meanwhile.
    void PictureStepOver(bool waitedOut = false) {
        if (pictureStep == 0) return;
        pictureStep = 0;
        pictureStepUntil = 0;
        // (The player stops by itself after the one picture: asked to play meanwhile, it is told again. And one that was
        // waited for in vain is not left to come later.)
        if (!paused || waitedOut) session.Set("pause", paused);
        SeekEnded();
        if (pictureNext == 0 || !paused || !Motion) { pictureNext = 0; return; }
        int next = Math.Sign(pictureNext);
        pictureNext -= next;
        int left = pictureNext;
        StepScene(next, host.Settings().Get(AppSettings.PictureStep), repeat: true);
        // (At the first or the last picture nothing was begun: what was counted is let go.)
        pictureNext = pictureStep != 0 || stepPending ? left : 0;
    }

    // One step is one scene, and never finer than the video's own pictures: when the move ended on the picture
    // it started from (a slow video), one picture further is asked for.
    void CheckStep() {
        if (!stepping || stepPending || pictureStep != 0) return;
        if (Math.Abs(positionMs - stepFrom) < 0.5) SeekBegun(null);
        if (Math.Abs(positionMs - stepFrom) < 0.5) session.Command(stepDirection > 0 ? "frame-step" : "frame-back-step");
    }

    void SetSpeed(double value) {
        speed = lastSpeed = Math.Clamp(value, 0.2, 4);
        hurried = false;
        session.Set("speed", speed);
        RateChanged();
        Note(ViewerTexts.Speed.Format(speed));
        Publish();
    }

    void SetVolume(double value, bool note = true) {
        volume = Math.Clamp(value, 0, 100);
        if (muted) { muted = false; session.Set("mute", false); }   // moving the volume turns the sound back on
        session.Set("volume", volume);
        if (note) Note(ViewerTexts.VolumeNote.Format((int)Math.Round(volume)));
        dirty = true;
        Publish();
    }

    /// <summary>The volume, sound off and "clear voice" this window starts with (remembered from last time).</summary>
    public void SetSound(double startVolume, bool startMuted, bool voice, int voiceLevel) => session.Post(() => {
        volume = Math.Clamp(startVolume, 0, 100);
        muted = startMuted;
        clearVoice = voice;
        clearVoiceLevel = Math.Clamp(voiceLevel, 1, 100);
        session.Set("volume", volume);
        session.Set("mute", muted);
        session.Set("af", ClearVoice.Filter(clearVoice, clearVoiceLevel));
        Publish();
    });

    /// <summary>The speaker the sound comes from ("" = the Windows default) and the volume kept for it.</summary>
    public void SetSpeaker(string device, double? itsVolume) => session.Post(() => {
        speakerWanted = device;
        speakerWantedVolume = itsVolume;
        // Not plugged in, or not listed by Windows yet: the default for now, and the one asked for once it is there.
        if (device.Length > 0 && !speakers.Any(s => s.Device == device)) UseSpeaker("", null);
        else UseSpeaker(device, itsVolume);
    });

    /// <summary>The speaker and its volume that the first sound is to come from already (asked for before a file is opened).
    /// When Windows does not have it, the Windows default and the volume of before take over.</summary>
    public void StartSpeaker(string device, double itsVolume) => session.Post(() => {
        if (device.Length == 0 || speakers.Count > 0 && !speakers.Any(s => s.Device == device)) return;
        speakerWanted = device;
        speakerWantedVolume = itsVolume;
        if (speakers.Count == 0) volumeBeforeSpeaker = volume;
        UseSpeaker(device, itsVolume);
    });

    string speakerWanted = "";
    double? speakerWantedVolume, volumeBeforeSpeaker;

    void UseSpeaker(string device, double? itsVolume) {
        if (device == speaker) return;
        speaker = device;
        session.Set("audio-device", device.Length == 0 ? "auto" : device);
        if (itsVolume is { } v) { volume = Math.Clamp(v, 0, 100); session.Set("volume", volume); }
        dirty = true;
        Publish();
    }

    void ToggleClearVoice() {
        if (!hasSound) { Note(ViewerTexts.ClearVoiceNoSound.Now); return; }
        clearVoice = !clearVoice;
        session.Set("af", ClearVoice.Filter(clearVoice, clearVoiceLevel));
        Note(clearVoice ? ViewerTexts.ClearVoiceOn.Format(clearVoiceLevel) : ViewerTexts.ClearVoiceOff.Now);
        Publish();
    }

    /// <summary>Choosing a strength also turns "clear voice" on.</summary>
    public void SetClearVoice(int strength) => session.Post(() => {
        strength = Math.Clamp(strength, 1, 100);
        if (clearVoice && strength == clearVoiceLevel) return;   // the same strength again would only interrupt the sound
        clearVoice = true;
        clearVoiceLevel = strength;
        session.Set("af", ClearVoice.Filter(true, strength));
        Note(ViewerTexts.ClearVoiceOn.Format(strength));
        Publish();
    });

    // ----- the look: brightness (three styles), contrast, saturation, color temperature, sharpness -----

    readonly record struct Look(int Level, LightStyle Style, AdjustValues Rest, AdjustSpots Spots);
    Look? lookBefore, lookAfter, autoBefore, autoAfter;
    int lastSharpness = 40;

    Look LookNow => new(level, style, adjust with { Brightness = 0 }, Spots);
    AdjustValues FullAdjust => (adjust with { Brightness = Light.Encode(level, style) }).Clamped();
    bool CanUndoLook => lookBefore != null && LookNow == lookAfter;
    bool CanUndoAuto => autoBefore != null && LookNow == autoAfter;

    // The one way a whole look goes on and comes off: the brightness and its style, the rest, and the spots.
    void SetLook(Look look) {
        styleFadeFrom = null;
        if (!look.Spots.Equals(Spots)) { if (drag == Drag.Spot) CancelDrags(); spots.Put(look.Spots); }
        level = Light.Clamp(look.Level);
        style = look.Style;
        adjust = (look.Rest with { Brightness = 0 }).Clamped();
        ApplyShaders();
        dirty = true;
        SayCoverMoved();
        Publish();
    }

    // ----- the brightness rule's numbers -----

    // A file that comes without a thumbnail's look, and [All normal], have the numbers set in the options.
    LightNumbers? OptionsNumbers => host.Settings().RuleNumbers;
    LightNumbers? numbersWanted;
    int numbersPosted;
    bool peekFirst;
    // The numbers a thumbnail put on the file with its look, while they are not the options' ones (the formula says so
    // from this, not from comparing numbers, which come to the column at other moments while a line is dragged). They
    // stop being the thumbnail's once the person sets numbers; [All normal] and the next file put others on, and its
    // [Undo] brings them back.
    bool coverNumbersOn;
    LightNumbers? coverNumbers;

    void CoverNumbersIn(LightNumbers? numbers) {
        coverNumbers = numbers;
        coverNumbersOn = numbers != OptionsNumbers;
    }

    bool CoverNumbersShown => coverNumbersOn && adjust.Numbers == coverNumbers;

    /// <summary>The person set other numbers (the options, the column at the right of the large view): the file on screen takes them
    /// at once, as something set by hand. Only the shaders' values change; while a line is dragged the last of many is taken.</summary>
    public void SetNumbers(LightNumbers? numbers) {
        Volatile.Write(ref numbersWanted, numbers);
        if (Interlocked.Exchange(ref numbersPosted, 1) == 1) return;
        session.Post(() => {
            Volatile.Write(ref numbersPosted, 0);
            var now = Volatile.Read(ref numbersWanted);
            bool wasCover = CoverNumbersShown;
            coverNumbersOn = false;
            if (now == adjust.Numbers) { if (wasCover) Publish(); return; }
            adjust = adjust with { Numbers = now };
            ApplyShaders();
            dirty = true;
            SayCoverMoved();
            Publish();
        });
    }

    /// <summary>While on, the screen shows the first numbers ([Hold for the first numbers]); nothing else changes.</summary>
    public void PeekFirstNumbers(bool on) => session.Post(() => {
        if (peekFirst == on) return;
        peekFirst = on;
        ApplyShaders();
    });

    // ----- what a thumbnail puts on its original -----

    // What was put on the file that is on, and what that came to: a look or a turn that is another one now was set by the person.
    CoverLook? putOn;
    (Look Look, double Turn) put;
    // The corner says it with the first scene.
    bool putSays;
    // The turned picture is made as big as shows all of it, again with every size of the room, until the person zooms or moves it.
    bool fitTurned;
    double? fitZoom;
    // The cropped/zoomed thumbnail's framing is kept across room resizes until the person zooms, pans, turns or resets it.
    CropFraction? fitCrop;
    ViewPose? fitCropPose;
    // The first scene is not seen before what belongs on it is on.
    bool hidden;
    double hiddenSince;

    double TurnNow => enlargedArea != null ? poseBeforeEnlarge.Rotation : pose.Rotation;
    bool LookByHand => LookNow != put.Look || Math.Abs(TurnNow - put.Turn) > 0.01;

    static Look LookOf(CoverLook from) => new(Light.Level(from.Adjust.Brightness), Light.Style(from.Adjust.Brightness), from.Adjust with { Brightness = 0 }, from.Spots);

    // For a file that is about to be opened: nothing is told to the player yet.
    void TakeLook(CoverLook from) {
        var to = LookOf(from);
        level = to.Level;
        style = to.Style;
        adjust = to.Rest.Clamped();
        spots.Put(to.Spots);
        TurnTo(from.Turn);
        if (from.HasCrop) {
            fitCrop = from.Crop;
            fitCropPose = null;
            fitTurned = false;
        } else {
            fitCrop = null;
            fitCropPose = null;
        }
        putSays = !from.IsPlain;
        CoverNumbersIn(adjust.Numbers);
    }

    void TurnTo(double degrees) {
        pose = ViewPose.Plain with { Rotation = degrees };
        turn = (((int)Math.Round(degrees) % 360) + 360) % 360;
        fitTurned = degrees != 0;
        fitZoom = null;
    }

    // A photo that gets adjustments only: its shaders don't depend on what is known once it is open, so they are given to the
    // player before it, and nothing has to be kept out of sight. (Where the player draws with them, before or after it makes the
    // picture smaller, is worked out from the size the records know, and put right when the file says it.) False: not such a one.
    bool LookAhead(CoverLook look) {
        if (!isImage || look.Spots.Shows || look.Turn != 0 || look.HasCrop || size.Width <= 0) return false;
        var full = FullAdjust;
        var shown = ViewLayout.Fit(look.Height > 0 ? (double)look.Width / look.Height : 0, Room);
        shaderLate = look.Width > 0 && shown.Width * shown.Height < (double)look.Width * look.Height * 0.95;
        var files = Shaders.Files(full, false, shaderLate);
        string folder = Path.Combine(host.WorkFolder, "shaders");
        string list = string.Join(";", files.Select(f => Path.Combine(folder, f))), options = Shaders.Options(full, PlayerPlacement.Plain);
        shadersShow = files.Count > 0;
        if (options != shaderOptions && options.Length > 0) { shaderOptions = options; session.Set("glsl-shader-opts", options); }
        if (list != shaderList) { shaderList = list; session.Set("glsl-shaders", list); }
        return true;
    }

    // The player draws black until the shaders, the turn and the place of the new file are in (ApplyPose shows it again).
    void HidePicture() {
        if (hidden) return;
        hidden = true;
        session.Set("brightness", "-100");
    }

    void ShowPicture() {
        if (!hidden) return;
        hidden = false;
        session.Set("brightness", "0");
    }

    void FitTurned() {
        if (fitZoom is { } before && (pose.Zoom != before || pose.PanX != 0 || pose.PanY != 0 || Math.Abs(pose.Rotation - put.Turn) > 0.01)) { fitTurned = false; return; }
        pose = pose with { Zoom = View.LeastZoom };
        fitZoom = pose.Zoom;
    }

    void FitCrop() {
        if (fitCrop is not { } crop) return;
        if (fitCropPose is { } before && (Math.Abs(pose.Zoom - before.Zoom) > 0.0005 || Math.Abs(pose.PanX - before.PanX) > 0.0005
            || Math.Abs(pose.PanY - before.PanY) > 0.0005 || Math.Abs(pose.Rotation - before.Rotation) > 0.01)) {
            fitCrop = null;
            fitCropPose = null;
            return;
        }
        var room = Room;
        var fit = ViewLayout.Fit(uprightAspect, room);
        if (fit.Width <= 0 || fit.Height <= 0) return;
        double shownW = crop.Width * fit.Width, shownH = crop.Height * fit.Height;
        double least = (View with { Pose = ViewPose.Plain with { Rotation = pose.Rotation } }).LeastZoom;
        double zoom = Math.Clamp(Math.Min(room.Width / Math.Max(1, shownW), room.Height / Math.Max(1, shownH)), least, ViewLayout.MaxZoom);
        var center = ViewLayout.Turn(new PointD((crop.X + crop.Width / 2 - 0.5) * fit.Width, (crop.Y + crop.Height / 2 - 0.5) * fit.Height), pose.Rotation);
        var next = new ViewPose(pose.Rotation, zoom, -center.X * zoom / room.Width, -center.Y * zoom / room.Height);
        pose = (View with { Pose = next }).Clamped();
        fitCropPose = pose;
    }

    // Another thumbnail of the file that is on was chosen: what it puts on it, unless the person has set the file themself.
    void PutLook(CoverLook? from) {
        if (from == null || cover != null || awaitingStart || failed || LookByHand) return;
        var to = LookOf(from);
        bool turns = Math.Abs(from.Turn - TurnNow) > 0.01;
        bool crops = from.Crop != putOn?.Crop;
        if (to != LookNow || turns || crops) {
            lookBefore = lookAfter = autoBefore = autoAfter = null;
            spotAuto = null;
            if (to != LookNow) { CoverNumbersIn(to.Rest.Numbers); SetLook(to); }
            if (turns || crops) {
                LeaveAreaView();
                turning = false;
                TurnTo(from.Turn);
                if (from.HasCrop) { fitCrop = from.Crop; fitCropPose = null; fitTurned = false; }
                else { fitCrop = null; fitCropPose = null; }
                // (The spots of the first scene of a file are put right the same way.)
                put = (LookNow, pose.Rotation);
                ApplyPose();
            }
            if (!from.IsPlain) Note(PutWords(from));
        }
        putOn = from;
        put = (LookNow, TurnNow);
        Publish();
    }

    // "Q로", "M으로", "PageDown으로": selects the Korean particle 로/으로 based on the key name pronunciation.
    static string Ro(string key) {
        string last = key.Length > 0 && key.LastIndexOf('+') is var at && at < key.Length - 1 ? key[(at + 1)..] : key;
        return last.Length > 0 && (last is "M" or "N" or "PageUp" or "PageDown" or "Home" or "Tab" || last[^1] is '0' or '3' or '6') ? "으로" : "로";
    }

    // The key a command has now, for the corner notes that name it (none: the words without it).
    string KeyNow(string command) => KeyNames.Of(host.Settings().ViewerKeys(), command);
    string LookResetWords() => KeyNow("brightnessReset") is { Length: > 0 } key ? ViewerTexts.LookReset.Format(key) : ViewerTexts.LookResetNoKey.Now;
    internal string AutoDoneWords() => KeyNow("autoAdjust") is { Length: > 0 } key ? ViewerTexts.AutoDone.Format(key) : ViewerTexts.AutoDoneNoKey.Now;
    string PartNoneWords() => KeyNow("partCycle") is { Length: > 0 } key
        ? ViewerTexts.PartNone.Format(L.IsKorean ? key + (char.IsLetterOrDigit(key[^1]) ? "" : " ") + Ro(key) : key) : ViewerTexts.PartNoneNoKey.Now;

    string PutWords(CoverLook from) {
        if (!from.HasLook) {
            if (from.Turn != 0 && from.HasCrop) return ViewerTexts.TurnZoomPut.Now;
            if (from.HasCrop) return ViewerTexts.ZoomPut.Now;
            return ViewerTexts.TurnPut.Now;
        }
        string key = KeyNames.Of(host.Settings().ViewerKeys(), "brightnessReset");
        return key.Length > 0 ? ViewerTexts.LookPut.Format(L.IsKorean ? key + Ro(key) : key) : ViewerTexts.LookPutNoKey.Now;
    }

    void ChangeBrightness(int direction, int step) {
        styleFadeFrom = null;
        level = Light.Clamp(level + direction * step);
        ApplyShaders();
        SayCoverMoved();
        LightNote(level == 0 ? ViewerTexts.BrightnessNormal.Now : ViewerTexts.BrightnessNote.Format(level, ViewerTexts.StyleName(style).Now));
        Publish();
    }

    /// <summary>A brightness type chosen in the list of types, or shown while the list is gone through: the chosen spot's
    /// (or the next one's) while spots are drawn, as the [밝기 종류] button says, else the whole picture's.</summary>
    public void SetLightStyle(LightStyle to) => session.Post(() => PutStyle(to));

    void SwitchStyle() {
        var next = Light.NextStyle(style, host.Settings().KeyCycle);
        BeginStyleFade(next);
        Note(ViewerTexts.BrightnessStyleNote.Format(ViewerTexts.StyleName(style).Now));
        Publish();
    }

    // Smoothly morphs the brightness curve over 220 ms when switching types, so the screen never snaps or flashes.
    const double StyleFadeMs = 220;
    Light.Curve? styleFadeFrom;
    double styleFadeAt;

    Light.Curve? StyleFadeCurve(AdjustValues full) {
        if (styleFadeFrom is not { } from || level == 0) return null;
        double t = Math.Clamp((Now - styleFadeAt) / StyleFadeMs, 0, 1);
        double smooth = t * t * (3 - 2 * t);
        return Light.Blend(from, Light.CurveOf(full.Brightness, full.Numbers), smooth);
    }

    void BeginStyleFade(LightStyle to) {
        if (level != 0 && style != to) {
            var cur = peekFirst ? FullAdjust with { Numbers = null } : FullAdjust;
            styleFadeFrom = StyleFadeCurve(cur) ?? Light.CurveOf(cur.Brightness, cur.Numbers);
            styleFadeAt = Now;
        } else {
            styleFadeFrom = null;
        }
        style = to;
        ApplyShaders();
    }

    int StyleFadeTick(double now) {
        if (styleFadeFrom == null) return int.MaxValue;
        if (level == 0 || now - styleFadeAt >= StyleFadeMs) {
            styleFadeFrom = null;
            if (loaded && !failed) ApplyShaders(lookChanged: false);
            return int.MaxValue;
        }
        if (loaded && !failed) ApplyShaders(lookChanged: false);
        return 16;
    }

    // One step is the adjust step; held, it grows to two and then four steps (the brightness keys too:, 5).
    int HeldStep(string command, bool repeat, SettingsSnapshot settings) {
        double now = Now;
        if (!repeat || command != stepCommand) { stepCommand = command; stepSince = now; }
        double held = now - stepSince;
        return settings.Get(AppSettings.BrightnessStep) * (held < 600 ? 1 : held < 1500 ? 2 : 4);
    }

    void StepLook(int field, int direction, string command, bool repeat, SettingsSnapshot settings) {
        int step = HeldStep(command, repeat, settings);
        SetField(field, Field(field) + direction * step);
        var name = field == 1 ? ViewerTexts.Contrast : field == 2 ? ViewerTexts.Saturation : field == 3 ? ViewerTexts.Temperature : ViewerTexts.Sharpness;
        Note(name.Now + " " + Field(field).ToString("+0;-0;0", Inv));
    }

    int Field(int field) => field switch {
        0 => level, 1 => adjust.Contrast, 2 => adjust.Saturation, 3 => adjust.Temperature, 5 => adjust.Highlights, 6 => adjust.Shadows, 7 => adjust.Vibrance, _ => adjust.Sharpness,
    };

    void SetField(int field, int value) {
        if (field == 0) level = Light.Clamp(value);
        else adjust = (field switch {
            1 => adjust with { Contrast = value }, 2 => adjust with { Saturation = value }, 3 => adjust with { Temperature = value },
            5 => adjust with { Highlights = value }, 6 => adjust with { Shadows = value }, 7 => adjust with { Vibrance = value }, _ => adjust with { Sharpness = value },
        }).Clamped();
        ApplyShaders();
        Publish();
    }

    /// <summary>One line of the adjust panel changed: 0 brightness level, 1 contrast, 2 saturation, 3 color temperature, 4 sharpness,
    /// 5 bright areas, 6 dark areas, 7 vibrance.</summary>
    /// <remarks>While spots are drawn the lines are the chosen spot's (or the next one's); 5, 6 and 7 are always the whole picture's.</remarks>
    public void SetAdjust(int field, int value) => session.Post(() => {
        if (!spots.Editing || field >= 5) { SetField(field, value); return; }
        spots.SetField(field, value);
        SpotsChanged();
    });

    void ToggleSharpen() {
        if (adjust.Sharpness > 0) { lastSharpness = adjust.Sharpness; SetField(4, 0); } else SetField(4, lastSharpness);
        Note(adjust.Sharpness > 0 ? ViewerTexts.SharpenOn.Format(adjust.Sharpness) : ViewerTexts.SharpenOff.Now);
    }

    // Q: every adjustment back to normal; Q again brings back the look from just before.
    void ToggleResetLook() {
        if (CanUndoLook) {
            var back = lookBefore!.Value;
            lookBefore = lookAfter = null;
            SetLook(back);
            Note(ViewerTexts.LookBack.Now);
            return;
        }
        var before = LookNow;
        SetLook(new Look(0, LightStyle.Soft, AdjustValues.None with { Numbers = OptionsNumbers }, AdjustSpots.None));
        if (before == LookNow) { lookBefore = lookAfter = null; Note(ViewerTexts.LookNormal.Now); Publish(); return; }
        lookBefore = before;
        lookAfter = LookNow;
        Note(LookResetWords());
        Publish();
    }

    // =: auto adjust from the scene on screen; again, back as it was.
    void ToggleAutoLook() {
        if (CanUndoAuto) {
            var back = autoBefore!.Value;
            autoBefore = autoAfter = null;
            SetLook(back);
            Note(ViewerTexts.LookBack.Now);
            return;
        }
        long mine = serial;
        // (Worked out with the brightness rule's numbers of the screen, which come with what is found.)
        var numbers = adjust.Numbers;
        OwnScene(frame => {
            if (frame == null) { session.Post(() => { if (mine == serial) Note(ViewerTexts.AutoFailed.Now); }); return; }
            // Working it out takes a moment: off the player's worker, so the mouse and keys are still answered.
            Task.Run(() => {
                AdjustValues found;
                try { var tight = FrameWork.Tight(frame); found = ColorAdjust.EstimateAuto(tight.Data, tight.Width, tight.Height, numbers); }
                catch (Exception problem) { ErrorLog.Quiet(problem); return; }
                session.Post(() => {
                    if (mine != serial) return;
                    var before = LookNow;
                    if (found.IsIdentity) { Note(ViewerTexts.AutoNothing.Now); return; }
                    SetLook(new Look(Light.Level(found.Brightness), LightStyle.Soft, found, Spots));
                    autoBefore = before;
                    autoAfter = LookNow;
                    Note(AutoDoneWords());
                    Publish();
                });
            });
        });
    }

    void ApplyShaders(bool lookChanged = true) {
        var full = peekFirst ? FullAdjust with { Numbers = null } : FullAdjust;
        // (A video stored lying on its side is turned upright by the player after our turn.)
        var place = Placement().ForStored(metaRotate);
        // Shown smaller than it is stored? Then there are fewer dots to work on after the player has made it
        // smaller (see Shaders), and the color part of the picture, which is stored at half the size, is brought
        // up to size the plain way: the fine way is the biggest single cost of a 4K scene and can't be seen once
        // the whole is made smaller (measured at step 3: 19.4 -> 10.3 ms a scene without any adjustment, the
        // picture 0.1 of 255 apart). A little past the line before it changes back, so a window being pulled
        // across it does not flip back and forth.
        var shown = View.Picture;
        double stored = (double)texWidth * texHeight, drawn = shown.Width * shown.Height;
        if (stored > 0 && drawn > 0) shaderLate = shaderLate ? drawn < stored * 1.05 : drawn < stored * 0.95;
        string chroma = shaderLate ? "bilinear" : "lanczos";
        if (chroma != chromaScale) { chromaScale = chroma; session.Set("cscale", chroma); }
        // "Draw big videos the light way" (see Drawing): the last making-smaller the plain way, and where that is
        // not enough the stored picture made smaller before anything else is done with it.
        basePlan = Drawing.For(host.Settings().Get(AppSettings.LightDrawing), !isImage, place.Turned, stored > 0 && drawn > 0 ? Math.Sqrt(drawn / stored) : 0, basePlan, FourKWay());
        drawPlan = Effective(basePlan);
        if (scalerPlain != drawPlan.Plain) {
            scalerPlain = drawPlan.Plain;
            foreach (var (name, value) in Drawing.ScalerOptions(drawPlan.Plain)) session.Set(name, value);
        }
        string folder = Path.Combine(host.WorkFolder, "shaders");
        // (With no spot this is Shaders.Files and Shaders.Options and nothing else.)
        var spotted = SpotsDrawn;
        var files = SpotShaders.Files(full, spotted, place.Turned, shaderLate, hdr);
        foreach (string own in spotted.Count == 0 ? [] : files.Where(f => SpotShaders.TextOf(f) != null).ToList())
            if (!WriteSpotShader(own)) { spotted = []; files = Shaders.Files(full, place.Turned, shaderLate, hdr); }
        shadersShow = files.Count > 0;
        if (drawPlan.Smaller) files.Insert(0, Drawing.SmallerFile);
        string list = string.Join(";", files.Select(f => Path.Combine(folder, f)));
        string options = string.Join(",", new[] { Shaders.Options(full, place, hdr, StyleFadeCurve(full)), SpotShaders.Options(spotted, metaRotate, uprightAspect, spotted.Count > 0 ? PieceDrawn(place.Turned) : default, full.Numbers), Drawing.Options(drawPlan) }.Where(o => o.Length > 0));
        if (options != shaderOptions && options.Length > 0) { shaderOptions = options; session.Set("glsl-shader-opts", options); }
        if (list != shaderList) { shaderList = list; session.Set("glsl-shaders", list); }
        // (Only the size it is drawn at changed: the picture looks the same, and the scenes kept for the bar's preview stay.)
        if (lookChanged) preview?.Forget();
    }

    bool shaderLate;
    string chromaScale = "";
    DrawPlan drawPlan = DrawPlan.Fine;
    // What "draw big videos the light way" says, before the measuring and the drawing lighter when busy (ViewerEngine.Busy).
    DrawPlan basePlan = DrawPlan.Fine;
    // A loaded shader changes what the picture looks like (an adjustment, the turn), not only how it is drawn.
    bool shadersShow;
    // What the player's scaler is set to now (it keeps it from file to file); null before the first time.
    bool? scalerPlain;

    /// <summary>A setting that changes how the picture is drawn was changed.</summary>
    public void DrawingChanged() => session.Post(() => {
        if (hdr) ApplyHdr();
        if (cover is { } making) { bool was = making.Frame.StillPicture; FrameSettings(making.Frame); making.Frame.StillPicture = was; FrameChanged(); }
        if (loaded && !failed) ApplyShaders();
        dirty = true;
    });

    /// <summary>For the checks: how the picture is being drawn now (read on the worker).</summary>
    internal DrawPlan DrawPlanForChecks => drawPlan;

    // ----- the turn, the zoom, the place -----

    void ApplyPose() {
        if (size.Width <= 0 || size.Height <= 0) return;
        ApplyBand();
        if (cover is { } making && uprightAspect > 0) PoseFromFrame(making);
        else if (enlargedArea != null && uprightAspect > 0) pose = AreaModel.PoseShowing(enlargedArea, Room, uprightAspect);
        else {
            if (fitCrop != null && uprightAspect > 0) FitCrop();
            else if (fitTurned && uprightAspect > 0) FitTurned();
            pose = View.Clamped();
        }
        var place = Placement();
        // A turn that begins: its shader and its numbers first, then the player stops fitting the picture (the other way round
        // one scene could show it pulled over the whole room). A turn that ends: the player fits it again first.
        if (place.Turned) ApplyShaders();
        string now = string.Create(Inv, $"{place.Zoom:0.####}|{place.PanX:0.#####}|{place.PanY:0.#####}");
        if (now != placement) {
            placement = now;
            session.Set("video-zoom", place.Zoom);
            session.Set("video-pan-x", place.PanX);
            session.Set("video-pan-y", place.PanY);
        }
        if (keepAspect == place.Turned) { keepAspect = !place.Turned; saidFor = ""; session.Set("keepaspect", keepAspect); }
        if (!place.Turned) ApplyShaders();
        if (hidden && uprightAspect > 0) ShowPicture();
        dirty = true;
        statusStale = true;
    }

    void StartTurning() {
        // Preserve current zoom and pan position while rotating.
        turning = true;
    }

    void Turn(int direction, bool held, int step) {
        LeaveAreaView();
        double now = Now;
        if (turning) turnQuietAt = now + 500;
        if (held && now < turnRestsUntil) return;   // a held key rests at a quarter turn
        if (!turning) StartTurning();
        turnQuietAt = now + 500;
        var (to, rests) = TurnRules.Step(turn, direction, step);
        if (rests) turnRestsUntil = now + 450;
        SetTurn(to);
    }

    void TurnQuarter(int direction) {
        LeaveAreaView();
        if (!turning) StartTurning();
        turnQuietAt = Now + 500;
        SetTurn(direction < 0 ? TurnRules.QuarterLeft(turn) : TurnRules.Quarter(turn));
    }

    void SetTurn(int degrees) {
        turn = degrees;
        pose = pose with { Rotation = degrees };
        ApplyPose();
        Note(turn == 0 ? ViewerTexts.RotationNormal.Now : ViewerTexts.RotationNote.Format(TurnRules.Shown(turn)));
        Publish();
    }

    // The angle, the size and the place all go back.
    void ResetTurn() {
        LeaveAreaView();
        turning = false;
        turn = 0;
        fitTurned = false;
        fitZoom = null;
        fitCrop = null;
        fitCropPose = null;
        pose = ViewPose.Plain;
        ApplyPose();
        Note(ViewerTexts.RotationNormal.Now);
        Publish();
    }

    /// <summary>Puts back a turn, zoom and place (the controls window's [Undo] after [Reset]).</summary>
    public void SetPose(ViewPose to) => session.Post(() => PutPose(to));

    void PutPose(ViewPose to) {
        LeaveAreaView();
        turning = false;
        fitTurned = false;
        fitZoom = null;
        fitCrop = null;
        fitCropPose = null;
        turn = (((int)Math.Round(to.Rotation) % 360) + 360) % 360;
        pose = to with { Rotation = turn };
        ApplyPose();
        Publish();
    }

    // ----- [Reset] in the controls window works both ways -----

    // Pressing Reset again restores the previous adjustment values (ResetToggle). The first press puts the usual value back and the button becomes [Undo];
    // pressed again, what was there just before comes back. Anything changed in between forgets it. The keys only reset, as
    // they did in the old app: there the two ways were the buttons' too.
    (double Before, double After)? speedUndo;
    (ViewPose Before, ViewPose After)? turnUndo, zoomUndo;
    (int Before, int After)? subSizeUndo;
    int subtitleSizeNow = 100;
    double savedVolume = 100, savedAudio, savedSubtitle;

    /// <summary>The [Reset] buttons that work both ways.</summary>
    public static readonly IReadOnlySet<string> BothWays = new HashSet<string> { "speedReset", "turnReset", "zoomReset", "subSizeReset", "volumeReset", "audioReset", "subReset" };

    // (Looked at whenever the status is put together: what is no longer as the reset left it is forgotten for good.)
    void ForgetUndos() {
        if (speedUndo is { } s && speed != s.After) speedUndo = null;
        if (turnUndo is { } t && pose != t.After) turnUndo = null;
        if (zoomUndo is { } z && pose != z.After) zoomUndo = null;
        if (subSizeUndo is { } b && subtitleSizeNow != b.After) subSizeUndo = null;
    }

    /// <summary>One of the <see cref="BothWays"/> buttons was pressed (any thread).</summary>
    public void ResetOrUndo(string id) => session.Post(() => {
        // (While a thumbnail is being made, turn and zoom mean its frame: as they were.)
        if (cover != null && id is "turnReset" or "zoomReset") { Run(id); return; }
        ForgetUndos();
        switch (id) {
            case "speedReset":
                if (!Motion) break;
                if (speedUndo is { } speedWas) { speedUndo = null; SetSpeed(speedWas.Before); break; }
                double fast = speed;
                SetSpeed(1);
                if (fast != speed) speedUndo = (fast, speed);
                break;
            case "volumeReset":
                double previous = volume;
                SetVolume(volume == 100 ? savedVolume : 100);
                savedVolume = previous;
                break;
            case "audioReset":
                double oldAudio = audioDelay;
                ShiftSound(oldAudio == 0 ? savedAudio : 0);
                savedAudio = oldAudio;
                break;
            case "subReset":
                double oldSubtitle = subtitleDelay;
                ShiftSubtitles(oldSubtitle == 0 ? savedSubtitle : 0);
                savedSubtitle = oldSubtitle;
                break;
            case "turnReset":
                zoomUndo = null;
                if (turnUndo is { } turnWas) {
                    turnUndo = null;
                    PutPose(turnWas.Before);
                    Note(turn == 0 ? ViewerTexts.RotationNormal.Now : ViewerTexts.RotationNote.Format(turn > 180 ? turn - 360 : turn));
                    break;
                }
                var turned = pose;
                ResetTurn();
                if (turned != pose) turnUndo = (turned, pose);
                break;
            case "zoomReset":
                turnUndo = null;
                if (zoomUndo is { } zoomWas) {
                    zoomUndo = null;
                    PutPose(zoomWas.Before);
                    Note(Math.Abs(pose.Zoom - 1) < 0.0001 ? ViewerTexts.ZoomNormal.Now : ViewerTexts.ZoomNote.Format(pose.Zoom));
                    break;
                }
                var zoomed = pose;
                SetZoom(1);
                if (zoomed != pose) zoomUndo = (zoomed, pose);
                break;
            case "subSizeReset":
                if (subSizeUndo is { } sizeWas) { subSizeUndo = null; PutSubtitleSize(sizeWas.Before); break; }
                int size = subtitleSizeNow;
                ChangeSubtitleSize(0);
                if (size != subtitleSizeNow) subSizeUndo = (size, subtitleSizeNow);
                break;
        }
        Publish();
    });

    /// <summary>A number typed into the right-click menu (any thread): <paramref name="what"/> is one of <see cref="ControlsList.Numbers"/>
    /// (brightness and the clear voice strength have their own: <see cref="SetAdjust"/>, <see cref="SetClearVoice"/>).
    /// Out of range values are brought into range; what cannot apply now (no video, no sound) does nothing.</summary>
    public void SetNumber(string what, double value) => session.Post(() => {
        if (!double.IsFinite(value)) return;
        switch (what) {
            case "speed": if (Motion) SetSpeed(Math.Round(value, 2)); break;
            case "volume": if (Motion && hasSound) SetVolume(Math.Round(value)); break;
            case "audio": if (Motion) ApplyAudioDelay(Math.Clamp(value, -30, 30), offerPanel: false); break;
            case "subDelay":
                if (!Motion) break;
                subtitleDelay = Math.Round(Math.Clamp(value, -600, 600), 2);
                session.Set("sub-delay", subtitleDelay);
                Note(subtitleDelay == 0 ? ViewerTexts.SubtitleNormal.Now : ViewerTexts.SubtitleShift.Format(subtitleDelay));
                Publish();
                break;
            case "subSize": PutSubtitleSize(Math.Clamp((int)Math.Round(value), 50, 300)); break;
            case "turn":
                LeaveAreaView();
                if (!turning) StartTurning();
                turnQuietAt = Now + 500;
                SetTurn((((int)Math.Round(value) % 360) + 360) % 360);
                break;
            case "zoom": if (value > 0) SetZoom(value); break;
        }
    });

    /// <summary>The turn, zoom and place now (read by the controls window to offer [Undo]).</summary>
    public ViewPose PoseNow => lastPose;

    void SetZoom(double value) {
        if (uprightAspect <= 0) return;
        LeaveAreaView();
        fitCrop = null;
        fitCropPose = null;
        pose = View.Zoomed(value);
        ApplyPose();
        Note(Math.Abs(pose.Zoom - 1) < 0.0001 ? ViewerTexts.ZoomNormal.Now : ViewerTexts.ZoomNote.Format(pose.Zoom));
        Publish();
    }

    // Ctrl + number pad 4 6 8 2 move the picture by a tenth of the view; 5 puts it back in the middle.
    void PanBy(int x, int y) {
        LeaveAreaView();
        fitCrop = null;
        fitCropPose = null;
        pose = x == 0 && y == 0 ? pose with { PanX = 0, PanY = 0 } : View.Moved(x * Room.Width / 10, y * Room.Height / 10);
        ApplyPose();
    }

    // ----- the part marked for a GIF -----

    double PartGap => Math.Max(50, host.Settings().Get(AppSettings.SceneStep));
    double Here => Math.Clamp(positionMs, 0, Math.Max(0, durationMs));

    void CyclePart() { if (PartOnOriginal()) PartDone(part.Cycle(Here, PartGap), Here, pointed: false); }
    void PointPart(double at) { if (PartOnOriginal()) PartDone(part.Point(at, PartGap), at, pointed: true); }

    // A part is set on the original only: while a file made from it (or a thumbnail) is shown in its place, the times on
    // the bar are that file's, and a part cut from the original with them would be another part.
    bool PartOnOriginal() {
        if (coverShown == null) return true;
        Note(CutTexts.PartOnOriginal.Now);
        return false;
    }

    void PartDone(PartMarks.Outcome outcome, double at, bool pointed) {
        switch (outcome) {
            case PartMarks.Outcome.Started:
                ApplyPartLoop(false);
                Note(pointed ? ViewerTexts.PartPointed.Format(TimeText.Stamp(at))
                    : KeyNow("partCycle") is { Length: > 0 } cycleKey ? ViewerTexts.PartStarted.Format(TimeText.Stamp(at), cycleKey) : ViewerTexts.PartStartedNoKey.Format(TimeText.Stamp(at)));
                break;
            case PartMarks.Outcome.Completed:
                // It plays from the start of the part and keeps repeating it.
                ApplyPartLoop(true);
                Note(ViewerTexts.PartRepeats.Format(TimeText.Stamp(part.Start!.Value), TimeText.Stamp(part.End!.Value)));
                break;
            case PartMarks.Outcome.Cleared: ApplyPartLoop(false); Note(ViewerTexts.PartCleared.Now); break;
            case PartMarks.Outcome.TooClose: Note(ViewerTexts.PartTooClose.Now); break;
        }
        dirty = true;
        Publish();
    }

    // The end was marked where the video stands still, and that completed the part: when it plays on it begins at the part's start.
    bool partFromStartOnPlay;

    void MarkPart(bool start) {
        if (!PartOnOriginal()) return;
        var outcome = part.Mark(start, Here, PartGap);
        // The end marked where the video is now: the player repeats a part only from inside it, and "now" is already at
        // its end or past it. So it goes to the part's start, as after the ' key (the old app's MarkPart: "the mark is at
        // one of its ends, so playing on stays in it"). Standing still, it stays on the picture that was marked and goes
        // there when it plays on.
        bool ended = !start && outcome == PartMarks.Outcome.Completed && part.Repeat;
        ApplyPartLoop(ended && !paused);
        partFromStartOnPlay = ended && paused;
        if (outcome == PartMarks.Outcome.Completed)
            Note(ViewerTexts.PartRange.Format(TimeText.Stamp(part.Start!.Value), TimeText.Stamp(part.End!.Value), (part.End.Value - part.Start.Value) / 1000));
        else Note((start ? ViewerTexts.PartStartSet : ViewerTexts.PartEndSet).Format(TimeText.Stamp(Here)));
        dirty = true;
        Publish();
    }

    void ClearPart() {
        bool had = part.Any;
        part.Clear();
        ApplyPartLoop(false);
        Note(had ? ViewerTexts.PartCleared.Now : PartNoneWords());
        dirty = true;
        Publish();
    }

    /// <summary>The part of this file was made into a moving picture: its mark goes, and nothing is said about it.</summary>
    public void DropPart(string path) => session.Post(() => {
        if (movingLive != null) movingLive.PartDropped = true;
        if (!part.Any || index >= items.Count || !PathText.Same(items[index].Path, path)) return;
        part.Clear();
        ApplyPartLoop(false);
        dirty = true;
        Publish();
    });

    void TogglePartRepeat() {
        if (!part.Whole) { Note(PartNoneWords()); return; }
        part.Repeat = !part.Repeat;
        ApplyPartLoop(part.Repeat);
        Note(part.Repeat ? ViewerTexts.PartRepeatOn.Now : ViewerTexts.PartRepeatOff.Now);
        Publish();
    }

    // The player repeats the part by itself, exactly, with nobody watching the clock.
    void ApplyPartLoop(bool jump) {
        partFromStartOnPlay = false;
        if (part.Whole && part.Repeat) {
            session.Set("ab-loop-a", (part.Start!.Value / 1000).ToString("0.######", Inv));
            session.Set("ab-loop-b", (part.End!.Value / 1000).ToString("0.######", Inv));
            if (jump) SeekTo(part.Start.Value);
        } else {
            session.Set("ab-loop-a", "no");
            session.Set("ab-loop-b", "no");
        }
        // (A part that repeats goes on repeating whatever comes at the end.)
        ApplyEndWay();
    }

    // ----- the "where to cut" box -----

    void AreaEditing(bool on) {
        if (on) {
            SpotMode(false);
            if (enlargedArea != null) ToggleAreaView();
            // Every new box begins in the shape of one cell ([Free] was for the box before).
            if (area.Area == null) { chosenShape = 0; area.SetLocked(true, AreaViewNow); }
            area.StartEditing();
            // (What the mouse does while a box is drawn: the old app said it at the bottom of the box's own panel, which is
            // not there any more; here it is said as drawing begins.)
            Note(thumbnailBox
                ? L.P("마우스로 썸네일 영역을 그린 뒤 [⋯]에서 저장하세요.", "Drag to frame your thumbnail, then open [⋯] to save it.")
                : ViewerTexts.AreaHint.Now);
        } else area.StopEditing(AreaViewNow);
        dirty = true;
        Publish();
    }

    void DeleteDrawnArea() {
        if (area.Area == null) return;
        if (enlargedArea != null) ToggleAreaView();
        if (index < items.Count) CropSaved?.Invoke(items[index].Path, null);
        deletedArea = area.Area;
        area.Clear();
        Note(ViewerTexts.AreaCleared.Now);
        Publish();
    }

    // "View the cut area large": the box fills the room, turned the way it was drawn, and everything else is black.
    void ToggleAreaView() {
        if (enlargedArea != null) {
            enlargedArea = null;
            area.SetEnlarged(false, AreaViewNow);
            pose = poseBeforeEnlarge;
            turn = (((int)Math.Round(pose.Rotation) % 360) + 360) % 360;
            ApplyPose();
            Publish();
            return;
        }
        var box = area.Area;
        if (box == null || uprightAspect <= 0) return;
        poseBeforeEnlarge = pose;
        area.SetEnlarged(true, AreaViewNow);
        enlargedArea = box;
        turn = (((int)Math.Round(box.Turn) % 360) + 360) % 360;
        ApplyPose();
        Publish();
    }

    void LeaveAreaView() {
        if (enlargedArea == null) return;
        enlargedArea = null;
        area.SetEnlarged(false, AreaViewNow);
    }

    double chosenShape;   // the shape chosen on the row before a box was drawn; 0: one cell

    /// <summary>For the checks: the bar is held up.</summary>
    public void HoldBarForChecks(bool on) => session.Post(() => { barHeld = on; dirty = true; });

    // [1] [2] [3]: the grid's cells. A box that is there takes the shape around its middle; else the next one does.
    void ChooseCells(int cells) {
        double shape = CoverShapes.Cells(host.Settings().CellShape, cells);
        chosenShape = shape;
        area.SetLocked(true, AreaViewNow);
        if (area.Area != null) area.SetShape(shape, AreaViewNow);
        dirty = true;
        Publish();
    }

    void FreeShape() {
        area.SetLocked(false, AreaViewNow);
        dirty = true;
        Publish();
    }

    IReadOnlyList<AreaButton> AreaRow(bool narrow = false) {
        // A photo shown as itself: its box's shape and size in one button that opens a small window, then [Keep only this box
        // as a new file] and [Crop the original to this box] for the kinds that can be cut, pale while the box is the whole
        // photo. Narrow, the buttons say it shorter (their tips say it all).
        if (!thumbnailBox && (PhotoOnScreen || VideoOnScreen)) {
            bool pale = area.Area == null || BoxIsWholePhoto;
            var buttons = new List<AreaButton> {
                new(OsdHit.AreaSize, SizeLabel(narrow), false),
                new(OsdHit.TrimBlack, narrow ? "▣" : L.P("검은 띠 맞추기", "Trim black bars"), false),
                new(OsdHit.LocalCrop, narrow ? "◉" : L.P("앱에서만", "In app only"), false, pale),
            };
            if (VideoOnScreen || PhotoCut.KindOf(items[index].Path) != PhotoCut.Kind.None) {
                buttons.Add(new(OsdHit.AreaNew, narrow ? "＋" : PhotoCutTexts.NewFile.Now, false, pale));
                buttons.Add(new(OsdHit.AreaCut, narrow ? "✂" : PhotoCutTexts.Button.Now, false, pale));
            }
            buttons.Add(new(OsdHit.AreaDone, narrow ? "✓" : ViewerTexts.AreaDone.Now, false));
            buttons.Add(new(OsdHit.AreaMore, "⋯", false));
            return buttons;
        }
        var s = host.Settings();
        double cell = s.CellShape;
        bool Is(int cells) => area.Locked && Math.Abs(area.Shape / CoverShapes.Cells(cell, cells) - 1) < 0.005;
        var row = new List<AreaButton> { new(OsdHit.AreaOne, "1", Is(1)) };
        if (s.Get(AppSettings.WideTiles)) { row.Add(new(OsdHit.AreaTwo, "2", Is(2))); row.Add(new(OsdHit.AreaThree, "3", Is(3))); }
        string free = ViewerTexts.AreaFree.Now;
        if (!area.Locked && area.Area is { } box && uprightAspect > 0) free += " " + CoverShapes.Name(box.Aspect(uprightAspect));
        row.Add(new(OsdHit.AreaFree, free, !area.Locked));
        // A video's box goes into a new file from there, the original staying as it is: before [Done drawing], so that the
        // two don't sit where the thumbnail maker's buttons are.
        if (CanCutBox) row.Add(new(OsdHit.AreaNew, EditTexts.Box.Now, false));
        row.Add(new(OsdHit.AreaDone, ViewerTexts.AreaDone.Now, false));
        row.Add(new(OsdHit.AreaMore, "⋯", false));
        return row;
    }

    public void AreaShape(double aspect) => session.Post(() => { area.SetShape(aspect, AreaViewNow); dirty = true; Publish(); });

    // ----- a photo's box: whole at first, its shape and its size in pixels -----

    // A photo shown as itself (not a thumbnail of it, not one being made).
    bool PhotoOnScreen => cover == null && coverShown == null && index < items.Count && items[index].Kind == MediaKind.Photo;

    // The box is all of the photo, standing straight: nothing would be cut away.
    bool BoxIsWholePhoto => area.Area is { } b && Math.Abs(b.Turn) <= 0.01
        && b.Fraction.Left <= 0.0005 && b.Fraction.Top <= 0.0005 && b.Fraction.Right >= 0.9995 && b.Fraction.Bottom >= 0.9995;

    // The box's size in the photo's own pixels.
    (int Width, int Height) BoxPixels(DrawnArea box) => ((int)Math.Round(box.Fraction.Width * pixelWidth), (int)Math.Round(box.Fraction.Height * pixelHeight));

    // [자유 · 4032×3024]: the shape kept (or none), and the box's size.
    string SizeLabel(bool narrow) {
        string shape = !area.Locked || area.Shape <= 0 ? ViewerTexts.AreaFree.Now
            : uprightAspect > 0 && Math.Abs(area.Shape / uprightAspect - 1) < 0.005 ? PhotoCutTexts.SizeOriginal.Now : CoverShapes.Name(area.Shape);
        if (narrow || area.Area is not { } box || pixelWidth <= 0 || pixelHeight <= 0) return shape;
        var (w, h) = BoxPixels(box);
        return shape + " · " + w.ToString(L.Culture) + "×" + h.ToString(L.Culture);
    }

    // With [Crop to a box] on a photo with no box yet, the box is all of it to begin with: its corners and sides are pulled in from there.
    void WholeBox() {
        if (area.Area != null || !area.Available) return;
        area.SetLocked(false, AreaViewNow);
        area.Restore(new DrawnArea(new RectD(0, 0, 1, 1), 0));
    }

    /// <summary>The box keeps this shape (width over height in pixels) from now; 0: any shape (any thread).</summary>
    public void AreaRatio(double aspect) => session.Post(() => {
        if (!area.Available) return;
        if (!(aspect > 0) || double.IsInfinity(aspect)) area.SetLocked(false, AreaViewNow);
        else {
            chosenShape = aspect;
            area.SetLocked(true, AreaViewNow);
            area.SetShape(aspect, AreaViewNow);
        }
        dirty = true;
        Publish();
    });

    /// <summary>
    /// The box gets this size in the photo's own pixels, around its middle (any thread). Null: that side as it is. With a shape kept,
    /// the side typed last (<paramref name="changed"/>: 'w' or 'h') decides the other. Never more than the photo.
    /// </summary>
    public void AreaPixels(double? wide, double? tall, char changed) => session.Post(() => {
        if (!area.Available || pixelWidth <= 0 || pixelHeight <= 0 || wide == null && tall == null) return;
        var now = area.Area?.Fraction ?? new RectD(0, 0, 1, 1);
        double w = (wide ?? now.Width * pixelWidth) / pixelWidth * 100, h = (tall ?? now.Height * pixelHeight) / pixelHeight * 100;
        if (area.Locked && area.Shape > 0 && uprightAspect > 0) {
            double want = area.Shape / uprightAspect;   // width over height in parts of the photo
            if (changed == 'h') w = h * want; else h = w / want;
        }
        double over = Math.Max(w / 100, h / 100);
        if (over > 1) { w /= over; h /= over; }
        double middleX = (now.X + now.Width / 2) * 100, middleY = (now.Y + now.Height / 2) * 100;
        area.Place(middleX - w / 2, middleY - h / 2, w, h, AreaViewNow);
        dirty = true;
        Publish();
    });

    // ----- subtitles -----

    SubtitleFile? subtitle;
    long subtitleTrack = -1;
    // The video's own subtitle shown (mpv's number for it, 0: none) and its kind.
    long ownSubtitleShown;
    string ownSubtitleCodec = "";

    /// <summary>The subtitles on screen, to be drawn into a new video made from here when the settings say so (null: none, or not
    /// asked for). A subtitle file beside the video goes as the player has it, with its lines as they are now.</summary>
    SubtitleBurn? BurnNow() {
        if (!host.Settings().Get(AppSettings.NewSubtitlesBurn) || !subtitlesVisible || coverShown != null) return null;
        var burn = new SubtitleBurn { DelaySeconds = subtitleDelay, ScalePercent = subtitleSizeNow };
        if (subtitle is { } file) {
            var (text, extension) = file.ForPlayer();
            string ending = extension.ToLowerInvariant();
            return text.Trim().Length == 0 ? null : burn with { Text = text, Ending = ending, Styled = ending is ".ass" or ".ssa" };
        }
        if (!hasOwnSubtitle || ownSubtitleShown <= 0 || BurnRules.Pictured(ownSubtitleCodec)) return null;
        return burn with { Stream = (int)ownSubtitleShown - 1, Styled = ownSubtitleCodec is "ass" or "ssa" };
    }

    static string BurnWords(SubtitleBurn? burn) => burn != null ? CutTexts.BurnSlower.Now : "";
    int subtitleVersion, subtitleCopy, subtitlePosition = 100;
    bool subtitlesVisible = true;
    double subtitleDelay, audioDelay;
    bool audioSyncSays;

    int subtitleAsk, subtitleEdits;
    volatile SubtitleFile? subtitleDraft;
    public void HoldSubtitleDraft(SubtitleFile? file) => subtitleDraft = file;
    bool EditingLine => subtitle != null && ReferenceEquals(subtitle, subtitleDraft);

    public void ApplySubtitleLine(SubtitleFile file, SubtitleCue cue, string text, Action<bool> answer) => session.Post(() => {
        if (!ReferenceEquals(file, subtitle) || !file.Cues.Contains(cue)) { answer(false); return; }
        file.SetText(cue, text);
        subtitleEdits++;
        subtitleDraft = null;
        ShowSubtitle();
        Publish();
        answer(true);
    });
    // The subtitle a folder's new list was last seen to have for the video that is on (FolderListed), so that a file that can't
    // be read is not tried at every change of the folder.
    string? subtitleListed;

    // One generation follows its own previews and saves, even if the UI still has the previous snapshot.
    public sealed class SubtitleDisplay(string video, string? previous, long visibility) {
        internal readonly string Video = video;
        internal readonly string? Previous = previous;
        internal readonly long Visibility = visibility;
        internal SubtitleFile? Last;
    }

    long visibilityChanges;
    public SubtitleDisplay BeginSubtitleDisplay(string video, string? previous) => new(video, previous, Interlocked.Read(ref visibilityChanges));

    bool Accept(SubtitleDisplay display) => Motion && !EditingLine && PathText.Same(madeShown?.Path ?? items[index].Path, display.Video)
        && (subtitle == null || !subtitle.Dirty && (subtitle == display.Last ||
            display.Last == null && display.Previous != null && PathText.Same(subtitle.Path, display.Previous)));

    void Display(SubtitleFile file, SubtitleDisplay? display) {
        if (display != null) {
            if (display.Last == null && display.Visibility == visibilityChanges && !subtitlesVisible) {
                subtitlesVisible = true;
                session.Set("sub-visibility", true);
            }
            display.Last = file;
        }
        subtitle = file;
        ShowSubtitle(display != null);
        Publish();
    }

    void LoadSubtitle(string? chosen = null, SubtitleDisplay? display = null) {
        var item = items[index];
        long mine = serial;
        // Of two files asked for one after the other, the one asked for last is shown, whichever is read first.
        int ask = ++subtitleAsk;
        string? found = chosen ?? host.FindSubtitle(item.Path);
        string video = item.Path;
        int edits = subtitleEdits;
        // Reading the file is the disk's business: on that drive's own worker, never here. With none in the folder's list in
        // memory (not read yet, as for a video opened straight from Windows, or read before the subtitle came), the disk is
        // asked there first, as the old app always did.
        host.OnDisk(found ?? video, () => {
            string? path = found ?? host.FindSubtitleOnDisk(video);
            if (path == null) return;
            SubtitleFile? file = null;
            try {
                var about = new FileInfo(path);
                if (about.Exists && about.Length <= 64L * 1024 * 1024) file = SubtitleFile.Parse(path, File.ReadAllBytes(path), about.LastWriteTimeUtc.Ticks);
            } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException) { }
            session.Post(() => {
                if (mine != serial || ask != subtitleAsk || EditingLine || display != null && !Accept(display)) return;
                if (file == null) { Note(ViewerTexts.SubtitleFailed.Now); return; }
                void Show() {
                    if (chosen != null) host.SubtitleOpened?.Invoke(video, path);
                    Display(file, display);
                }
                // (The one on was changed while the other was being read: that has not been asked about yet.)
                if (chosen != null && edits != subtitleEdits && AskAboutSubtitle(Show, keeps: true)) return;
                Show();
            });
        });
    }

    /// <summary>Shows this subtitle file with the video that is on (the explorer's [Open subtitle file]). Changes of
    /// the one that is on are asked about first; dropped, they go only once the other file has been read.</summary>
    public void OpenSubtitle(string file) => session.Post(() => {
        if (!Motion) return;
        void Go() => LoadSubtitle(file);
        if (!AskAboutSubtitle(Go, keeps: true)) Go();
    });

    public void OpenGeneratedSubtitle(SubtitleDisplay display, string path) => session.Post(() => {
        if (Accept(display)) LoadSubtitle(path, display);
    });

    public void PreviewSubtitle(SubtitleDisplay display, SubtitleFile file) => session.Post(() => {
        if (!Accept(display)) return;
        subtitleAsk++;
        Display(file, display);
    });

    public void PreviewSubtitle(string video, SubtitleFile file, string? previous) => session.Post(() => {
        if (EditingLine || !Motion || !PathText.Same(madeShown?.Path ?? items[index].Path, video) ||
            subtitle is { } shown && (shown.Dirty || previous == null || !PathText.Same(shown.Path, previous))) return;
        subtitleAsk++;
        subtitle = file;
        ShowSubtitle();
        Publish();
    });

    /// <summary>Shows a text track without creating its proposed sidecar until an explicit save.</summary>
    public void ShowExtractedSubtitle(string video, SubtitleFile file, SubtitleFile? previous) => session.Post(() => {
        if (EditingLine || !Motion || !file.Extracted || !ReferenceEquals(previous, subtitle) || subtitle is { Dirty: true } ||
            !PathText.Same(items[index].Path, video)) return;
        subtitleAsk++;
        subtitle = file;
        ShowSubtitle();
        Publish();
    });

    /// <summary>These folders' lists are new or different (any thread). The video that is on, if it is in one of them and
    /// shows no subtitle, looks in its list once more: its folder was read after it was opened, or the subtitle came there
    /// since.</summary>
    public void FolderListed(IReadOnlyList<string> folders) => session.Post(() => {
        if (!loaded || subtitle != null || coverShown != null || items.Count <= index || items[index].Kind != MediaKind.Video) return;
        string video = items[index].Path;
        if (PathText.Parent(video) is not { } folder || !folders.Any(f => PathText.Same(f, folder))) return;
        if (host.FindSubtitle(video) is not { } found || subtitleListed != null && PathText.Same(found, subtitleListed)) return;
        subtitleListed = found;
        LoadSubtitle();
    });

    // The player is given a copy with the lines and times as they are now (nothing is saved to the file by this).
    long? loadingSubtitle;
    bool subtitlePending;
    bool pendingGenerated;
    void ShowSubtitle(bool generated = false) {
        var file = subtitle;
        if (file == null) return;
        long mine = serial;
        if (loadingSubtitle == mine) { subtitlePending = true; pendingGenerated = generated; return; }
        subtitlePending = false;
        string temp;
        try {
            var (text, extension) = file.ForPlayer();
            string folder = Path.Combine(host.WorkFolder, "subtitles");
            Directory.CreateDirectory(folder);
            temp = Path.Combine(folder, "sub-" + Environment.ProcessId.ToString(Inv) + "-" + Environment.CurrentManagedThreadId.ToString(Inv) + "-" + (++subtitleCopy).ToString(Inv) + extension);
            File.WriteAllText(temp, text, new UTF8Encoding(false));
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { Note(ViewerTexts.SubtitleFailed.Now); return; }
        long visibility = visibilityChanges;
        long previous = subtitleTrack;
        loadingSubtitle = mine;
        void Loaded() {
            loadingSubtitle = null;
            if (subtitlePending) ShowSubtitle(pendingGenerated);
        }
        session.Command((error, _) => {
            // mpv has read the whole file by now.
            try { File.Delete(temp); } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { }
            if (mine != serial) return;
            if (error < 0) { Note(ViewerTexts.SubtitleFailed.Now); Loaded(); return; }
            if (previous < 0 && !generated && !subtitlePending && visibility == visibilityChanges) { subtitlesVisible = true; session.Set("sub-visibility", true); }
            session.Get("sid", value => {
                if (mine != serial) return;
                if (value is long id) {
                    subtitleTrack = id;
                    if (previous >= 0 && previous != id) session.Command("sub-remove", previous.ToString(Inv));
                }
                Loaded();
            });
            PlaceSubtitles();
        }, "sub-add", temp, "select");
        subtitleVersion++;
    }

    void SetSubtitlesVisible(bool on) {
        Interlocked.Increment(ref visibilityChanges);
        subtitlesVisible = on;
        session.Set("sub-visibility", on);
        Publish();
    }

    void ChangeSubtitleSize(int direction) {
        // (What was set here last: the setting itself follows a moment later, and two quick presses are two steps.)
        int now = subtitleSizeNow;
        PutSubtitleSize(direction == 0 ? 100 : Math.Clamp((int)Math.Round(now / 10.0) * 10 + direction * 10, 50, 300));
    }

    // The sizes chosen here that the window has not handed back as the setting yet (it keeps them as the setting, and the
    // setting comes back to every large view, this one too).
    readonly Queue<int> subtitleSizesSent = new();

    void PutSubtitleSize(int to) {
        if (to != subtitleSizeNow) subtitleSizesSent.Enqueue(to);
        subtitleSizeNow = to;
        session.Set("sub-scale", to / 100.0);
        SubtitleSizeChosen?.Invoke(to);
        Note(ViewerTexts.SubtitleSizeNote.Format(to));
        Publish();
    }

    /// <summary>The person chose a subtitle size here: the window keeps it as the setting (raised on the worker).</summary>
    public event Action<int>? SubtitleSizeChosen;

    /// <summary>The setting is this now: changed elsewhere (the settings window, another large view), or what was chosen
    /// here coming back. What was chosen here is not put on again: after two quick presses the first one coming back would
    /// undo the second for a moment, and [Reset]'s way back would be forgotten.</summary>
    public void SubtitleSize(int percent) => session.Post(() => {
        if (subtitleSizesSent.Count > 0 && subtitleSizesSent.Peek() == percent) {
            subtitleSizesSent.Dequeue();
            // (Others still on their way: the last of them is what counts. None: it is the size here already, unless the
            // setting was changed elsewhere in between.)
            if (subtitleSizesSent.Count > 0 || subtitleSizeNow == percent) return;
        }
        subtitleSizeNow = percent;
        session.Set("sub-scale", percent / 100.0);
        Publish();
    });

    void ShiftSubtitles(double seconds) {
        subtitleDelay = seconds == 0 ? 0 : Math.Round(subtitleDelay + seconds, 2);
        session.Set("sub-delay", subtitleDelay);
        Note(subtitleDelay == 0 ? ViewerTexts.SubtitleNormal.Now : ViewerTexts.SubtitleShift.Format(subtitleDelay));
        Publish();
    }

    void ShiftSound(double seconds) {
        double next = seconds == 0 ? 0 : Math.Round(audioDelay + seconds, 3);
        ApplyAudioDelay(next, offerPanel: true);
    }

    /// <summary>Sets the audio sync delay directly (from the audio sync mini panel).</summary>
    public void SetAudioDelay(double seconds, bool quiet = false) => session.Post(() => {
        if (!Motion || !double.IsFinite(seconds)) return;
        ApplyAudioDelay(seconds, offerPanel: false, quiet: quiet);
    });

    void ApplyAudioDelay(double seconds, bool offerPanel, bool quiet = false) {
        audioDelay = Math.Abs(seconds) < 0.0005 ? 0 : Math.Round(seconds, 3);
        audioSyncSays = false;
        session.Set("audio-delay", audioDelay);
        if (index >= 0 && index < items.Count && coverShown == null) {
            string path = madeShown?.Path ?? items[index].Path;
            if (path.Length > 0 && FileKinds.IsVideo(path)) host.SaveAudioSync(path, audioDelay);
        }
        if (!quiet) {
            string words = audioDelay == 0 ? ViewerTexts.SoundNormal.Now : ViewerTexts.SoundShift.Format(audioDelay);
            if (offerPanel) ActionLine(words, ViewerTexts.SoundSyncOpen.Now, () => Asked?.Invoke(new ViewerRequest(ViewerAsk.ShowAudioSync)));
            else Note(words);
        }
        dirty = true;
        Publish();
    }

    // While the bar shows, the subtitles sit just above it (the numbers were measured on the bundled mpv by the old app).
    void PlaceSubtitles() {
        if (subtitle == null && !hasOwnSubtitle) return;
        const double gap = 8, plainBottom = 0.948, plainStep = 0.00954, assStep = 0.0097;
        double position = 100;
        if (barVisible && size.Height > 0) {
            double limit = size.Height - OsdRenderer.BarHeightFor(scale) - gap * scale;
            bool ass = subtitle?.Kind == SubtitleKind.Ass;
            double bottom = ass ? Room.Height : size.Height * plainBottom;
            if (bottom > limit) position = 100 - (bottom - limit) / (size.Height * (ass ? assStep : plainStep));
        }
        int to = (int)Math.Clamp(Math.Floor(position), 0, 100);
        if (to == subtitlePosition) return;
        subtitlePosition = to;
        session.Set("sub-pos", (double)to);
    }

    /// <summary>Changes the subtitle that is on (the explorer); then the player gets the new copy.</summary>
    public void EditSubtitle(Action<SubtitleFile, double> change) => session.Post(() => {
        if (subtitle == null) return;
        subtitleEdits++;
        try { change(subtitle, positionMs); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        ShowSubtitle();
        Publish();
    });

    /// <summary>
    /// Writes the changed subtitle over its file, on that drive's worker: the very first version is kept in
    /// GanJik's own folder, and the file is replaced only once the whole new one has been written. The answer
    /// (null: saved; else what went wrong, "early" for lines pushed to before the video starts) comes on a worker.
    /// </summary>
    public void SaveSubtitle(bool evenIfChanged, bool evenEarly, SubtitleFile? only, Action<string?> answer) => session.Post(() => {
        var file = subtitle;
        // (An answer meant for one file, such as "write over it", is never used on another one opened meanwhile.)
        if (only != null && !ReferenceEquals(file, only)) { answer("gone"); return; }
        if (file == null) { answer(null); return; }
        if (!evenEarly && file.LinesBeforeZero > 0) { answer("early"); return; }
        long mine = serial;
        int edits = subtitleEdits;
        byte[] bytes;
        try { bytes = file.Bytes(); } catch (EncoderFallbackException) { answer("characters"); return; }
        host.OnDisk(file.Path, () => {
            string? problem = null;
            SubtitleFile? fresh = null;
            try {
                var about = new FileInfo(file.Path);
                if (file.Extracted && about.Exists) problem = "taken";
                else if (!file.Extracted && !evenIfChanged && (!about.Exists || about.LastWriteTimeUtc.Ticks != file.StampTime || about.Length != file.StampLength)) problem = "changed";
                else {
                    if (about.Exists) {
                        string backups = Path.Combine(host.WorkFolder, "subtitle-first-versions");
                        Directory.CreateDirectory(backups);
                        string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file.Path).ToUpperInvariant())), 0, 8);
                        string name = Path.GetFileName(file.Path);
                        if (name.Length > 120) name = name[^120..];
                        string backup = Path.Combine(backups, id + "-" + name);
                        if (!File.Exists(backup)) File.Copy(file.Path, backup);
                    }
                    string temp = file.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try {
                        File.WriteAllBytes(temp, bytes);
                        if (about.Exists) File.Replace(temp, file.Path, null); else File.Move(temp, file.Path);
                    } finally { try { File.Delete(temp); } catch (Exception) { } }
                    var now = new FileInfo(file.Path);
                    fresh = SubtitleFile.Parse(file.Path, File.ReadAllBytes(file.Path), now.LastWriteTimeUtc.Ticks);
                    if (fresh != null && fresh.Groups.Contains(file.ActiveGroup)) fresh.ActiveGroup = file.ActiveGroup;
                }
            } catch (Exception failed) when (failed is IOException or UnauthorizedAccessException) { problem = failed.Message; }
            session.Post(() => {
                if (mine == serial && fresh != null && ReferenceEquals(subtitle, file)) {
                    if (edits == subtitleEdits && !EditingLine) { subtitle = fresh; ShowSubtitle(); }
                    // Changed again while the file was being written: what is in memory stays (it holds the newer
                    // changes, still not saved) and now knows the file as it was just written, so the next save
                    // is not taken for a change from outside.
                    else { file.StampTime = fresh.StampTime; file.StampLength = fresh.StampLength; file.Extracted = false; }
                    Publish();
                }
                answer(problem);
            });
        });
    });

    // ----- leaving a subtitle with changes that are not saved -----

    Action? pendingLeave;
    // What is about to happen may still come to nothing (the original may not go to the Recycle Bin): changes that are
    // to be dropped stay until it has happened.
    bool pendingKeeps;
    // How much had been changed when the person said to drop it; changes made after that are not part of the answer.
    int agreedEdits = -1;

    // True when the person has to be asked first: the window asks, and the answer comes back through AnswerLeave.
    bool AskBeforeLeaving(Action leave) {
        if (cover != null) {
            if (CoverUnsaved) {
                pendingLeave = leave;
                Asked?.Invoke(new ViewerRequest(ViewerAsk.ConfirmCover));
                return true;
            }
            FinishCover(true);
        }
        return AskAboutSubtitle(leave, keeps: false);
    }

    bool AskAboutSubtitle(Action leave, bool keeps) {
        if (EditingLine) {
            Note(L.P("자막 탐색기에서 수정 중인 줄을 먼저 적용하거나 취소하세요.", "Apply or cancel the current line in the subtitle editor first."));
            return true;
        }
        if (subtitle is not { Dirty: true }) return false;
        pendingLeave = leave;
        pendingKeeps = keeps;
        Asked?.Invoke(new ViewerRequest(ViewerAsk.ConfirmSubtitle));
        return true;
    }

    /// <summary>The answer to "there are subtitle changes that are not saved": save and go on, drop them and go
    /// on, or stay. What was about to happen (another file) happens only when the subtitle could be left.</summary>
    public void AnswerLeave(LeaveChoice choice) => session.Post(() => {
        var leave = pendingLeave;
        bool keeps = pendingKeeps;
        pendingLeave = null;
        pendingKeeps = false;
        if (leave == null) return;
        long mine = serial;
        FinishSubtitle(choice, ok => { if (ok && mine == serial) leave(); }, keeps);
    });

    /// <summary>How many lines of the subtitle that is on were pushed to before the video starts (said on the worker).</summary>
    public void CountEarlyLines(Action<int> answer) => session.Post(() => answer(subtitle is { Dirty: true } file ? file.LinesBeforeZero : 0));

    /// <summary>Saves the changed subtitle, or puts it back as it is in its file, before it is left. The answer
    /// (true: it may be left now) comes on the worker.</summary>
    public void LeaveSubtitle(LeaveChoice choice, Action<bool> done) => session.Post(() => FinishSubtitle(choice, done));

    void FinishSubtitle(LeaveChoice choice, Action<bool> done, bool keeps = false) {
        if (choice == LeaveChoice.Stay) { done(false); return; }
        if (subtitle is not { Dirty: true } file) { done(true); return; }
        if (choice == LeaveChoice.Discard) {
            agreedEdits = subtitleEdits;
            if (keeps) { done(true); return; }
            file.Revert();
            ShowSubtitle();
            Publish();
            done(true);
            return;
        }
        // (The lines pushed to before the video starts were asked about by the window, with this answer.)
        SaveSubtitle(false, true, file, problem => {
            // Not saved (the file is read-only, or something else changed it meanwhile): the person stays, and the
            // subtitle explorer's own [Save] says what is wrong and what can be done.
            Note((problem == null ? ViewerTexts.SubtitleSaved : ViewerTexts.SubtitleSaveFailed).Now);
            // (Changed again while it was being written: what is newer is not saved yet, so it is not left.)
            done(problem == null && subtitle is not { Dirty: true });
        });
    }

    // ----- the original goes to the Recycle Bin (Delete) -----

    // The subtitle of the original on its way to the Recycle Bin, with the changes that go with it: kept until the
    // original has really gone, and put back when it comes back to its place.
    (string Video, SubtitleFile File)? setAside;

    // Changes that are not saved are asked about before the original is touched at all.
    void AskToRecycle() {
        void Go() => Asked?.Invoke(new ViewerRequest(ViewerAsk.Recycle));
        if (!AskAboutSubtitle(Go, keeps: true)) Go();
    }

    /// <summary>The original on screen is about to go to the Recycle Bin: the player lets go of it and shows the next file.</summary>
    public void OpenPast(IReadOnlyList<ViewerItem> list, int at) => session.Post(() => {
        setAside = subtitle is { Dirty: true } file && index < items.Count ? (items[index].Path, file) : null;
        items = list;
        Load(Math.Clamp(at, 0, Math.Max(0, list.Count - 1)));
    });

    /// <summary>It could not be sent: it comes back, with its subtitle as it was. What the person began on the file
    /// shown meanwhile is not left for it (the list has the original again, and the view stays).</summary>
    public void ComeBack(IReadOnlyList<ViewerItem> list, int at) => session.Post(() => {
        if (subtitle is { Dirty: true } || cover != null) { RelistNow(list); return; }
        items = list;
        Load(Math.Clamp(at, 0, Math.Max(0, list.Count - 1)));
    });

    /// <summary>It has gone: so have the changes that were to be dropped with it (and only those).</summary>
    public void Recycled(Action done) => session.Post(() => {
        setAside = null;
        if (subtitle is { Dirty: true } file && agreedEdits == subtitleEdits) { file.Revert(); Publish(); }
        done();
    });

    void BringBack(SubtitleFile file) {
        setAside = null;
        subtitleAsk++;
        subtitle = file;
        ShowSubtitle();
    }

    // ----- file information (Tab) -----

    // On for the file after and for every other large view, while the program runs (the old app's static infoOn: "stays on
    // for the next file and the next window, like the playback speed").
    static volatile bool infoOn;
    // What this large view last knew of it.
    bool infoSeen;
    IReadOnlyList<(string Label, string Value)> info = [];
    double infoAt;
    readonly Dictionary<string, object?> infoValues = new();

    void ToggleInfo() {
        infoOn = infoSeen = !infoOn;
        infoAt = 0;
        BuildInfo();
        dirty = true;
        Publish();
    }

    void AskInfo() {
        long mine = serial;
        foreach (string name in new[] { "container-fps", "video-bitrate", "audio-bitrate", "audio-params", "hwdec-current" })
            session.Get(name, value => { if (mine != serial) return; infoValues[name] = value; BuildInfo(); dirty = true; });
    }

    void BuildInfo() {
        if (!infoOn || index >= items.Count) { info = []; return; }
        var item = items[index];
        var lines = new List<(string, string)> { (ViewerTexts.InfoFile.Now, item.Name) };
        string? folder = PathText.Parent(item.Path);
        if (folder != null) lines.Add((ViewerTexts.InfoPlace.Now, folder.Replace("\\", " › ").Replace(": › ", ": › ").TrimEnd(' ', '›')));
        var format = new List<string>();
        string extension = FileKinds.FormatOf(item.Name);
        if (extension.Length > 0) format.Add(extension);
        if (item.Size > 0) format.Add(TimeText.Size(item.Size));
        if (Motion && durationMs > 1) format.Add(TimeText.Length(durationMs));
        if (format.Count > 0) lines.Add((ViewerTexts.InfoFormat.Now, string.Join(" · ", format)));
        static double Number(object? value) => value switch { double d => d, long l => l, _ => -1 };
        if (Motion) {
            var video = new List<string>();
            if (pixelWidth > 0) video.Add(pixelWidth + "×" + pixelHeight);
            double fps = Number(infoValues.GetValueOrDefault("container-fps"));
            if (fps > 0) video.Add(fps.ToString("0.##", Inv) + "fps");
            if (videoCodec.Length > 0) video.Add(CodecNames.Of(videoCodec));
            // (A moving picture handed over picture by picture has no bit rate of its own to speak of.)
            double rate = moving != null ? 0 : Number(infoValues.GetValueOrDefault("video-bitrate"));
            if (rate > 0) video.Add(Math.Round(rate / 1000).ToString("N0", L.Culture) + "kbps");
            if (video.Count > 0) lines.Add((ViewerTexts.InfoVideo.Now, string.Join(" · ", video)));
            if (hasSound) {
                var sound = new List<string>();
                if (audioCodec.Length > 0) sound.Add(CodecNames.Of(audioCodec));
                if (infoValues.GetValueOrDefault("audio-params") is Dictionary<string, object?> audio) {
                    double hertz = Number(audio.GetValueOrDefault("samplerate")), channels = Number(audio.GetValueOrDefault("channel-count"));
                    if (hertz > 0) sound.Add((hertz / 1000).ToString("0.#", Inv) + "kHz");
                    if (channels > 0) sound.Add(ViewerTexts.InfoChannels.Format((int)channels));
                }
                double audioRate = Number(infoValues.GetValueOrDefault("audio-bitrate"));
                if (audioRate > 0) sound.Add(Math.Round(audioRate / 1000).ToString("N0", L.Culture) + "kbps");
                if (sound.Count > 0) lines.Add((ViewerTexts.InfoSound.Now, string.Join(" · ", sound)));
            }
            var play = new List<string>();
            if (infoValues.GetValueOrDefault("hwdec-current") is string hardware) play.Add((hardware is "no" or "" ? ViewerTexts.InfoHardwareOff : ViewerTexts.InfoHardwareOn).Now);
            if (dropsSeen >= 0) play.Add(ViewerTexts.InfoDropped.Format(missedTotal));
            if (hasSound) play.Add(speaker.Length == 0 ? ViewerTexts.InfoDefaultSpeaker.Now : speakers.FirstOrDefault(s => s.Device == speaker).Name ?? speaker);
            if (play.Count > 0) lines.Add((ViewerTexts.InfoPlay.Now, string.Join(" · ", play)));
            // (Drawn lighter because the card is busy, and why it stuttered last: and 7.)
            if (Effective(basePlan).Part < basePlan.Part) lines.Add((ViewerTexts.InfoDrawing.Now, ViewerTexts.InfoDrawingLighter.Format((int)Math.Round(drawPlan.Part * 100))));
            if (FourKWords().ToList() is { Count: > 0 } fourKDoing) lines.Add((ViewerTexts.InfoFourK.Now, string.Join(" · ", fourKDoing)));
            if (StutterWords() is { Length: > 0 } stutter) {
                lines.Add((ViewerTexts.InfoStutter.Now, stutter));
                if (StutterHelp() is { Length: > 0 } help) lines.Add((ViewerTexts.InfoStutterHelp.Now, help));
                // ([Reduce lag] is always in the controls window, whether the small window may come up or not.)
                lines.Add(("", ViewerTexts.LagFixTabHint.Now));
            }
        } else if (pixelWidth > 0) lines.Add((ViewerTexts.InfoSize.Now, pixelWidth + "×" + pixelHeight));
        info = lines;
    }

    const int SecondPlayerRestMs = 10000;

    // ----- a scene of the video itself, with nothing put on it -----

    SceneSource? preview;
    SceneSource Source => preview is { Over: false } ? preview : preview = new SceneSource();

    // The player on screen has its adjustments and its turn inside the picture, so a scene asked of it carries
    // them (measured at step 3). With none on, it is asked directly (exact and at once); otherwise the second
    // player gives the same moment of the file untouched.
    void OwnScene(Action<RawFrame?> done) {
        if (index >= items.Count) { done(null); return; }
        double at = positionMs;
        // (A copy playing in the original's place: the scene is the original's, from the second player.)
        if (copyNow != null) { Source.Exact(playAddress, playOptions, at, done); return; }
        if (shaderList.Length == 0) {
            session.Command((error, result) => done(error < 0 ? null : RawFrame.From(result, at)), "screenshot-raw", "video", "bgra");
            return;
        }
        if (!Motion || !shadersShow) {
            // A photo with adjustments on: the shaders are taken off for the one scene and put back. And so is the
            // shader that only makes a big video smaller before it is drawn: the scene asked for is the stored one,
            // at its own size (one scene drawn without it looks the same on screen).
            string list = shaderList;
            long mine = serial;
            session.Set("glsl-shaders", "");
            session.Command((error, result) => {
                // Put back only onto the photo they were taken off, and only if its look is still that one.
                if (mine == serial && shaderList == list) session.Set("glsl-shaders", list);
                done(error < 0 ? null : RawFrame.From(result, at));
            }, "screenshot-raw", "video", "bgra");
            return;
        }
        Source.Exact(playAddress, playOptions, at, done);
    }

    // ----- save as a new JPG (]) -----

    string workLine = "";
    int saving;

    void SaveJpg() {
        if (index >= items.Count || !loaded || failed) return;
        // (With a made file on in its original's place, the scene saved is that file's.)
        var item = madeShown ?? items[index];
        var settings = host.Settings();
        bool asShown = settings.Get(AppSettings.SaveAsShown);
        bool png = settings.Get(AppSettings.SaveFormat) == AppSettings.SavePng;
        string place = settings.Get(AppSettings.NewFilePlace);
        double at = positionMs, aspect = uprightAspect;
        bool motion = Motion;
        var room = Room;
        var poseNow = pose;
        var look = FullAdjust;
        var spotsNow = Spots;
        int stored = metaRotate;
        saving++;
        workLine = ViewerTexts.Saving.Now;
        dirty = true;
        OwnScene(frame => {
            if (frame == null) { session.Post(() => SaveDone(null, false, item.Path, null)); return; }
            // Putting the look on the scene and writing the file both take a moment: on the drive's worker of where
            // it is going, while the player goes on answering the mouse and the keys.
            string together = host.NewFilesFolder();
            string folder = PathText.Parent(item.Path) ?? together;
            string target = place switch {
                AppSettings.NewFileBeside => folder,
                AppSettings.NewFileTogether => together,
                _ => Path.Combine(folder, L.P("앨범 플레이어 편집", "Album Player edits")),
            };
            host.OnDisk(target, () => {
                string? written = null;
                bool elsewhere = false;
                try {
                    var picture = asShown ? FrameWork.AsShown(frame, room, aspect, poseNow, look, 1, stored, spots: spotsNow) : FrameWork.Upright(frame, aspect, stored);
                    string stem = Path.GetFileNameWithoutExtension(item.Name);
                    if (stem.Length > 120) stem = stem[..120].TrimEnd();
                    if (motion) {
                        var t = TimeSpan.FromMilliseconds(Math.Max(0, at));
                        stem += string.Create(Inv, $"_{(int)t.TotalHours:00}-{t.Minutes:00}-{t.Seconds:00}.{t.Milliseconds:000}");
                    }
                    foreach (string where in host.NewFilePlaces(target)) {
                        try {
                            // (The name is taken before the picture is written: nothing that was there is written over.)
                            string file = Pictures.ReserveName(where, stem, png ? ".png" : ".jpg");
                            try { if (png) FrameWork.SavePng(picture, file); else FrameWork.SaveJpeg(picture, file); }
                            catch { try { File.Delete(file); } catch (Exception gone) when (gone is IOException or UnauthorizedAccessException) { } throw; }
                            written = file;
                            elsewhere = !PathText.Same(where, target);
                            break;
                        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or NotSupportedException) { }
                    }
                } catch (Exception problem) { ErrorLog.Quiet(problem); }
                session.Post(() => SaveDone(written, elsewhere, item.Path, motion ? at : null));
            });
        });
    }

    void SaveDone(string? file, bool elsewhere, string source, double? sceneMs) {
        if (--saving <= 0) saving = 0;
        ShowWork();
        Note(file == null ? ViewerTexts.CouldNotSave.Now : (elsewhere ? ViewerTexts.SavedElsewhere : ViewerTexts.Saved).Format(Path.GetFileName(file)));
        LastSaved = file;
        if (file != null) { SceneSaved?.Invoke(file, source, sceneMs); FileSaved?.Invoke(file, elsewhere); }
        dirty = true;
    }

    /// <summary>A scene was saved as a new JPG (raised on the worker): the file, and whether it went elsewhere than asked.</summary>
    public event Action<string, bool>? FileSaved;
    /// <summary>The same moment, for the records: the new file, the file it was saved from, and the scene's time (null for a photo).</summary>
    public event Action<string, string, double?>? SceneSaved;

    // The line in the bar that says what is being made behind right now (hidden while paused/waiting for video playback).
    void ShowWork() {
        workLine = saving > 0 ? ViewerTexts.Saving.Now
            : covering > 0 ? CoverTexts.Making.Now
            : clipping > 0 && !gifWaiting ? GifLine()
            : cutting > 0 && !cutWaiting ? CutLine()
            : photoCutting ? (photoNewFile ? PhotoCutTexts.NewFileWorking : PhotoCutTexts.Working).Now : "";
        dirty = true;
    }

    // ----- make a cover of the scene on screen (/) -----

    int covering;

    /// <summary>The scene to make a cover from is ready (raised on a worker). The window has the cover made and
    /// answers with <see cref="CoverResult"/>.</summary>
    public event Action<CoverShot>? CoverAsked;

    // Captures the current frame as a thumbnail in the background without pausing playback;
    // each press makes one more. What goes into it is what shows in the window (turned, zoomed, moved, adjusted
    // as it is), or the box drawn on the picture when there is one: that box says where to cut.
    void MakeCover() {
        if (index >= items.Count || !loaded || failed || !firstScene || uprightAspect <= 0 || size.Width <= 0 || coverShown != null) {
            Note(CoverTexts.NothingToCover.Now);
            return;
        }
        var item = items[index];
        bool motion = Motion;
        double at = positionMs, aspect = uprightAspect, length = durationMs;
        int stored = metaRotate;
        var box = area.Available ? enlargedArea ?? area.Area : null;
        var crop = box != null ? box.Crop : View.VisibleCrop();
        double turn = box != null ? box.Turn : pose.Rotation;
        var look = FullAdjust;
        var spotsNow = Spots;
        covering++;
        ShowWork();
        if (!motion) {
            // A photo is read from its file by whoever makes the cover (no bigger than the cover needs).
            Raise(new CoverShot(item.Path, null, crop, turn, look, spotsNow, null, 0));
            return;
        }
        OwnScene(frame => {
            if (frame == null) { session.Post(() => CoverDone(false)); return; }
            // Turning the scene upright takes a moment for a big one: off the player's worker.
            Task.Run(() => {
                try { Raise(new CoverShot(item.Path, at, crop, turn, look, spotsNow, FrameWork.Upright(frame, aspect, stored), length)); }
                catch (Exception problem) { ErrorLog.Quiet(problem); session.Post(() => CoverDone(false)); }
            });
        });
    }

    void Raise(CoverShot shot) {
        // (Kept without its scene: a 4K scene is 33 MB.)
        LastCoverShot = shot with { Frame = null };
        var asked = CoverAsked;
        if (asked == null) { session.Post(() => CoverDone(false)); return; }
        asked(shot);
    }

    /// <summary>The window says how making the cover went (any thread).</summary>
    public void CoverResult(bool made, CoverShot shot) => session.Post(() => {
        // A saved look can be replaced by the next scene's look. Protect any edits
        // made while saving, and never change the baseline of another file.
        if (made && index >= 0 && index < items.Count && items[index].Path == shot.Path && cover == null && coverShown == null &&
            FullAdjust == shot.Adjust && Spots.Equals(shot.Spots) && TurnNow == shot.Turn)
            put = (LookNow, TurnNow);
        CoverDone(made);
    });

    int clipping;
    bool gifWaiting;
    // How far each of them is (who asked, and the part that is done).
    readonly Dictionary<object, double> clipShares = new();
    string GifLine() {
        if (clipShares.Count == 0) return ViewerTexts.SavingGif.Now;
        int percent = (int)Math.Round(clipShares.Values.Sum() / Math.Max(1, clipping) * 100);
        return clipping > 1 ? ViewerTexts.SavingGifsShare.Format(clipping, percent) : ViewerTexts.SavingGifShare.Format(percent);
    }

    /// <summary>How far one of them is (any thread); <paramref name="id"/> is said again with <see cref="GifResult"/>.</summary>
    public void GifProgress(object id, double share) => session.Post(() => {
        if (clipping == 0) return;
        clipShares[id] = Math.Clamp(share, 0, 1);
        ShowWork();
    });

    /// <summary>The part to make a moving picture file of (raised on the worker); answered with <see cref="GifResult"/>.</summary>
    public event Action<GifShot>? GifAsked;

    void SaveGif() {
        if (!part.Whole) { Note(PartNoneWords()); return; }
        if (index >= items.Count || !loaded || failed || uprightAspect <= 0 || pixelWidth <= 0 || coverShown != null || GifAsked == null) return;
        var box = cover != null ? CoverBox : area.Available ? enlargedArea ?? area.Area : null;
        clipping++;
        gifWaiting = false;
        ShowWork();
        // (The bar, which says how far it is, is down while the video plays: the corner says that it has begun.)
        Note(ViewerTexts.SavingGif.Now);
        GifAsked(new GifShot(items[index].Path, part.AsPart!.Value, box?.Crop ?? View.VisibleCrop(), box?.Turn ?? pose.Rotation, FullAdjust, Spots, (int)pixelWidth, (int)pixelHeight, speed));
    }

    /// <summary>Why a moving picture or a cut asked for here waits in the line of makings, when that changes ("" when it goes; any thread):
    /// the corner says it once, so that nothing seems to have been forgotten (a video plays and makings rest meanwhile, or they are kept
    /// until started).</summary>
    public void MakingWaits(bool gif, string why) => session.Post(() => {
        bool waiting = !string.IsNullOrEmpty(why) && why != MakeTexts.Slowly.Now;
        if (gif) gifWaiting = waiting; else cutWaiting = waiting;
        ShowWork();
        string words = why == MakeTexts.WhileOpen.Now ? (gif ? MakeTexts.GifWaitsClosed : MakeTexts.CutWaitsClosed).Now
            : why == MakeTexts.WhilePlaying.Now || why == MakeTexts.SameDrive.Now ? (gif ? MakeTexts.GifWaits : MakeTexts.CutWaits).Now
            : why == MakeTexts.Kept.Now || why == MakeTexts.Held.Now ? (gif ? MakeTexts.GifKept : MakeTexts.CutKept).Now : "";
        if (words.Length > 0) Note(words);
    });

    /// <summary>One was begun from another window (any thread); answered with <see cref="GifResult"/>.</summary>
    public void GifBegun(string? note = null) => session.Post(() => { clipping++; gifWaiting = false; ShowWork(); Note(string.IsNullOrEmpty(note) ? ViewerTexts.SavingGif.Now : note); });

    /// <summary>The window says how making the file went (any thread); null: it could not be made.</summary>
    public void GifResult(string? file, string? also = null, object? id = null, bool say = true) => session.Post(() => {
        if (--clipping <= 0) { clipping = 0; gifWaiting = false; }
        if (id != null) clipShares.Remove(id);
        if (clipping == 0) clipShares.Clear();
        ShowWork();
        if (say) Note(file == null ? ViewerTexts.CouldNotSaveGif.Now : also ?? ViewerTexts.Saved.Format(Path.GetFileName(file)));
    });

    // ----- [Keep only this part as a new file] (]) -----

    int cutting;
    bool cutWaiting;
    double cutShare = -1;

    /// <summary>The part to cut into a new file (raised on the worker); answered with <see cref="CutEnded"/>.</summary>
    public event Action<CutShot>? CutAsked;

    void CutPart() {
        if (CutAsked == null || !PartUsable()) return;
        // (Sent already: once is enough. A cut that failed or was stopped lets it be sent again.)
        if (PartWasSent) { Note(CutTexts.AlreadySent.Now); return; }
        partSent = (items[index].Path, part.Start!.Value, part.End!.Value);
        cutting++;
        cutWaiting = false;
        ShowWork();
        var burn = BurnNow();
        Note(CutTexts.Begun.Now + BurnWords(burn));
        CutAsked(new CutShot(items[index].Path, part.AsPart!.Value, burn, SeenForEdit));
    }

    /// <summary>One more was begun from here another way ([Cut exactly]); answered with <see cref="CutEnded"/> (any thread).</summary>
    public void CutBegun() => session.Post(() => { cutting++; cutWaiting = false; ShowWork(); Note(CutTexts.Begun.Now); });

    /// <summary>How far it is, 0 to 1 (any thread).</summary>
    public void CutProgress(double share) => session.Post(() => {
        if (cutting == 0) return;
        cutShare = Math.Clamp(share, 0, 1);
        ShowWork();
    });

    /// <summary>It ended (any thread): what the corner says ("" for nothing), or a line with words at its end that can be clicked
    /// (<paramref name="run"/> runs on the player's worker).</summary>
    /// <param name="made">False when nothing was made (it failed or was stopped): the part can be sent again.</param>
    public void CutEnded(string words, string action = "", Action? run = null, bool made = true) => session.Post(() => {
        if (!made) partSent = null;
        if (--cutting <= 0) { cutting = 0; cutWaiting = false; cutShare = -1; editing = false; }
        ShowWork();
        if (run != null && action.Length > 0 && !offerOn) ActionLine(words, action, run);
        else Note(words);
    });

    string CutLine() => cutShare < 0 ? (editing ? EditTexts.Working : CutTexts.Working).Now
        : (editing ? EditTexts.WorkingShare : CutTexts.WorkingShare).Format((int)Math.Round(cutShare * 100));

    // Where a cut with the quality as it is really begins: asked once for each start of a part, read behind, shown pale on the bar.
    (string Path, double Start)? cutAsked;
    double? cutStart;

    double? CutStartNow() {
        if (!Motion || part.Start is not { } start || index >= items.Count || host.CutStartOf is not { } ask) return null;
        string path = items[index].Path;
        if (!FileKinds.IsVideo(path) || host.Settings().Get(AppSettings.CutWay) != AppSettings.CutCopy) return null;
        if (cutAsked is not { } asked || asked.Start != start || asked.Path != path) {
            (string Path, double Start) now = (path, start);
            cutAsked = now;
            cutStart = null;
            ask(path, start).ContinueWith(t => {
                double? found = t.IsCompletedSuccessfully ? t.Result : null;
                session.Post(() => { if (cutAsked is { } still && still == now) { cutStart = found; dirty = true; } });
            }, TaskScheduler.Default);
        }
        return cutStart is { } at && at < start - 1 ? at : null;
    }

    void CoverDone(bool made) {
        if (--covering <= 0) covering = 0;
        ShowWork();
        Note((made ? CoverTexts.Made : CoverTexts.CouldNotMake).Now);
    }

    /// <summary>The scene "make a cover" handed over last, for the checks.</summary>
    public CoverShot? LastCoverShot { get; private set; }

    // ----- a cover's own picture, large, and back to its original -----

    /// <summary>Shows a cover's picture in place of the original it belongs to ("show the cover").</summary>
    public void ShowCover(string coverFile) => session.Post(() => {
        if (index >= items.Count || coverShown == coverFile) return;
        int at = index;
        if (AskBeforeLeaving(() => Load(at, coverFile))) return;
        Load(at, coverFile);
    });

    /// <summary>Back to the original, at this moment of it when one is given (the scene of the cover that was on).
    /// With the original already on, it only moves there. What the cover puts on it goes with it (null: nothing of it changes),
    /// unless the person has set the look or the turn of this file themself.</summary>
    public void ShowOriginal(double? atMs, CoverLook? look = null) => session.Post(() => {
        if (index >= items.Count) return;
        if (coverShown == null) {
            if (atMs is { } ms && Motion) SeekTo(ms);
            PutLook(look);
            return;
        }
        Load(index, null, atMs ?? 0, told: look, explicitOriginal: true);
    });

    /// <summary>Shows a file that was made from the original in the original's place (a picture, or a moving picture that
    /// plays): what was set on the original is kept, as for a cover's picture, and is there again when the original is.</summary>
    public void ShowMade(ViewerItem made) => session.Post(() => {
        if (index >= items.Count || coverShown != null && PathText.Same(coverShown, made.Path)) return;
        int at = index;
        void Go() { madeNext = made; Load(at, made.Path); }
        if (AskBeforeLeaving(Go)) return;
        Go();
    });

    /// <summary>Back to the original where it was when something else was put in its place. With the original on, nothing.</summary>
    public void ShowOriginalAgain() => session.Post(() => {
        if (index >= items.Count || coverShown == null) return;
        Load(index, null, keptAtMs, explicitOriginal: true);
    });

    /// <summary>The file "save as new JPG" wrote last, for the checks.</summary>
    public string? LastSaved { get; private set; }

    // ----- the seek bar's small pictures -----

    int PreviewsKeptNow => Math.Max(1, host.Settings().Get(AppSettings.MathSeekPreviewsKept));
    int PreviewWideNow => host.Settings().Get(AppSettings.SeekPreviewWidth);
    double PreviewBucket(double ms) => PreviewPick.Bucket(ms, Math.Max(30, host.Settings().Get(AppSettings.SceneStep)), durationMs);
    double PreviewRange => layout.Track.Width > 0 ? PreviewSize().Size.Width * 0.5 * durationMs / layout.Track.Width : 0;

    sealed record PreviewScene(double At, RawFrame Raw, bool Precise);
    sealed record PreviewRead(double At, bool Precise, bool Ahead);
    double? previewMs;
    double previewSince;
    bool preciseAsked;
    PreviewRead? previewReading;
    int previewKeptWide;
    readonly Dictionary<double, PreviewScene> previewKept = new();
    readonly Dictionary<double, double> previewSeenAt = new();
    PreviewScene? composingPreview, pendingPreview, shownScene;
    double? shownAt => shownScene?.At;
    bool shownPrecise => shownScene?.Precise == true;
    SizeD previewShown;
    // What the floating columns cover at the video's edges, in pixels (see PreviewCovered).
    double previewCoverLeft, previewCoverRight;
    RawFrame? previewFrame;
    string previewPlaced = "";
    bool previewOn;
    readonly record struct PreviewStyle(ViewPose Pose, AdjustValues Adjust, SizeD Room, double Scale, double Aspect, int Wide);
    PreviewStyle PreviewLook => new(pose, FullAdjust, Room, scale, uprightAspect, PreviewWideNow);
    PreviewStyle previewLook;
    (PreviewScene Scene, PreviewStyle Look, RawFrame Frame)? readyPreview;
    int previewMade, previewGeneration;
    readonly Dictionary<ulong, nint> overlayBlocks = new();
    ulong overlayNumber;

    void CheckPreviewWidth() {
        if (PreviewWideNow == previewKeptWide) return;
        previewKept.Clear();
        previewSeenAt.Clear();
        previewKeptWide = PreviewWideNow;
        previewReading = null;
        pendingPreview = null;
        readyPreview = null;
        previewGeneration++;
    }

    void PreparePreview(double ms) {
        CheckPreviewWidth();
        if (previewReading != null || index >= items.Count || uprightAspect <= 0) return;
        double target = PreviewBucket(ms);
        if (PreviewPick.Nearest(previewKept.Keys, target, null, false, PreviewRange) == null)
            ReadPreview(new PreviewRead(target, false, true));
    }

    void ShowPreview(double ms) {
        double target = PreviewBucket(ms);
        if (previewMs == target && PreviewWideNow == previewKeptWide) return;
        CheckPreviewWidth();
        previewMs = target;
        previewSince = Now;
        preciseAsked = false;
        double? nearest = previewKept.ContainsKey(target) ? target :
            PreviewPick.Nearest(previewKept.Keys, target, shownAt, shownPrecise, PreviewRange);
        if (nearest is { } at) {
            previewSeenAt[at] = Now;
            MakePreview(previewKept[at]);
        }
        RequestPreview();
    }

    // An actual hover takes the waiting slot ahead of speculative and exact reads.
    void RequestPreview() {
        if (previewMs is not { } pointed || index >= items.Count || uprightAspect <= 0) return;
        if (!previewKept.ContainsKey(pointed)) {
            if (previewReading is { } reading && (reading.At == pointed || !reading.Ahead && !reading.Precise)) return;
            ReadPreview(new PreviewRead(pointed, false, false));
        } else if (previewReading == null && PreviewsKeptNow > 1 && LeadPreview() is { } ahead && !previewKept.ContainsKey(ahead))
            ReadPreview(new PreviewRead(ahead, false, true));
    }

    void ReadPreview(PreviewRead request) {
        previewReading = request;
        long mine = serial;
        double asked = Now, target = request.At;
        int askedWide = previewKeptWide;
        // A copy playing in the original's place supplies the small pictures too.
        Source.Small(copyNow != null ? host.CopyFile(copyNow) : playAddress, playOptions, target, (int)Math.Round(askedWide * scale), frame => session.Post(() => {
            if (mine != serial || askedWide != previewKeptWide) return;
            // A displaced request also calls back. It cannot release its successor's slot.
            bool latest = ReferenceEquals(previewReading, request);
            if (latest) previewReading = null;
            if (frame != null) {
                double nowMs = Now;
                if (!request.Precise) previewReadMs = previewReadMs <= 0 ? nowMs - asked : 0.875 * previewReadMs + 0.125 * (nowMs - asked);
                if (!previewKept.TryGetValue(target, out var kept)) {
                    int limit = PreviewsKeptNow;
                    while (previewKept.Count >= limit) EvictLowestPreview(previewMs ?? target, nowMs);
                }
                if (kept == null || !kept.Precise || request.Precise)
                    previewKept[target] = new PreviewScene(target, frame, request.Precise);
                previewSeenAt[target] = nowMs;
                if (previewMs.HasValue) MakePreview(previewKept[target]);
            }
            if (latest && (frame != null || previewMs is { } next && !previewKept.ContainsKey(next) && next != target))
                RequestPreview();
        }), precise: request.Precise);
    }

    (double Fit, SizeD Size) PreviewSize() => PreviewSize(Room, uprightAspect, pose, scale, PreviewWideNow);

    static (double Fit, SizeD Size) PreviewSize(SizeD room, double aspect, ViewPose pose, double u, double wide) {
        if (aspect <= 0) return default;
        var whole = new ViewLayout(room, aspect, pose).PictureRect;
        double w = Math.Min(room.Width, whole.Right) - Math.Max(0, whole.Left);
        double h = Math.Min(room.Height, whole.Bottom) - Math.Max(0, whole.Top);
        if (w < 1 || h < 1) { w = Math.Max(1, room.Width); h = Math.Max(1, room.Height); }
        double fit = Math.Min(Math.Min(wide * u, Math.Max(120 * u, room.Width * 0.45)) / w,
            Math.Min(wide * 300 / 320 * u, Math.Max(90 * u, room.Height * 0.45)) / h);
        return (fit, new SizeD(Math.Max(1, Math.Round(w * fit)), Math.Max(1, Math.Round(h * fit))));
    }

    // A change of pose can replace the same picture without changing its timestamp.
    bool CanShow(PreviewScene scene) => previewMs is { } pointed &&
        (PreviewPick.Better(scene.At, scene.Precise, shownAt, shownPrecise, pointed) ||
         scene.At == shownAt && scene.Precise == shownPrecise && previewLook != PreviewLook);

    bool BetterPreview(PreviewScene scene, PreviewScene? other) => other == null ||
        PreviewPick.Better(scene.At, scene.Precise, other.At, other.Precise, previewMs!.Value);

    void MakePreview(PreviewScene scene) {
        if (!CanShow(scene)) return;
        if (composingPreview != null) {
            if (BetterPreview(scene, pendingPreview)) pendingPreview = scene;
            return;
        }
        if (readyPreview is { } ready && ready.Look == PreviewLook && !BetterPreview(scene, ready.Scene)) return;
        composingPreview = scene;
        var style = PreviewLook;
        int generation = previewGeneration;
        long mine = serial;
        var (poseNow, look, room, u, aspect, wide) = style;
        int stored = metaRotate;
        var font = measure;
        Task.Run(() => {
            RawFrame? shown = null;
            try {
                double fit = PreviewSize(room, aspect, poseNow, u, wide).Fit;
                shown = FrameWork.AsShown(scene.Raw, room, aspect, poseNow, look, fit, stored,
                    (canvas, width, height) => font?.DrawStamp(canvas, TimeText.Stamp(scene.At), width, height, u));
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            session.Post(() => {
                composingPreview = null;
                var next = pendingPreview;
                pendingPreview = null;
                if (mine == serial && generation == previewGeneration && shown != null && CanShow(scene)) {
                    if (style != PreviewLook) {
                        if (BetterPreview(scene, next)) next = scene;
                    } else if (readyPreview is not { } old || old.Look != style || BetterPreview(scene, old.Scene)) {
                        readyPreview = (scene, style, shown);
                        dirty = true;
                    }
                }
                if (next != null) MakePreview(next);
            });
        });
    }

    // Commit the pixels and their stamp together in the draw pass, after any queued pointer moves.
    void TakeReadyPreview() {
        if (readyPreview is not { } ready) return;
        readyPreview = null;
        if (!CanShow(ready.Scene)) return;
        if (ready.Look != PreviewLook) { MakePreview(ready.Scene); return; }
        (shownScene, previewLook, previewFrame) = ready;
        previewShown = new SizeD(previewFrame.Width, previewFrame.Height);
        previewMade++;
    }

    void HidePreview() {
        if (previewMs == null && !previewOn) return;
        previewMs = null;
        shownScene = pendingPreview = null;
        readyPreview = null;
        previewGeneration++;
        previewFrame = null;
        previewShown = default;
        previewPlaced = "";
        if (previewOn) { previewOn = false; session.Command("overlay-remove", PreviewId); }
        dirty = true;
    }

    // Evicts the cached preview frame with the lowest proximity + recency score:
    // V(t_i) = 1 / (1 + |t_i - t_cursor| / (r * D)) + w_r * exp(-dt_i / 30).
    void EvictLowestPreview(double cursorMs, double nowMs) {
        var mp = MathParams.Current;
        double scaleMs = Math.Max(1000.0, Math.Max(0.001, mp.PreviewDistRatio) * Math.Max(1000.0, durationMs));
        double wr = mp.PreviewRecencyWeight;
        double victim = 0, lowest = double.PositiveInfinity;
        bool found = false;
        foreach (double ti in previewKept.Keys) {
            // Keep the current scene when late or speculative frames arrive.
            if (ti == previewMs && previewKept.Count > 1) continue;
            double dtSec = Math.Max(0.0, (nowMs - previewSeenAt.GetValueOrDefault(ti, 0)) / 1000.0);
            double score = 1.0 / (1.0 + Math.Abs(ti - cursorMs) / scaleMs) + wr * Math.Exp(-dtSec / 30.0);
            if (!found || score < lowest) { found = true; lowest = score; victim = ti; }
        }
        if (found) {
            previewKept.Remove(victim);
            previewSeenAt.Remove(victim);
        }
    }

    // Another file: nothing of the one before is kept, and what is still on its way for it is not waited for.
    void ClearPreview() {
        HidePreview();
        previewKept.Clear();
        previewSeenAt.Clear();
        previewReading = null;
        previewReadMs = 0;
    }

    // Lays the small picture where the bar's drawing left room for it. The pixels are handed to mpv by their
    // address; mpv copies them when the command runs, so they are kept until its answer has come.
    unsafe void PlacePreview() {
        if (previewFrame == null || layout.Preview.IsEmpty || previewMs == null) return;
        // Turned, zoomed or adjusted meanwhile: put together again from the scene that was read.
        if (previewLook != PreviewLook && shownScene != null) MakePreview(shownScene);
        string where = string.Create(Inv, $"{(int)layout.Preview.Left},{(int)layout.Preview.Top},{previewMade}");
        if (where == previewPlaced) return;
        previewPlaced = where;
        var frame = previewFrame;
        byte* block = (byte*)NativeMemory.Alloc((nuint)frame.Data.Length);
        frame.Data.AsSpan().CopyTo(new Span<byte>(block, frame.Data.Length));
        ulong number = ++overlayNumber;
        overlayBlocks[number] = (nint)block;
        previewOn = true;
        session.Command((_, _) => { if (overlayBlocks.Remove(number, out nint kept)) NativeMemory.Free((void*)kept); },
            "overlay-add", PreviewId, ((int)layout.Preview.Left).ToString(Inv), ((int)layout.Preview.Top).ToString(Inv),
            "&" + ((ulong)block).ToString(Inv), "0", "bgra", frame.Width.ToString(Inv), frame.Height.ToString(Inv), frame.Stride.ToString(Inv));
    }

    void TickPreview(double now, Action<double> due) {
        if (previewMs is { } pointed && !preciseAsked && !RestFor4K && previewReading == null &&
            previewKept.TryGetValue(pointed, out var scene) && !scene.Precise) {
            double at = previewSince + (previewReadMs > 0 ? previewReadMs : LeadDefaultMs);
            if (now < at) due(at);
            else {
                preciseAsked = true;
                ReadPreview(new PreviewRead(pointed, true, false));
            }
        }
        // The second player is closed when it has not been asked anything for ten seconds (with a 4K video it
        // holds several hundred MB; opening it again for the next small picture takes about half a second).
        if (preview == null) return;
        long idle = Environment.TickCount64 - preview.LastUsed;
        if (idle >= SecondPlayerRestMs && previewMs == null) { preview.Close(); preview = null; } else due(now + Math.Max(500, SecondPlayerRestMs - idle));
    }
}
