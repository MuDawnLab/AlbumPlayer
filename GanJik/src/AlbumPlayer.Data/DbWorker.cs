using System.Collections.Concurrent;
using System.Globalization;
using AlbumPlayer.Core;
using Microsoft.Data.Sqlite;

namespace AlbumPlayer.Data;

public enum DbOpenState {
    /// <summary>Open, tables in place.</summary>
    Ready,
    /// <summary>Made by a newer GanJik: opened read only, so an older program can't damage it.</summary>
    ReadOnlyNewer,
    /// <summary>Could not be opened. Reads and writes fail; the program carries on with first values.</summary>
    Failed,
    /// <summary>Only ever an answer from the "prepare" step, never a state a store stays in: a database is in the
    /// way that this program did not make (the lab prototype left one under the same name). The worker moves
    /// it aside under another name, with everything it holds, and starts a fresh file.</summary>
    NotOurs,
}

public sealed class RecordsClosedException(string what) : InvalidOperationException(what);

/// <summary>The records are of an older format, and the copy that is kept of them before they are upgraded could not be made.
/// Nothing was changed, and nothing is left of the copy.</summary>
/// <param name="drive">Where it should have gone ("C:").</param>
/// <param name="size">How big the copy is.</param>
/// <param name="free">The room there is now; -1 when that can't be told.</param>
/// <param name="noRoom">It did not fit.</param>
public sealed class RecordsCopyException(string drive, long size, long free, bool noRoom, Exception why) : IOException("The copy of the records before the upgrade could not be made: " + why.Message, why) {
    public string Drive => drive;
    public long Size => size;
    public long Free => free;
    public bool NoRoom => noRoom;
}

/// <summary>
/// One thread that owns one SQLite file. Everything that reads or writes the file is queued here and done in
/// order, with the connection kept open. Callers get a Task back and never wait on this thread; the screen thread
/// in particular only ever awaits.
///
/// Writes are WAL with synchronous=NORMAL (a crash of the app loses nothing). A write marked durable is flushed
/// with synchronous=FULL before it returns, so it also survives a power cut: steps of the file-work journal and
/// records the person made by hand (saving a cover, changing a tag).
/// </summary>
public sealed class DbWorker {
    /// <summary>
    /// How paths and names are compared inside the records: the way Windows compares file names, without regard
    /// to case for every alphabet. (SQLite's own NOCASE folds only A to Z, so "Été.jpg" and "été.jpg" would be one
    /// file to the program and two to the records.) Every connection registers it; a file using it can't be
    /// queried through a connection that does not.
    /// </summary>
    public const string NamesCollation = "WINNAME";

    readonly string path;
    readonly Func<SqliteConnection, DbOpenState> prepare;
    readonly BlockingCollection<Action<SqliteConnection?>> queue = new(new ConcurrentQueue<Action<SqliteConnection?>>());
    readonly TaskCompletionSource<DbOpenState> opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread thread;
    readonly bool remakeIfDamaged;
    DbOpenState state = DbOpenState.Failed;

    /// <param name="prepare">Runs once on the worker thread right after the file is opened. It first looks whether
    /// the file is ours (changing nothing), then turns on write-ahead logging (<see cref="UseWal"/>) and makes or
    /// upgrades the tables, and says what state the file is in.</param>
    /// <param name="remakeIfDamaged">True only for a file that holds nothing that can't be made again (the cache).</param>
    public DbWorker(string path, string threadName, Func<SqliteConnection, DbOpenState> prepare, bool remakeIfDamaged = false) {
        this.path = path;
        this.prepare = prepare;
        this.remakeIfDamaged = remakeIfDamaged;
        thread = new Thread(Run) { IsBackground = true, Name = threadName };
        thread.Start();
    }

    public string FilePath => path;
    /// <summary>Why the file could not be opened; null when it was (or is still being opened).</summary>
    public Exception? Problem { get; private set; }
    /// <summary>Completes when the file has been opened (or could not be).</summary>
    public Task<DbOpenState> Opened => opened.Task;
    /// <summary>Completes when the thread has finished everything queued and closed the file.</summary>
    public Task Closed => closed.Task;

