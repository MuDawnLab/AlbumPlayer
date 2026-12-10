using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// Reading the video ahead, and keeping what was just seen, in the large view only: the tiles' players and the scene reader are left as
// they are.
//
// What it is: mpv reads the file a moment ahead of what is shown (demuxer-readahead-secs; its own value is one
// second, demux.c ".min_secs = 1.0"), up to demuxer-max-bytes (its own 150 MiB). It takes a changed value while the
// video plays or is paused (demux.c thread_work: "if (m_config_cache_update(..)) update_opts(..)"). Where mpv keeps a
// cache of its own (a file from the network), the cache's seconds count and the read-ahead changes nothing
// (update_opts takes the bigger of the two). (mpv v0.42.0, the one in the app: demux.c and options.rst read on GitHub
// at that tag.)
//
// Playing on (with '다른 프로그램이 바쁠 때 영상을 먼저' on): every view begins with mpv's own one second. Only after the video has
// played on for 3 seconds without a jump does it read further: a person who is looking for a place presses again
// within a second or two, and a jump throws away what was read ahead anyway. A jump (any seek: the bar, the keys, a
// part repeating, the video starting over) and the next file bring it back to one second at once, so a jump or a new
// file never waits for more to be read. Up to 10 seconds then; and with '멈춘 동안에도 앞을 미리 읽어 두기' on, as many more as the
// drive asks for (DriveWaits: SRTT + 4·RTTVAR, the formula of RFC 6298), up to a minute.
//
// Paused (①, with '멈춘 동안에도 앞을 미리 읽어 두기' on, the first value): 3 seconds after the pause (or after a jump made while
// paused) it reads ahead once, before the drive goes to sleep: the most of the number the person chose (10 seconds at
// first), what the drive asks for, and twice the time it took to wake. mpv then reads that and stops by itself (the
// demuxer is idle once it holds what was asked for), and nothing more is asked while it stays paused, so a drive that
// goes to sleep is not woken. When it plays on, the same seconds are still asked for, so the drive is asked at once
// while all of that is there to play; how long the drive took to give its next bytes (mpv's own demuxer-cache-state:
// cache-end moves on) is one wait the drive is known by. Then it is as playing on.
//
// The other waits learned (DriveWaits): from asking for the file to its first scene, and a stop of the playing for
// want of data (mpv's paused-for-cache, which v0.42.0 sets for files on this computer too: playloop.c
// handle_update_cache). Only the video's own drive. The wait for a file's first scene is taken for how long its drive
// takes to wake only when neither the program nor a large view had read that drive for a minute; a file that was slow
// to open on a drive already turning (Windows' virus check opening it first, a big HEVC opened at a thumbnail's
// scene, a copy on the same drive) made the wake longer and it never came down.
//
// How far: what is read ahead takes memory, bytes a second × seconds (the file's size over its length gives the bytes a second). At most
// a gibibyte and at most an eighth of the memory free now (so that little memory left makes it read less and the computer does not have
// to put memory on the disk), shared by the large views that read ahead at once. Never less than one second, as before. demuxer-max-bytes
// is raised above mpv's own 150 MiB only when the seconds need it, and put back with them.
//
// Behind (②, '뒤로 돌릴 때를 위해 남겨 둘 시간', 60 seconds at first): mpv keeps no data that was already played for a file on
// this computer (demuxer-seekable-cache=auto is yes only where the cache is on, i.e. for the network: options.rst,
// demux.c update_opts "if (!in->seekable_cache) in->max_bytes_bw = 0"). With it set to yes, the read-ahead stays as
// above (the cache is not turned on: update_opts keeps min_secs) and demuxer-max-back-bytes of what was played is
// kept, so going back to a place just seen and a part or a short video going round are read from memory. The bytes
// are the seconds × bytes a second, at least mpv's own 50 MiB, at most an eighth of the free memory (and a gibibyte)
// shared by the large views. 0: as before (auto, mpv's 50 MiB).
//
// Waking the drive (③, '오래 멈춘 영상 위에서 마우스를 움직이면 하드를 미리 깨우기'): once the video has stood still for half a minute
// (paused, or at its end), the mouse moving over the view has the window wake its drive (ViewerHost.WakeDrive: one
// small block read past Windows' memory, on the drive's own line, at most once in ten seconds for a drive), so that
// it is turning when the video plays on. Never while it plays. A wait after such a pause is not taken for how long
// the drive takes to wake (it was woken before). Nothing else here wakes a drive. Taking a drive out closes the file
// the same way as before ([꺼내기] stops the player: what was read ahead and kept is memory, and goes with the file).
public sealed partial class ViewerEngine {
    const double FirstAheadSecs = 1, MostAheadSecs = 10, MostLearnedSecs = 60, CalmAheadMs = 3000, AheadLookMs = 5000;
    const double ResumeLookMs = 250, ResumeGiveUpMs = 30000, LongRestMs = 60000, WakeAfterRestMs = 30000, WakeAskMs = 1000;
    const long MpvAheadBytes = 150L << 20, MpvBackBytes = 50L << 20, MostBytes = 1L << 30;
    static int FreeShare => Math.Max(1, MathParams.Current.ReadAheadFreeShare);

