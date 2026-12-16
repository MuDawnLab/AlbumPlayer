using AlbumPlayer.Core;

namespace AlbumPlayer.Data;

/// <summary>A file looked at in a large view (최근 본 것): its path, and what was known of it then, so its tile can show
/// while its folder has not been read.</summary>
public sealed record ViewedRecord(string Path, MediaKind Kind, long Size, long ModifiedFt, long ViewedUtc);

/// <summary>A page of the album as it was left (이어 보기): the shuffle it had (0: sorted) and the file looked at last (""
/// for none). The page is <see cref="Place.ToStored"/>.</summary>
public sealed record ResumeRecord(string Place, int Seed, string File, long UsedUtc);

// What was looked at, kept on this computer only (format 10). Each list keeps no more than it is told: the oldest go.
public sealed partial class LibraryStore {
    public Task<(List<ViewedRecord> Viewed, List<ResumeRecord> Resume)> LoadWatched(VolumeTable? mounted = null) => db.Read(conn => {
        var paths = new PlaybackPaths(conn, mounted);
        var viewed = conn.Rows("SELECT path, kind, size, modified_ft, viewed_utc FROM viewed ORDER BY viewed_utc DESC",
            r => new ViewedRecord(paths.Resolve(r.GetString(0)) ?? "", (MediaKind)r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));
        var resume = conn.Rows("SELECT place, seed, file, used_utc FROM resume ORDER BY used_utc DESC",
            r => new ResumeRecord(PlaybackPaths.Page(r.GetString(0), paths.Resolve) ?? "", r.GetInt32(1), paths.Resolve(r.GetString(2)) ?? "", r.GetInt64(3)));
        viewed.RemoveAll(row => row.Path.Length == 0);
        resume.RemoveAll(row => row.Place.Length == 0);
        return (viewed, resume);
    });

    /// <summary>This file was looked at now: first in the list, and only the newest <paramref name="keep"/> stay.</summary>
    public Task NoteViewed(ViewedRecord viewed, int keep, VolumeTable? mounted = null) => db.Write(conn => {
        viewed = viewed with { Path = PlaybackPaths.Bind(viewed.Path, mounted) };
        conn.Exec("INSERT INTO viewed(path, kind, size, modified_ft, viewed_utc) VALUES($p, $k, $s, $m, $t) " +
            "ON CONFLICT(path) DO UPDATE SET path=excluded.path, kind=excluded.kind, size=excluded.size, modified_ft=excluded.modified_ft, viewed_utc=excluded.viewed_utc",
            ("$p", viewed.Path), ("$k", (int)viewed.Kind), ("$s", viewed.Size), ("$m", viewed.ModifiedFt), ("$t", viewed.ViewedUtc));
        conn.Exec("DELETE FROM viewed WHERE path NOT IN (SELECT path FROM viewed ORDER BY viewed_utc DESC LIMIT $n)", ("$n", Math.Max(0, keep)));
    });

    /// <summary>How a page was left; only the <paramref name="keep"/> used last stay.</summary>
    public Task NoteResume(ResumeRecord resume, int keep, VolumeTable? mounted = null) => db.Write(conn => {
        resume = resume with {
            Place = PlaybackPaths.Page(resume.Place, p => PlaybackPaths.Bind(p, mounted))!,
            File = PlaybackPaths.Bind(resume.File, mounted)
        };
        conn.Exec("INSERT INTO resume(place, seed, file, used_utc) VALUES($p, $s, $f, $t) " +
            "ON CONFLICT(place) DO UPDATE SET place=excluded.place, seed=excluded.seed, file=excluded.file, used_utc=excluded.used_utc",
            ("$p", resume.Place), ("$s", resume.Seed), ("$f", resume.File), ("$t", resume.UsedUtc));
        conn.Exec("DELETE FROM resume WHERE place NOT IN (SELECT place FROM resume ORDER BY used_utc DESC LIMIT $n)", ("$n", Math.Max(0, keep)));
    });

    /// <summary>[최근 본 것 지우기]: the files looked at and, for every page, the file looked at last go; the shuffles of the pages stay
    /// (they say nothing of what was looked at).</summary>
    public Task ForgetViewed() => db.Write(conn => {
        conn.Exec("DELETE FROM viewed");
        conn.Exec("UPDATE resume SET file='' WHERE file<>''");
        conn.Exec("DELETE FROM resume WHERE seed=0 AND file=''");
    });

    /// <summary>The longest lists are cut to these numbers (after the numbers were made smaller).</summary>
    public Task KeepWatched(int viewed, int resume) => db.Write(conn => {
        conn.Exec("DELETE FROM viewed WHERE path NOT IN (SELECT path FROM viewed ORDER BY viewed_utc DESC LIMIT $n)", ("$n", Math.Max(0, viewed)));
        conn.Exec("DELETE FROM resume WHERE place NOT IN (SELECT place FROM resume ORDER BY used_utc DESC LIMIT $n)", ("$n", Math.Max(0, resume)));
    });

    /// <summary>Remembered per-video audio sync delays in seconds (format 11).</summary>
    public Task<List<(string Path, double DelaySec)>> LoadAudioSync(VolumeTable? mounted = null) => db.Read(conn => {
        var paths = new PlaybackPaths(conn, mounted);
        var rows = conn.Rows("SELECT path, delay_sec FROM audio_sync", r => (paths.Resolve(r.GetString(0)) ?? "", r.GetDouble(1)));
        rows.RemoveAll(row => row.Item1.Length == 0);
        return rows;
    });

    /// <summary>Saves a non-zero audio sync delay for a video path, or deletes the record when reset to 0.</summary>
    public Task SetAudioSync(string path, double delaySec, long updatedUtc, VolumeTable? mounted = null) => db.Write(conn => {
        path = PlaybackPaths.Bind(path, mounted);
        if (Math.Abs(delaySec) < 0.0005)
            conn.Exec("DELETE FROM audio_sync WHERE path = $p", ("$p", path));
        else
            conn.Exec("INSERT INTO audio_sync(path, delay_sec, updated_utc) VALUES($p, $d, $t) " +
                "ON CONFLICT(path) DO UPDATE SET path=excluded.path, delay_sec=excluded.delay_sec, updated_utc=excluded.updated_utc",
                ("$p", path), ("$d", delaySec), ("$t", updatedUtc));
    });
}