    /// <summary>
    /// Opens the file without changing anything in it: whether it is ours is looked at first. Throws for a file
    /// that is not a database at all.
    /// </summary>
    public static SqliteConnection Open(string path, bool readOnly = false) {
        IoGuard.AssertOffUi();
        if (!readOnly) {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        }
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate, Pooling = false,
        }.ToString());
        try {
            conn.Open();
            conn.CreateCollation(NamesCollation, (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            conn.Exec("PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000; PRAGMA temp_store=MEMORY;" +
                (readOnly ? " PRAGMA query_only=ON;" : " PRAGMA synchronous=NORMAL;"));
            // The first statement that reads the file: one that is not a database is found out here.
            conn.Long("PRAGMA schema_version");
            return conn;
        } catch (Exception) {
            // Let go of the file before failing, or it stays locked (and a damaged cache could not be deleted and made again).
            conn.Dispose();
            throw;
        }
    }

    /// <summary>Write-ahead logging, turned on by "prepare" once the file is known to be ours and writable.</summary>
    public static void UseWal(SqliteConnection conn) => conn.Exec("PRAGMA journal_mode=WAL;");

    void Run() {
        SqliteConnection? conn = null;
        for (int attempt = 0; ; attempt++) {
            try {
                conn = Open(path);
                state = prepare(conn);
                if (state == DbOpenState.NotOurs) {
                    var theirs = conn;
                    conn = null;
                    if (attempt == 0 && SetAside(theirs)) continue;
                    ErrorLog.Note("Could not open " + Path.GetFileName(path), "a file that is not ours is in the way and could not be moved aside");
                    state = DbOpenState.Failed;
                } else if (state == DbOpenState.ReadOnlyNewer) {
                    // Opened again so that SQLite itself refuses every change, whoever asks.
                    conn.Dispose();
                    conn = null;
                    conn = Open(path, readOnly: true);
                }
                break;
            } catch (Exception problem) {
                try { conn?.Dispose(); } catch (Exception) { }
                conn = null;
                // A file that can be made again and can't be read is thrown away once and started afresh.
                if (remakeIfDamaged && attempt == 0 && problem is SqliteException) {
                    ErrorLog.Note("Started afresh: " + Path.GetFileName(path), problem.Message);
                    foreach (string file in new[] { path, path + "-wal", path + "-shm" }) {
                        try { File.Delete(file); } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
                    }
                    continue;
                }
                ErrorLog.Serious("Could not open " + Path.GetFileName(path), problem);
                Problem = problem;
                state = DbOpenState.Failed;
                break;
            }
        }
        opened.TrySetResult(state);
        foreach (var job in queue.GetConsumingEnumerable()) job(conn);
        try {
            if (conn != null) {
                // Folds the write-ahead file back in, so only the one file is left when the program is closed.
                if (state == DbOpenState.Ready) { try { conn.Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch (Exception quiet) { ErrorLog.Quiet(quiet); } }
                conn.Dispose();
            }
        } catch (Exception quiet) { ErrorLog.Quiet(quiet); }
        closed.TrySetResult();
    }

    // Moves a file that is not ours out of the way with everything it holds: "library.sqlite" becomes
    // "library.sqlite.not-ours-20261129-001530". Nothing is deleted. If the other program's latest changes can't
    // first be folded into its one file, the file is left exactly where it is and the store stays closed: a main
    // file moved without its side file would lose them, and a side file left behind could damage the new file.
    bool SetAside(SqliteConnection theirs) {
        try {
            try { theirs.Exec("PRAGMA wal_checkpoint(TRUNCATE);"); } catch (SqliteException) { }
            theirs.Dispose();
            var wal = new FileInfo(path + "-wal");
            if (wal.Exists && wal.Length > 0) return false;
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            File.Move(path, path + ".not-ours-" + stamp);
            // What may be left beside it now is empty; it must not sit beside the new file.
            foreach (string suffix in new[] { "-wal", "-shm" }) {
                try { File.Delete(path + suffix); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            ErrorLog.Note("Set aside " + Path.GetFileName(path), "it was not made by this program; kept as " + Path.GetFileName(path) + ".not-ours-" + stamp);
            return !File.Exists(path + "-wal");
        } catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) {
            ErrorLog.Quiet(problem);
            try { theirs.Dispose(); } catch (Exception) { }
            return false;
        }
    }

    /// <summary>Reads on the worker thread.</summary>
    public Task<T> Read<T>(Func<SqliteConnection, T> work) {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(done, conn => {
            if (conn == null) throw new RecordsClosedException(Path.GetFileName(path) + " is not open");
            return work(conn);
        });
        return done.Task;
    }

    /// <summary>Writes in one transaction on the worker thread: all of it happens or none of it.</summary>
    public Task<T> Write<T>(Func<SqliteConnection, T> work, bool durable = false) {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue(done, conn => {
            if (conn == null) throw new RecordsClosedException(Path.GetFileName(path) + " is not open");
            if (state != DbOpenState.Ready) throw new RecordsClosedException(Path.GetFileName(path) + " is read only (made by a newer version)");
            if (durable) conn.Exec("PRAGMA synchronous=FULL;");
            try {
                using var tx = conn.BeginTransaction(deferred: false);
                T result = work(conn);
                tx.Commit();
                return result;
            } finally {
                if (durable) conn.Exec("PRAGMA synchronous=NORMAL;");
            }
        });
        return done.Task;
    }

    public Task Write(Action<SqliteConnection> work, bool durable = false) =>
        Write(conn => { work(conn); return true; }, durable);

    void Queue<T>(TaskCompletionSource<T> done, Func<SqliteConnection?, T> work) {
        try {
            queue.Add(conn => {
                try { done.TrySetResult(work(conn)); } catch (Exception problem) { done.TrySetException(problem); }
            });
        } catch (InvalidOperationException) {
            done.TrySetException(new RecordsClosedException(Path.GetFileName(path) + " was closed"));
        }
    }

    /// <summary>No more work is taken; what is queued is finished, then the file is closed. Returns at once:
    /// await <see cref="Closed"/> (never on the screen thread) to know when.</summary>
    public void Close() {
        try { queue.CompleteAdding(); } catch (ObjectDisposedException) { }
    }
}

/// <summary>Short ways to run SQL. Parameters are (name, value) pairs; null becomes NULL.</summary>
public static class Sql {
    public static int Exec(this SqliteConnection conn, string sql, params (string Name, object? Value)[] args) {
        using var cmd = Command(conn, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static long Insert(this SqliteConnection conn, string sql, params (string Name, object? Value)[] args) {
        using var cmd = Command(conn, sql + "; SELECT last_insert_rowid();", args);
        return (long)cmd.ExecuteScalar()!;
    }

    public static long Long(this SqliteConnection conn, string sql, params (string Name, object? Value)[] args) {
        using var cmd = Command(conn, sql, args);
        object? value = cmd.ExecuteScalar();
        return value is null or DBNull ? 0 : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    public static string? Text(this SqliteConnection conn, string sql, params (string Name, object? Value)[] args) {
        using var cmd = Command(conn, sql, args);
        object? value = cmd.ExecuteScalar();
        return value is null or DBNull ? null : (string)value;
    }

    public static List<T> Rows<T>(this SqliteConnection conn, string sql, Func<SqliteDataReader, T> read,
        params (string Name, object? Value)[] args) {
        using var cmd = Command(conn, sql, args);
        using var reader = cmd.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(read(reader));
        return rows;
    }

    static SqliteCommand Command(SqliteConnection conn, string sql, (string Name, object? Value)[] args) {
        var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static long? NullLong(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
    public static double? NullDouble(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
    public static byte[]? NullBytes(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : (byte[])r.GetValue(i);

    /// <summary>How many tables of its own a file has (not SQLite's bookkeeping tables).</summary>
    public static long OwnTables(this SqliteConnection conn) =>
        conn.Long("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'");
}