    static readonly Lock aheadGate = new();
    static readonly HashSet<ViewerEngine> aheadViews = [], liveViews = [];
    double aheadDemandBytes, backDemandBytes;

    double calmSince, aheadSecs = FirstAheadSecs, aheadLookAt;
    long fileBytes, aheadBytes = MpvAheadBytes;
    // Read ahead once while paused; since when it is paused.
    bool pausedAhead;
    double pausedSince;
    // The first read after playing on from a pause: since when, the end of what was read then (NaN: not asked yet), when to ask again,
    // and whether the pause was a long one.
    double resumeAt, resumeEnd = double.NaN, resumeLookAt, resumeIdleSecs;
    bool resumeLong, resumeWoken;
    // Since when the video has stood still (paused or at its end; 0: it plays), whatever the settings; when its drive was last asked
    // to wake, and whether it was in this stillness.
    double restSince, wakeAskedAt;
    bool wokeInRest;
    // A stop for want of data while playing (paused-for-cache); the file asked for and when.
    double stallSince, stallPosition, openedAt;
    double? openedWait;
    // The drive of the file on (DriveWaits' name for it; "" while not known yet).
    string driveKey = "";
    bool driveIsSsd;
    // Next-video head preload (once per file, HDD/external only, never disturbs sleep afterwards).
    bool nextPreloaded;
    // When each drive's video was last read by a large view (its line, VolumeQueues.LineOf), the line of the file on here and when it was
    // last marked, and whether the file on came to its drive after a rest of a minute or more.
    static readonly Dictionary<string, double> playedOn = new(StringComparer.OrdinalIgnoreCase);
    string aheadLine = "";
    double playedMarkedAt, openIdleSecs;
    bool openRested;
    // What is kept behind: whether seeking in what was read is on, and the bytes set (-1: mpv's own).
    int backSecsOn = -1;
    long backBytes = -1;

    /// <summary>A jump, another file, or nothing to read ahead for: back to mpv's own one second at once (worker).</summary>
    void AheadBack() {
        calmSince = 0;
        aheadLookAt = 0;
        pausedAhead = false;
        resumeAt = 0;
        lock (aheadGate) aheadViews.Remove(this);
        if (aheadSecs != FirstAheadSecs) {
            aheadSecs = FirstAheadSecs;
            session.Set("demuxer-readahead-secs", FirstAheadSecs);
        }
        if (aheadBytes != MpvAheadBytes) {
            aheadBytes = MpvAheadBytes;
            session.Set("demuxer-max-bytes", MpvAheadBytes.ToString(Inv));
        }
    }

    /// <summary>The player has started: what is kept behind is set before the first file (worker).</summary>
    void AheadStarted() {
        lock (aheadGate) liveViews.Add(this);
        session.Observe("paused-for-cache", "demuxer-cache-idle");
        BehindNow();
    }

