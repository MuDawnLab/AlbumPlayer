using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AlbumPlayer.Core;
using static AlbumPlayer.Media.Mpv.MpvNative;

namespace AlbumPlayer.Media.Mpv;

/// <summary>How one player is set up before it starts.</summary>
public sealed class MpvSetup {
    /// <summary>The window mpv draws in (our video area); 0 for a player without a window.</summary>
    public nint Window { get; init; }
    /// <summary>Extra options, laid over the usual ones ("vo" → "null").</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Options { get; init; } = [];
    /// <summary>A name for the worker thread and for errors.txt.</summary>
    public string Name { get; init; } = "player";
    /// <summary>For looking into a problem: every line mpv logs at this level ("v") goes here instead of only
    /// its errors to errors.txt. Called on the worker.</summary>
    public Action<string>? Log { get; init; }
    public bool RequireOptions { get; init; }
    public string LogLevel { get; init; } = "error";
    /// <summary>Run on the worker before the player is made (what the player reads when it starts is put in place).</summary>
    public Action? Before { get; init; }
}

/// <summary>What a player tells whoever drives it. Every call comes on the player's own worker thread.</summary>
public interface IMpvListener {
    /// <summary>The player is ready (or could not start: then nothing else follows).</summary>
    void Started(bool ok, string problem);
    /// <summary>An observed property changed. Null while mpv has no value for it.</summary>
    void Property(string name, object? value);
    void StartFile(long entryId);
    void FileLoaded();
    void EndFile(long entryId, int reason, int error);
    void VideoReconfig();
    /// <summary>A jump began (any seek, also the player's own when a video starts over).</summary>
    void Seek() { }
    void PlaybackRestart();
    /// <summary>Called after every batch of work and events: the place to redraw what changed. Returns how many
    /// milliseconds the worker may sleep before it must be called again (-1: until something happens).</summary>
    int Idle();
    /// <summary>The player is about to be stopped; mpv still answers. The place to let go of what must go before it.</summary>
    void Closing() { }
    /// <summary>The player has stopped and its handle is gone. Last call.</summary>
    void Ended();
}

/// <summary>
/// One mpv player and the one thread that talks to it (design 6.1). Nobody else calls libmpv, and the screen
/// thread in particular never does: it hands work to this thread with <see cref="Post"/> and returns at once.
/// The worker sleeps until either mpv has news (its wake-up callback) or work was posted, both through one signal,
/// so a paused player still takes a mouse click or "close" right away.
/// Everything sent to mpv is asynchronous, and each request carries its own number so its answer is matched to it.
/// </summary>
public sealed unsafe class MpvSession {
    readonly MpvSetup setup;
    readonly IMpvListener listener;
    readonly ConcurrentQueue<Action> work = new();
    readonly AutoResetEvent signal = new(false);
    readonly Dictionary<ulong, Action<int, object?>> replies = new();
    readonly List<string> observed = [""];   // index = the number the property was observed with (0 is never used)
    readonly TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread thread;
    nint handle;
    GCHandle self;
    ulong nextReply = 1000;
    int workerId;
    volatile bool ending;

    /// <summary>Completes when mpv has been shut down and its window is gone (also when it never started).</summary>
    public Task Ended => ended.Task;

    /// <summary>True on the worker thread: the only place the calls below may be made from.</summary>
    public bool OnWorker => Environment.CurrentManagedThreadId == workerId;

    public bool Alive => handle != 0 && !ending;

    public MpvSession(MpvSetup setup, IMpvListener listener) {
        this.setup = setup;
        this.listener = listener;
        thread = new Thread(Run) { IsBackground = true, Name = "GanJik " + setup.Name };
        MpvSessions.Add(this);
    }

    public void Start() => thread.Start();

    /// <summary>Hands work to the worker and returns at once. Work posted after the end is dropped.</summary>
    public void Post(Action action) {
        if (ending && handle == 0) return;
        work.Enqueue(action);
        signal.Set();
    }

    /// <summary>Wakes the worker so <see cref="IMpvListener.Idle"/> runs again (something to draw changed).</summary>
    public void Wake() => signal.Set();

    /// <summary>Asks the player to stop. <see cref="Ended"/> completes when it has; nobody needs to wait for it.</summary>
    public void Shutdown() {
        ending = true;
        signal.Set();
    }

    // ----- the worker -----

