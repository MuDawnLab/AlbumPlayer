using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

/// <summary>
/// Only one GanJik runs at a time (per place of records). A second start hands its file or folder to the one
/// already running through a named pipe and leaves; with nothing to hand over it just asks that one to come to
/// the front.
/// The names carry a short hash of the records folder, so a check running on its own records never meets the
/// person's GanJik.
/// </summary>
public sealed class SingleInstance : IDisposable {
    /// <summary>Fixed mutex name held by the normal (non-Store, default data folder) copy so Inno Setup can detect it.</summary>
    public const string SetupAppMutex = @"Local\AlbumPlayer.Running.v1";

    readonly Mutex guard;
    readonly Mutex? setupGuard;
    readonly string pipeName;
    readonly bool first;
    readonly CancellationTokenSource stop = new();

    /// <summary>The text sent when there is nothing to open: "show yourself".</summary>
    public const string ComeForward = "";

    public SingleInstance(string dataRoot, bool holdSetupMutex = false) {
        string suffix = Suffix(dataRoot);
        pipeName = "PyeongsaengAlbum.Open." + suffix;
        guard = new Mutex(false, MutexNameFor(dataRoot));
        // Asked by taking it, not by whether it exists: a copy that died without letting go must not block the next.
        try { first = guard.WaitOne(0); } catch (AbandonedMutexException) { first = true; }
        if (first && holdSetupMutex) {
            setupGuard = new Mutex(false, SetupAppMutex);
            try { setupGuard.WaitOne(0); } catch (AbandonedMutexException) { }
        }
    }

    public static string MutexNameFor(string dataRoot) => @"Local\PyeongsaengAlbum.App." + Suffix(dataRoot);

    public static string SuffixFor(string dataRoot) => Suffix(dataRoot);

    public bool IsFirst => first;
    internal string PipeName => pipeName;

    /// <summary>
    /// The Store's copy, bringing over the records of the copy from GitHub: takes that copy's "only one copy" lock for as
    /// long as it reads them, so that copy is not running and does not start meanwhile (a start then finds nobody to hand
    /// over to and ends quietly). Null when that copy is running now. The Store's copy runs with full trust, outside an
    /// app container, so the name is the very one that copy uses. Let go on the thread that took it (a lock of Windows
    /// belongs to its thread).
    /// </summary>
    public static IDisposable? HoldOther(string dataRoot) {
        var other = new Mutex(false, @"Local\PyeongsaengAlbum.App." + Suffix(dataRoot));
        bool held;
        // That copy ended without letting go (it was stopped, or Windows ended it): it is not running.
        try { held = other.WaitOne(0); } catch (AbandonedMutexException) { held = true; }
        if (held) return new Held(other);
        other.Dispose();
        return null;
    }

    sealed class Held(Mutex mutex) : IDisposable {
        public void Dispose() {
            try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
            mutex.Dispose();
        }
    }

    static string Suffix(string dataRoot) {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(dataRoot).TrimEnd('\\').ToUpperInvariant()));
        return Convert.ToHexString(hash, 0, 6);
    }

    /// <summary>
    /// The first copy listens on a thread of its own. <paramref name="received"/> is called on that thread with the
    /// path as text (or <see cref="ComeForward"/>); it must hand it on to the screen thread and return at once.
    /// </summary>
    public void Listen(Action<string> received) {
        if (!first) return;
        var thread = new Thread(() => ListenLoop(received)) { IsBackground = true, Name = "GanJik open requests" };
        thread.Start();
    }

    void ListenLoop(Action<string> received) {
        while (!stop.IsCancellationRequested) {
            try {
                using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.WaitForConnectionAsync(stop.Token).GetAwaiter().GetResult();
                // Whoever connected gets two seconds to say its line. A copy that connects and then stalls must not
                // keep every later start from being heard, nor keep this thread from ending when the program closes.
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                patience.CancelAfter(2000);
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                string? text = reader.ReadLineAsync(patience.Token).AsTask().GetAwaiter().GetResult();
                if (text != null && text.Length <= 32768) received(text);
            } catch (OperationCanceledException) {
                if (stop.IsCancellationRequested) return;
                // Only that one caller ran out of time: listen for the next.
            } catch (Exception problem) {
                ErrorLog.Quiet(problem);
                if (stop.Token.WaitHandle.WaitOne(500)) return;
            }
        }
    }

    /// <summary>From a second copy: hands the path to the first one. False when nobody answered in time.</summary>
    public bool Send(string pathOrComeForward, int timeoutMs = 3000) {
        IoGuard.AssertOffUi();
        try {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(timeoutMs);
            byte[] bytes = Encoding.UTF8.GetBytes(pathOrComeForward.ReplaceLineEndings(" ") + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            pipe.Flush();
            return true;
        } catch (Exception problem) when (problem is TimeoutException or IOException or UnauthorizedAccessException) {
            return false;
        }
    }

    public void Dispose() {
        stop.Cancel();
        if (first) { try { guard.ReleaseMutex(); } catch (ApplicationException) { } }
        guard.Dispose();
        if (setupGuard != null) {
            try { setupGuard.ReleaseMutex(); } catch (ApplicationException) { }
            setupGuard.Dispose();
        }
    }
}