    /// <summary>A file is asked for (worker).</summary>
    void AheadLoad() {
        double now = Now;
        // (The file before: its drive was read until now, or until it stood still.)
        if (aheadLine.Length > 0) lock (aheadGate) playedOn[aheadLine] = Math.Max(playedOn.GetValueOrDefault(aheadLine), restSince > 0 ? restSince : now);
        string? path = AheadPath();
        aheadLine = path != null ? VolumeQueues.LineOf(path) : "";
        playedMarkedAt = 0;
        if (path != null && aheadLine.Length > 0) {
            double last;
            lock (aheadGate) last = playedOn.GetValueOrDefault(aheadLine);
            openIdleSecs = last > 0 ? Math.Max(0, (now - last) / 1000.0) : 0;
            openRested = (last <= 0 || now - last >= LongRestMs) && !host.DriveReadLately(path);
        } else { openRested = false; openIdleSecs = 0; }
        openedAt = now;
        openedWait = null;
        driveKey = "";
        driveIsSsd = false;
        nextPreloaded = false;
        pausedSince = stallSince = restSince = 0;
        wokeInRest = false;
        fileBytes = 0;
    }

    /// <summary>The file was opened: its size, as mpv reads it, for the bytes a second; and which drive it is on (worker).</summary>
    void AheadFileLoaded() {
        fileBytes = 0;
        long mine = serial;
        session.Get("file-size", value => {
            if (mine != serial) return;
            fileBytes = value switch { long n => n, double d => (long)d, _ => 0 };
            BehindNow();
        });
        if (AheadPath() is not { } path) return;
        // (The drive was just read by the player, so it is awake; asked on its own line, never on this worker.)
        host.OnDisk(path, () => {
            string root = Path.GetPathRoot(path) ?? "";
            string key = DriveWaits.KeyOf(root, root.Length > 0 ? FileIdentity.VolumeSerialOf(root) : 0);
            bool ssd = root.Length > 0 && FileIdentity.NoSeekPenalty(root) == true;
            session.Post(() => {
                if (mine != serial) return;
                driveKey = key;
                driveIsSsd = ssd;
                if (openedWait is { } wait) {
                    openedWait = null;
                    DriveWaits.Sample(key, wait, afterRest: openRested, longRest: openRested);
                    if (openRested && openIdleSecs >= 10) DriveWaits.SampleIdleRead(key, openIdleSecs, wait);
                }
            });
        });
    }

    // The file whose drive is learned: a video's original, read from its drive by the player.
    string? AheadPath() => coverShown == null && copyNow == null && moving == null && heldGif == null && items.Count > index && items[index].Kind == MediaKind.Video ? items[index].Path : null;

    /// <summary>The first scene of the file is up: from asking for it to now is one wait for its drive (worker).</summary>
    void AheadOpened() {
        if (openedAt <= 0) return;
        double wait = (Now - openedAt) / 1000;
        openedAt = 0;
        if (AheadPath() == null) return;
        if (driveKey.Length > 0) {
            DriveWaits.Sample(driveKey, wait, afterRest: openRested, longRest: openRested);
            if (openRested && openIdleSecs >= 10) DriveWaits.SampleIdleRead(driveKey, openIdleSecs, wait);
        } else openedWait = wait;
    }

    /// <summary>mpv stopped playing for want of data, or went on (paused-for-cache, worker).</summary>
    void AheadStalled(bool stalled) {
        if (stalled) { if (stallSince <= 0) { stallSince = Now; stallPosition = positionMs; } return; }
        if (stallSince <= 0) return;
        double wait = (Now - stallSince) / 1000;
        stallSince = 0;
        // (Said as a reason the video stuttered: ViewerEngine.Busy.)
        StallEnded(wait, stallPosition);
        // (Within the first read after a pause the whole wait is counted there.)
        if (resumeAt <= 0 && driveKey.Length > 0 && AheadPath() != null) DriveWaits.Sample(driveKey, wait, afterRest: false);
    }

