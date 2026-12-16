using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.Media.Mpv;

// Reading ahead of the hand on the seek bar and of ← → held down ('재생바를 끌 때 갈 곳을 미리 읽기'). Where the hand will be when
// what is asked now has been read is guessed with the α-β filter (Lead): place = x̂ + v̂ × the time a read takes.
// Pointing at the bar, the small picture of that place is read after the one under the pointer; dragging the bar or
// holding ← →, the part of the file the player will read for that place (ScenePlaces: from the picture it starts from
// to 2 seconds past it, 16 MiB at most) is read into Windows' memory of the file, on the drive's own line after
// everything else it reads.
//
// What is under the hand always comes first: the small picture ahead is read only once the one under the pointer is there, and the
// file ahead only once the player shows the place it was sent to (not while it is still going there). One at a time; when the hand
// rests or turns back nothing more is read for it. Only on a drive the video is playing from, so it is awake; not on an SSD, which
// reads any place at once. Off: none of it, as before.
public sealed partial class ViewerEngine {
    const double LeadAfterSecs = 2, LeadLeastMs = 50, LeadMostMs = 600, LeadDefaultMs = 150;
    const long LeadMostBytes = 16L << 20;

    // The hand on the bar (pointing or dragging), and ← → held.
    readonly Lead barLead = new(), keyLead = new();
    // What a small picture took to read, smoothed (ms; 0: none read yet).
    double previewReadMs;
    // The file's places (asked once per file), the place last read for, and whether a read is on its way.
    ScenePlaces.Map? leadMap;
    long leadMapFor = -1;
    bool leadBusy, leadNone;
    double leadReadAt = -1;

    bool LeadOn => host.Settings().Get(AppSettings.LeadSeek);

    /// <summary>A file is asked for: nothing of the one before is kept (worker).</summary>
    void LeadLoad() {
        barLead.Clear();
        keyLead.Clear();
        leadMap = null;
        leadMapFor = -1;
        leadBusy = leadNone = false;
        leadReadAt = -1;
    }

    /// <summary>The time a read takes, as the guess looks that far ahead: the drive's usual wait (DriveWaits), or what a small picture
    /// took, between 50 and 600 ms.</summary>
    double LeadMs(bool picture) {
        double ms = picture && previewReadMs > 0 ? previewReadMs : DriveWaits.TypicalSecs(driveKey) * 1000;
        return Math.Clamp(ms > 0 ? ms : LeadDefaultMs, LeadLeastMs, LeadMostMs);
    }

    /// <summary>The small picture to read after the one under the pointer: where the pointer is going, one scene step at a time. Null
    /// while it rests, turns back, or would be the same place.</summary>
    double? LeadPreview() {
        if (previewMs is not { } now || drag == Drag.Seek || !LeadOn || RestFor4K) return null;
        if (barLead.Ahead(Now, LeadMs(picture: true)) is not { } ahead) return null;
        double step = Math.Max(30, host.Settings().Get(AppSettings.SceneStep));
        double target = PreviewPick.SnapToPixel(ahead, layout.Track.Left, layout.Track.Width, durationMs, step);
        return target == now ? null : target;
    }

    /// <summary>Called from Idle: reads the part of the file for where the hand is going, when the time is right. Returns when to look
    /// again (0: not before something happens).</summary>
    double LeadTick(double now) {
        if (leadBusy || leadNone || host.Behind is not { } behind || !LeadOn || RestFor4K) return 0;
        if (awaitingStart || !loaded || !firstScene || failed || letGo || !Motion || durationMs <= 0 || Seeking || AheadPath() is not { } path) return 0;
        var hand = drag == Drag.Seek ? barLead : keyLead;
        if (hand.Ahead(now, LeadMs(picture: false)) is not { } ahead) return 0;
        double target = Math.Clamp(ahead, 0, Math.Max(0, durationMs - 1));
        // (Near where it is, or where was read last: what was read covers it.)
        if (Math.Abs(target - positionMs) < LeadAfterSecs * 1000 || leadReadAt >= 0 && Math.Abs(target - leadReadAt) < LeadAfterSecs * 500) return 0;
        long mine = serial;
        leadBusy = true;
        if (leadMapFor != serial) {
            leadMapFor = serial;
            double length = durationMs / 1000;
            behind(path, () => {
                var map = FileIdentity.NoSeekPenalty(path) == true ? null : ScenePlaces.MapOf(path, length);
                session.Post(() => {
                    if (mine != serial) return;
                    leadBusy = false;
                    leadMap = map;
                    leadNone = map == null;
                });
            });
            return 0;
        }
        if (leadMap?.For(target / 1000, LeadAfterSecs, LeadMostBytes) is not { } part) { leadBusy = false; return 0; }
        leadReadAt = target;
        behind(path, () => {
            bool ok = true;
            try { ScenePlaces.ReadInto(path, part.Start, (int)part.Length); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { ok = false; }
            session.Post(() => {
                if (mine != serial) return;
                leadBusy = false;
                // (The file can't be read now: nothing more is read ahead of it.)
                if (!ok) leadNone = true;
            });
        });
        return 0;
    }
}