    void Run() {
        workerId = Environment.CurrentManagedThreadId;
        bool ok = false;
        string problem = "";
        try { ok = Open(out problem); } catch (Exception failed) { problem = failed.Message; ErrorLog.Quiet(failed); }
        Safely(() => listener.Started(ok, problem));
        if (ok) {
            int wait = 0;
            while (!ending) {
                if (wait != 0) signal.WaitOne(wait < 0 ? Timeout.Infinite : wait);
                if (ending) break;
                while (work.TryDequeue(out var action)) Safely(action);
                Drain();
                wait = 0;
                Safely(() => wait = listener.Idle());
                // Work that arrived while drawing is taken before sleeping.
                if (!work.IsEmpty) wait = 0;
            }
        }
        Close();
        Safely(listener.Ended);
        MpvSessions.Remove(this);
        ended.TrySetResult();
    }

    static void Safely(Action action) {
        try { action(); } catch (Exception problem) { ErrorLog.Quiet(problem); }
    }

    bool Open(out string problem) {
        problem = "";
        if (!MpvLibrary.EnsureLoaded()) { problem = "libmpv-2.dll was not found"; return false; }
        if (setup.Before != null) Safely(setup.Before);
        handle = mpv_create();
        if (handle == 0) { problem = "mpv could not be created"; return false; }
        var options = new List<KeyValuePair<string, string>>();
        if (setup.Window != 0) options.Add(new("wid", ((long)setup.Window).ToString(CultureInfo.InvariantCulture)));
        options.AddRange(Usual);
        options.AddRange(setup.Options);
        int requiredStart = options.Count - setup.Options.Count;
        int index = 0;
        foreach (var (name, value) in options) {
            bool required = setup.RequireOptions && index++ >= requiredStart;
            int result = SetOption(name, value);
            if (required && result < 0) {
                problem = "Unsupported playback option: " + name;
                mpv_terminate_destroy(handle);
                handle = 0;
                return false;
            }
            // An option this build does not know is left out; the player still starts.
            if (result < 0) ErrorLog.Note("mpv option", name + "=" + value + ": " + ErrorText(result));
        }
        int started = mpv_initialize(handle);
        if (started < 0) {
            problem = "mpv could not start: " + ErrorText(started);
            mpv_terminate_destroy(handle);
            handle = 0;
            return false;
        }
        self = GCHandle.Alloc(this);
        mpv_set_wakeup_callback(handle, &Woken, (void*)GCHandle.ToIntPtr(self));
        using var text = new Strings();
        // Moving pictures mpv can't read itself are handed to it by the program (see MovingPicture).
        int added = mpv_stream_cb_add_ro(handle, text.Add(MovingPicture.Protocol), null, &MovingPicture.OpenStream);
        if (added < 0) ErrorLog.Note("mpv", "our own address could not be added: " + ErrorText(added));
        mpv_request_log_messages(handle, text.Add(setup.LogLevel));
        return true;
    }

    // Design 6.1: the lab build's list, with what must not differ from the old app (hr-seek, keep-open, loop-file,
    // sub-auto) taken from the old app, and force-window so the video window stays between files.
    static readonly KeyValuePair<string, string>[] Usual = [
        new("config", "no"), new("terminal", "no"), new("osc", "no"), new("ytdl", "no"),
        new("input-default-bindings", "no"), new("input-vo-keyboard", "no"), new("input-cursor", "no"),
        new("cursor-autohide", "no"), new("osd-level", "0"), new("osd-bar", "no"),
        new("load-scripts", "no"), new("load-stats-overlay", "no"), new("load-console", "no"), new("load-commands", "no"),
        new("load-select", "no"), new("load-positioning", "no"), new("load-auto-profiles", "no"), new("load-context-menu", "no"),
        new("vo", "gpu-next"), new("gpu-context", "d3d11"), new("hwdec", "auto-safe"),
        new("hr-seek", "yes"), new("keep-open", "no"), new("idle", "yes"), new("loop-file", "inf"),
        new("image-display-duration", "inf"), new("background-color", "#000000"), new("force-window", "yes"),
        new("audio-display", "no"), new("sub-auto", "no"), new("window-dragging", "no"), new("input-builtin-dragging", "no"),
        new("screenshot-sw", "no"), new("keepaspect", "yes"),
        // Whenever mpv changes a picture's size or layout in software, it does so with its own old scaler, not with
        // zimg: with zimg, one real file (3840x2160, 60 scenes a second, AV1) ended the whole program when the
        // second player drew a small scene of it ("Assertion failed ... repack.c line 887"; measured at step 3 with
        // `AlbumPlayer.Checks mpvscene`: with this option every size and every exact scene came, without it the second
        // request ended the program, hardware decoding on or off).
        new("sws-allow-zimg", "no"),
    ];