    /// <summary>Called from Idle: reads further once it plays on or is paused. Returns when to look again (0: not before something happens).</summary>
    double AheadTick(double now) {
        var settings = host.Settings();
        bool first = settings.Get(AppSettings.VideoFirst), drive = settings.Get(AppSettings.AheadWhilePaused);
        if (backSecsOn != settings.Get(AppSettings.BackSeconds)) BehindNow();
        bool video = !awaitingStart && loaded && firstScene && !failed && !eof && Motion && coverShown == null
            && items.Count > index && items[index].Kind == MediaKind.Video;
        // (While it plays, its drive is being read: marked now and then for the large views that open a file on it.)
        if (video && !paused && aheadLine.Length > 0 && now - playedMarkedAt >= AheadLookMs) {
            playedMarkedAt = now;
            lock (aheadGate) playedOn[aheadLine] = now;
        }
        if (!awaitingStart && loaded && firstScene && !failed && (paused || eof) && coverShown == null && items.Count > index && items[index].Kind == MediaKind.Video) {
            if (restSince <= 0) { restSince = now; wokeInRest = false; }
        } else restSince = 0;
        double preloadDue = CheckNextVideoPreload(now);
        static double Soonest(double a, double b) => a <= 0 ? b : b <= 0 ? a : Math.Min(a, b);
        if (!video || !(first || drive) || (paused && !drive)) {
            if (calmSince > 0 || aheadSecs != FirstAheadSecs || aheadBytes != MpvAheadBytes || pausedAhead || resumeAt > 0) AheadBack();
            pausedSince = 0;
            return preloadDue;
        }
        if (paused) {
            // (Just paused: it waits as after a jump, so a person who pauses to look for a place is not read for.)
            if (pausedSince <= 0) pausedSince = calmSince = now;
            if (calmSince <= 0) calmSince = now;
            if (now < calmSince + CalmAheadMs) return Soonest(calmSince + CalmAheadMs, preloadDue);
            // Once: what is asked for while it stays paused is not asked again, so a drive that goes to sleep is not woken.
            if (pausedAhead) return preloadDue;
            pausedAhead = true;
            resumeAt = 0;
            Ahead(Math.Max(settings.Get(AppSettings.PausedAheadSeconds), Math.Max(Learned(), MathParams.Current.DriveWakeMult * Math.Min(DriveWaits.WakeSecs(driveKey), MostLearnedSecs))));
            return preloadDue;
        }
        // Playing on after what was read while paused: the same is asked for until the drive gives its next bytes.
        if (pausedAhead) {
            pausedAhead = false;
            resumeAt = resumeLookAt = now;
            resumeEnd = double.NaN;
            resumeIdleSecs = pausedSince > 0 ? Math.Max(0, (now - pausedSince) / 1000.0) : 0;
            resumeLong = pausedSince > 0 && now - pausedSince >= LongRestMs;
            resumeWoken = wokeInRest;
            calmSince = now;
        }
        pausedSince = 0;
        if (resumeAt > 0) {
            if (now - resumeAt >= ResumeGiveUpMs) resumeAt = 0;
            else {
                if (now >= resumeLookAt) { resumeLookAt = now + ResumeLookMs; AskResumed(); }
                return Soonest(resumeLookAt, preloadDue);
            }
        }
        if (calmSince <= 0) calmSince = now;
        if (now < calmSince + CalmAheadMs) return Soonest(calmSince + CalmAheadMs, preloadDue);
        if (now < aheadLookAt) return Soonest(aheadLookAt, preloadDue);
        aheadLookAt = now + AheadLookMs;
        double want = first ? MostAheadSecs : FirstAheadSecs;
        if (drive) want = Math.Max(want, Learned());
        Ahead(want);
        BehindNow();
        return Soonest(aheadLookAt, preloadDue);
    }

    // Preloads the next same-drive video's head once per file (HDD/external only, never disturbs sleep afterwards):
    // (1) within 15 seconds of current video ending, or (2) paused/EOF idle reaching SleepEstSecs * SleepPreloadRatio.
    double CheckNextVideoPreload(double now) {
        int preloadMb = MathParams.Current.NextVideoPreloadMb;
        if (nextPreloaded || preloadMb <= 0 || driveIsSsd || driveKey.Length == 0 || host.PreloadNextVideo == null) return 0;
        if (AheadPath() is not { } currentPath) return 0;
        if (index + 1 >= items.Count || items[index + 1].Kind != MediaKind.Video) return 0;
        string nextPath = items[index + 1].Path;
        if (!string.Equals(VolumeQueues.LineOf(nextPath), VolumeQueues.LineOf(currentPath), StringComparison.OrdinalIgnoreCase)) return 0;

        if (!paused && !eof && loaded && firstScene && durationMs > 20_000 && durationMs - positionMs > 0 && durationMs - positionMs <= 15_000) {
            nextPreloaded = true;
            host.PreloadNextVideo(nextPath, currentPath, preloadMb);
            return 0;
        }
        if ((paused || eof) && restSince > 0) {
            double ratio = Math.Clamp(MathParams.Current.SleepPreloadRatio, 0.50, 0.95);
            double triggerMs = DriveWaits.SleepEstSecs(driveKey) * ratio * 1000.0;
            if (now - restSince >= triggerMs) {
                nextPreloaded = true;
                host.PreloadNextVideo(nextPath, currentPath, preloadMb);
                return 0;
            }
            return restSince + triggerMs;
        }
        return 0;
    }

    // What the drive asks for (0 while nothing is known of it).
    double Learned() => Math.Min(DriveWaits.AheadSecs(driveKey), MostLearnedSecs);

    double BytesPerSecond => fileBytes > 0 && durationMs > 0 ? fileBytes / (durationMs / 1000) : 0;

    // Water-filling memory allocation across active viewer windows, weighted by drive risk and active-window focus boost.
    long AllowedWaterFill(HashSet<ViewerEngine> poolViews, double myDemandBytes, bool forBack) {
        long pool = Math.Min(MostBytes, FreeMemory.Bytes() / FreeShare);
        if (pool <= 0) return 0;
        var mp = MathParams.Current;
        (double Burden, double Weight)[] demands;
        int myIndex = -1;
        lock (aheadGate) {
            if (forBack) backDemandBytes = myDemandBytes;
            else aheadDemandBytes = myDemandBytes;
            int n = poolViews.Count;
            if (n <= 1) return pool;
            long maxClick = long.MinValue;
            foreach (var v in poolViews) if (v.clickedAt > maxClick) maxClick = v.clickedAt;
            demands = new (double, double)[n];
            int idx = 0;
            foreach (var v in poolViews) {
                if (ReferenceEquals(v, this)) myIndex = idx;
                double d = forBack ? v.backDemandBytes : v.aheadDemandBytes;
                if (d <= 0) d = forBack ? MpvBackBytes : MpvAheadBytes;
                double driveRisk = 1.0 + Math.Min(DriveWaits.AheadSecs(v.driveKey), MostLearnedSecs);
                double focus = v.clickedAt == maxClick ? mp.ReadAheadFocusBoost : 1.0;
                demands[idx] = (d, driveRisk * focus);
                idx++;
            }
        }
        if (myIndex < 0) return pool;
        var alloc = DrawPower.AllocateWaterFill(pool, demands);
        return (long)Math.Round(alloc[myIndex]);
    }

    /// <summary>Reads this many seconds ahead, as many as the water-filled memory pool allows (worker).</summary>
    void Ahead(double want) {
        lock (aheadGate) aheadViews.Add(this);
        double perSecond = BytesPerSecond;
        double demand = perSecond > 0 ? Math.Max(MpvAheadBytes, want * perSecond * 1.5) : MpvAheadBytes;
        long allowed = AllowedWaterFill(aheadViews, demand, forBack: false);
        double secs = perSecond > 0 ? Math.Min(want, allowed / perSecond) : Math.Min(want, MostAheadSecs);
        secs = Math.Round(Math.Max(FirstAheadSecs, secs), 1);
        // (Bytes a second are the file's mean; a busy stretch takes more: half again of room. Never under mpv's own.)
        long bytes = perSecond > 0 ? Math.Max(MpvAheadBytes, (long)Math.Min(allowed, secs * perSecond * 1.5)) : MpvAheadBytes;
        if (bytes != aheadBytes) {
            aheadBytes = bytes;
            session.Set("demuxer-max-bytes", bytes.ToString(Inv));
        }
        if (Math.Abs(secs - aheadSecs) >= 0.5) {
            aheadSecs = secs;
            session.Set("demuxer-readahead-secs", secs);
        }
    }