    int SetOption(string name, string value) {
        using var text = new Strings();
        return mpv_set_option_string(handle, text.Add(name), text.Add(value));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void Woken(void* data) {
        // Called by mpv on one of its own threads: nothing but the signal is touched here.
        try {
            if (GCHandle.FromIntPtr((nint)data).Target is MpvSession session) session.signal.Set();
        } catch (Exception) { }
    }

    void Drain() {
        while (handle != 0) {
            Event* e = mpv_wait_event(handle, 0);
            if (e == null || e->Id == EventNone) return;
            try { Handle(e); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        }
    }

    void Handle(Event* e) {
        switch (e->Id) {
            case EventPropertyChange: {
                var p = (EventProperty*)e->Data;
                int index = (int)e->ReplyUserdata;
                string name = index > 0 && index < observed.Count ? observed[index] : Text(p->Name);
                listener.Property(name, p->Format == FormatNode ? Value((Node*)p->Data) : null);
                break;
            }
            case EventCommandReply: {
                if (!replies.Remove(e->ReplyUserdata, out var reply)) break;
                reply(e->Error, e->Error >= 0 && e->Data != null ? Value((Node*)e->Data) : null);
                break;
            }
            case EventGetPropertyReply: {
                if (!replies.Remove(e->ReplyUserdata, out var reply)) break;
                var p = (EventProperty*)e->Data;
                reply(e->Error, e->Error >= 0 && p != null && p->Format == FormatNode ? Value((Node*)p->Data) : null);
                break;
            }
            case EventSetPropertyReply:
                if (replies.Remove(e->ReplyUserdata, out var done)) done(e->Error, null);
                break;
            case EventStart: listener.StartFile(e->Data == null ? 0 : ((EventStartFile*)e->Data)->PlaylistEntryId); break;
            case EventFileLoaded: listener.FileLoaded(); break;
            case EventEnd: {
                var end = (EventEndFile*)e->Data;
                if (end != null) listener.EndFile(end->PlaylistEntryId, end->Reason, end->Error);
                break;
            }
            case EventVideoReconfig: listener.VideoReconfig(); break;
            case EventSeek: listener.Seek(); break;
            case EventPlaybackRestart: listener.PlaybackRestart(); break;
            case EventLog: {
                var log = (EventLogMessage*)e->Data;
                if (log == null) break;
                string line = (Text(log->Prefix) + ": " + Text(log->Text)).Trim();
                if (setup.Log != null) setup.Log(line); else ErrorLog.Note("mpv " + setup.Name, line);
                break;
            }
            case EventShutdown: ending = true; break;
        }
    }

    void Close() {
        nint ctx = handle;
        if (ctx == 0) return;
        // The callback is cut first, then the core is stopped. Stopping tears down mpv's own window, which talks to
        // the thread of the window it sits in: that thread (the screen thread) keeps handling messages meanwhile,
        // because it never waits for this.
        Safely(listener.Closing);
        mpv_set_wakeup_callback(ctx, null, null);
        handle = 0;
        replies.Clear();
        try { mpv_terminate_destroy(ctx); } catch (Exception problem) { ErrorLog.Quiet(problem); }
        if (self.IsAllocated) self.Free();
        while (work.TryDequeue(out _)) { }
    }

    // ----- what the worker sends (worker thread only) -----

    void AssertWorker([CallerMemberName] string member = "") {
        if (!OnWorker) throw new InvalidOperationException("MpvSession." + member + " must be called on the player's worker");
    }

    /// <summary>Sends a command without waiting. A failure is written to errors.txt.</summary>
    public void Command(params ReadOnlySpan<string> args) {
        string first = args.Length > 0 ? args[0] : "";
        Send(args, (error, _) => { if (error < 0 && !Quiet(first)) ErrorLog.Note("mpv command", first + ": " + ErrorText(error)); });
    }

    // Commands that fail as a matter of course (stepping at the very end, an overlay that is already gone).
    static bool Quiet(string command) => command is "frame-step" or "frame-back-step" or "overlay-remove" or "seek" or "sub-remove";

    /// <summary>Sends a command; <paramref name="reply"/> gets its error code (negative: failed) and its result,
    /// later, on the worker.</summary>
    public void Command(Action<int, object?> reply, params ReadOnlySpan<string> args) => Send(args, reply);

    void Send(ReadOnlySpan<string> args, Action<int, object?> reply) {
        AssertWorker();
        if (handle == 0) return;
        ulong id = nextReply++;
        using var text = new Strings();
        byte** list = text.List(args);
        replies[id] = reply;
        int sent = mpv_command_async(handle, id, list);
        if (sent < 0) { replies.Remove(id); reply(sent, null); }
    }

    public void Set(string name, string value) {
        AssertWorker();
        if (handle == 0) return;
        using var text = new Strings();
        byte* data = text.Add(value);
        Sent(name, mpv_set_property_async(handle, Watch(name), text.Add(name), FormatString, &data));
    }

    public void Set(string name, double value) {
        AssertWorker();
        if (handle == 0) return;
        using var text = new Strings();
        Sent(name, mpv_set_property_async(handle, Watch(name), text.Add(name), FormatDouble, &value));
    }

    public void Set(string name, bool value) {
        AssertWorker();
        if (handle == 0) return;
        using var text = new Strings();
        int flag = value ? 1 : 0;
        Sent(name, mpv_set_property_async(handle, Watch(name), text.Add(name), FormatFlag, &flag));
    }

    ulong Watch(string name) {
        ulong id = nextReply++;
        replies[id] = (error, _) => { if (error < 0) ErrorLog.Note("mpv property", name + ": " + ErrorText(error)); };
        return id;
    }

    void Sent(string name, int result) {
        if (result >= 0) return;
        replies.Remove(nextReply - 1);
        ErrorLog.Note("mpv property", name + ": " + ErrorText(result));
    }

    /// <summary>Asks for a property's value; the answer comes later, on the worker (null: no value).</summary>
    public void Get(string name, Action<object?> reply) {
        AssertWorker();
        if (handle == 0) return;
        ulong id = nextReply++;
        using var text = new Strings();
        replies[id] = (_, value) => reply(value);
        if (mpv_get_property_async(handle, id, text.Add(name), FormatNode) < 0) { replies.Remove(id); reply(null); }
    }

    /// <summary>From now on <see cref="IMpvListener.Property"/> is told whenever this property changes.</summary>
    public void Observe(params ReadOnlySpan<string> names) {
        AssertWorker();
        if (handle == 0) return;
        foreach (string name in names) {
            using var text = new Strings();
            observed.Add(name);
            mpv_observe_property(handle, (ulong)(observed.Count - 1), text.Add(name), FormatNode);
        }
    }

    /// <summary>The software renderer of a player without a window (the seek-bar preview and the tile player).</summary>
    internal nint CreateSoftwareRenderer() {
        AssertWorker();
        if (handle == 0) return 0;
        using var text = new Strings();
        var parameters = stackalloc RenderParam[2];
        parameters[0] = new RenderParam { Type = RenderApiType, Data = text.Add("sw") };
        parameters[1] = default;
        return mpv_render_context_create(out nint render, handle, parameters) < 0 ? 0 : render;
    }
}

/// <summary>Every player that is alive, so closing the program can wait for all of them without the screen waiting.</summary>
public static class MpvSessions {
    static readonly Lock Gate = new();
    static readonly List<MpvSession> All = new();
    internal static void Add(MpvSession session) { lock (Gate) All.Add(session); }
    internal static void Remove(MpvSession session) { lock (Gate) All.Remove(session); }

    public static int AliveCount { get { lock (Gate) return All.Count; } }

    /// <summary>Asks every player to stop and completes when all have (or after the limit, written down).</summary>
    public static async Task ShutdownAll(int limitMs = 5000) {
        MpvSession[] all;
        lock (Gate) all = All.ToArray();
        foreach (var session in all) session.Shutdown();
        var ended = Task.WhenAll(all.Select(s => s.Ended));
        if (await Task.WhenAny(ended, Task.Delay(limitMs)).ConfigureAwait(false) != ended)
            ErrorLog.Note("Closing", "a player did not stop within " + limitMs + " ms");
    }
}