    /// <summary>While the first read after a pause is waited for: where what was read ends, asked again until it moves on.</summary>
    void AskResumed() {
        long mine = serial;
        double at = resumeAt;
        session.Get("demuxer-cache-state", value => {
            if (mine != serial || resumeAt != at || value is not Dictionary<string, object?> state) return;
            bool end = state.GetValueOrDefault("eof") is true;
            double reached = state.GetValueOrDefault("cache-end") is double e ? e : double.NaN;
            if (double.IsNaN(resumeEnd)) {
                resumeEnd = reached;
                // (All of the file is read already: nothing more is asked of the drive.)
                if (end || double.IsNaN(reached)) resumeAt = 0;
                return;
            }
            if (reached > resumeEnd + 0.01) {
                resumeAt = 0;
                double waitSecs = (Now - at) / 1000;
                if (driveKey.Length > 0) {
                    DriveWaits.Sample(driveKey, waitSecs, afterRest: !resumeWoken, longRest: resumeLong && !resumeWoken);
                    if (!resumeWoken && resumeIdleSecs >= 10) DriveWaits.SampleIdleRead(driveKey, resumeIdleSecs, waitSecs);
                }
                session.Wake();
            } else if (end) resumeAt = 0;
        });
    }

    /// <summary>The mouse moved over the view (worker): a video that has stood still half a minute or more has its drive
    /// woken, so that it is turning when the video plays on. Never while it plays.</summary>
    void AheadMouse() {
        if (restSince <= 0) return;
        double now = Now;
        if (now - restSince < WakeAfterRestMs || now < wakeAskedAt + WakeAskMs) return;
        if (AheadPath() is not { } path || !host.Settings().Get(AppSettings.WakeOnMouse)) return;
        wakeAskedAt = now;
        wokeInRest = true;
        host.WakeDrive(path);
    }

    /// <summary>What is kept of what was played: set by the setting, the file's bytes a second and the free memory (worker).</summary>
    void BehindNow() {
        int secs = host.Settings().Get(AppSettings.BackSeconds);
        if (secs != backSecsOn) {
            bool was = backSecsOn > 0;
            backSecsOn = secs;
            if (secs > 0 != was) session.Set("demuxer-seekable-cache", secs > 0 ? "yes" : "auto");
            if (secs <= 0) {
                if (backBytes >= 0) { backBytes = -1; session.Set("demuxer-max-back-bytes", MpvBackBytes.ToString(Inv)); }
                return;
            }
        }
        // (A moving picture or a GIF read by the program sets its own with the file; a photo has nothing to keep.)
        if (secs <= 0 || AheadPath() == null) return;
        double perSecond = BytesPerSecond;
        double demand = perSecond > 0 ? Math.Max(MpvBackBytes, secs * perSecond * 1.25) : MpvBackBytes;
        long allowed = AllowedWaterFill(liveViews, demand, forBack: true);
        long bytes = Math.Min(allowed, (long)demand);
        // (A mebibyte more or less is not worth telling mpv: the free memory moves all the time.)
        if (backBytes < 0 || Math.Abs(bytes - backBytes) >= 1L << 20) {
            backBytes = bytes;
            session.Set("demuxer-max-back-bytes", bytes.ToString(Inv));
        }
    }

    /// <summary>The view closes: it reads ahead no more, and the others may have its share.</summary>
    void AheadForget() { lock (aheadGate) { aheadViews.Remove(this); liveViews.Remove(this); } }
}
