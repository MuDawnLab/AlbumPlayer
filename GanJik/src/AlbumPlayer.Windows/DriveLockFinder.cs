using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using AlbumPlayer.Core;

namespace AlbumPlayer.Windows;

public enum DriveBlockerKind {
    ExplorerWindow,
    Process,
    NetworkShare,
    SystemProtected,
}

public enum CloseProcessResult {
    Closed,
    StillRunning,
    Protected,
    AccessDenied,
    Failed,
}

public enum DisconnectShareResult {
    Done,
    Cancelled,
    Failed,
}

/// <summary>One item that may be keeping an external drive from being ejected safely.</summary>
public sealed record DriveBlocker {
    public required DriveBlockerKind Kind { get; init; }
    /// <summary>Process name, share name(s), or empty for Explorer windows.</summary>
    public string Name { get; init; } = "";
    /// <summary>Folder path, executable path, or share detail.</summary>
    public string Detail { get; init; } = "";
    public int ProcessId { get; init; }
    /// <summary>When the process was started, read when it was found; null if Windows would not say.
    /// A process id can be handed to a new program once the old one ends, so close and kill check this first.</summary>
    public DateTime? ProcessStartTime { get; init; }
    public nint WindowHandle { get; init; }
    public bool CanClose { get; init; }
    public bool NeedsAdmin { get; init; }
    public int OpenFileCount { get; init; }
}

/// <summary>
/// Finds what is keeping an external drive from being ejected safely, without touching the drive itself:
/// 1) Recent Windows Kernel-PnP Event ID 225 records (exact vetoing PID/process from Windows).
/// 2) Open File Explorer windows showing a folder on the drive (via Shell.Application COM).
/// 3) Network shares (SMB) pointing to the drive or PID 4 (System) vetoes.
/// Native AOT safe (no reflection, no external NuGet dependencies).
/// </summary>
public static partial class DriveLockFinder {
    const uint WM_CLOSE = 0x0010;

    static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase) {
        "System", "Idle", "Registry", "Memory Compression",
        "smss", "csrss", "wininit", "services", "lsass", "lsaiso",
        "winlogon", "svchost", "dwm", "fontdrvhost", "explorer",
        "sihost", "ctfmon", "RuntimeBroker", "SearchIndexer",
        "MsMpEng", "NisSrv", "SecurityHealthService",
        "AlbumPlayer", "AlbumPlayer-Personal", "GanJik",
    };

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);

    public static bool IsProtectedProcess(int pid, string? name) {
        if (pid <= 4 || pid == Environment.ProcessId) return true;
        if (string.IsNullOrWhiteSpace(name)) return true;
        string clean = Path.GetFileNameWithoutExtension(name.Trim());
        return ProtectedNames.Contains(clean);
    }

    /// <summary>Collects blockers for the given drive letters (e.g. ["H"]) on a background thread.</summary>
    public static async Task<IReadOnlyList<DriveBlocker>> FindAsync(IReadOnlyList<string> letters, CancellationToken ct = default) {
        var cleanLetters = CleanLetters(letters);
        if (cleanLetters.Count == 0) return [];

        var eventTask = Task.Run(() => ReadKernelPnpEventsAsync(ct), ct);
        var explorerTask = Task.Run(() => FindExplorerWindowsAsync(cleanLetters, ct), ct);
        var smbTask = Task.Run(() => FindSmbSharesAsync(cleanLetters, ct), ct);

        await Task.WhenAll(eventTask, explorerTask, smbTask).ConfigureAwait(false);

        var (eventBlockers, kernelSystemVeto) = await eventTask.ConfigureAwait(false);
        var explorerBlockers = await explorerTask.ConfigureAwait(false);
        var (shareNames, openFiles) = await smbTask.ConfigureAwait(false);

        var result = new List<DriveBlocker>();
        result.AddRange(explorerBlockers);

        var seenPids = new HashSet<int>();
        foreach (var b in eventBlockers) {
            if (b.Kind == DriveBlockerKind.Process && seenPids.Add(b.ProcessId))
                result.Add(b);
        }

        if (kernelSystemVeto || shareNames.Count > 0 || openFiles.Count > 0) {
            string name = shareNames.Count > 0 ? string.Join(", ", shareNames) : "";
            string detail = openFiles.Count > 0 ? openFiles[0] : "";
            result.Add(new DriveBlocker {
                Kind = DriveBlockerKind.NetworkShare,
                Name = name,
                Detail = detail,
                OpenFileCount = openFiles.Count,
                CanClose = true,
                NeedsAdmin = true,
            });
        }

        foreach (var b in eventBlockers) {
            if (b.Kind == DriveBlockerKind.SystemProtected && seenPids.Add(b.ProcessId))
                result.Add(b);
        }

        return result;
    }

    /// <summary>Closes only the specific Explorer window (never kills explorer.exe).</summary>
    public static async Task<bool> CloseExplorerWindowAsync(nint hwnd, CancellationToken ct = default) {
        if (hwnd == 0) return false;
        if (!IsWindow(hwnd)) return true;
        if (!PostMessage(hwnd, WM_CLOSE, 0, 0)) return false;
        for (int i = 0; i < 15; i++) {
            await Task.Delay(100, ct).ConfigureAwait(false);
            if (!IsWindow(hwnd)) return true;
        }
        return !IsWindow(hwnd);
    }

    /// <summary>Politely asks a non-protected app process to close and waits up to 2 seconds.</summary>
    public static async Task<CloseProcessResult> TryCloseProcessAsync(DriveBlocker blocker, CancellationToken ct = default) {
        int pid = blocker.ProcessId;
        if (pid <= 4 || pid == Environment.ProcessId) return CloseProcessResult.Protected;
        Process proc;
        try { proc = Process.GetProcessById(pid); }
        catch (ArgumentException) { return CloseProcessResult.Closed; }
        catch { return CloseProcessResult.Failed; }

        using (proc) {
            try {
                if (proc.HasExited) return CloseProcessResult.Closed;
                // The program that was found has already ended and another one now has its id: leave that one alone.
                if (!SameProcess(proc, blocker)) return CloseProcessResult.Closed;
                if (IsProtectedProcess(pid, proc.ProcessName)) return CloseProcessResult.Protected;
                if (!proc.CloseMainWindow()) {
                    // Process has no main window (background/console app) — still running until user confirms force kill.
                    return proc.HasExited ? CloseProcessResult.Closed : CloseProcessResult.StillRunning;
                }
                for (int i = 0; i < 20; i++) {
                    await Task.Delay(100, ct).ConfigureAwait(false);
                    if (proc.HasExited) return CloseProcessResult.Closed;
                }
                return proc.HasExited ? CloseProcessResult.Closed : CloseProcessResult.StillRunning;
            } catch (System.ComponentModel.Win32Exception) {
                return CloseProcessResult.AccessDenied;
            } catch (InvalidOperationException) {
                return CloseProcessResult.Closed;
            } catch (OperationCanceledException) {
                throw;
            } catch {
                return CloseProcessResult.Failed;
            }
        }
    }

    /// <summary>Force-terminates a non-protected app process after explicit user confirmation.</summary>
    public static CloseProcessResult ForceKillProcess(DriveBlocker blocker) {
        int pid = blocker.ProcessId;
        if (pid <= 4 || pid == Environment.ProcessId) return CloseProcessResult.Protected;
        Process proc;
        try { proc = Process.GetProcessById(pid); }
        catch (ArgumentException) { return CloseProcessResult.Closed; }
        catch { return CloseProcessResult.Failed; }

        using (proc) {
            try {
                if (proc.HasExited) return CloseProcessResult.Closed;
                // The program that was found has already ended and another one now has its id: leave that one alone.
                if (!SameProcess(proc, blocker)) return CloseProcessResult.Closed;
                if (IsProtectedProcess(pid, proc.ProcessName)) return CloseProcessResult.Protected;
                proc.Kill(entireProcessTree: false);
                proc.WaitForExit(1500);
                return proc.HasExited ? CloseProcessResult.Closed : CloseProcessResult.Failed;
            } catch (System.ComponentModel.Win32Exception) {
                return CloseProcessResult.AccessDenied;
            } catch (InvalidOperationException) {
                return CloseProcessResult.Closed;
            } catch {
                return CloseProcessResult.Failed;
            }
        }
    }

    /// <summary>
    /// Whether the running process with this id is still the one that was found: same start time when it was known,
    /// otherwise the same program name.
    /// </summary>
    static bool SameProcess(Process proc, DriveBlocker blocker) {
        if (blocker.ProcessStartTime is { } started) {
            DateTime now;
            try { now = proc.StartTime; } catch { return false; }
            return now == started;
        }
        return string.Equals(proc.ProcessName, blocker.Name, StringComparison.OrdinalIgnoreCase);
    }

    static DateTime? StartTimeOf(Process proc) {
        try { return proc.StartTime; } catch { return null; }
    }

    /// <summary>
    /// Prompts once for administrator rights (UAC) and closes open SMB files/sessions targeting the given drive letters.
    /// </summary>
    public static async Task<DisconnectShareResult> DisconnectNetworkSharesAsync(IReadOnlyList<string> letters, CancellationToken ct = default) {
        var cleanLetters = CleanLetters(letters);
        if (cleanLetters.Count == 0) return DisconnectShareResult.Failed;

        // Letters are strictly validated single ASCII letters (A-Z), safe to embed as literals.
        string prefixList = string.Join(", ", cleanLetters.Select(l => $"'{l}:'"));
        string script =
            $"$prefixes = @({prefixList})\n" +
            "$openFiles = @(Get-SmbOpenFile -ErrorAction SilentlyContinue | Where-Object {\n" +
            "    $p = $_.Path\n" +
            "    $p -and ($prefixes | Where-Object { $p.StartsWith($_, [System.StringComparison]::OrdinalIgnoreCase) })\n" +
            "})\n" +
            "$sessionIds = @($openFiles | Select-Object -ExpandProperty SessionId -Unique)\n" +
            "foreach ($f in $openFiles) { Close-SmbOpenFile -FileId $f.FileId -Force -ErrorAction SilentlyContinue }\n" +
            "foreach ($sid in $sessionIds) {\n" +
            "    $remaining = @(Get-SmbOpenFile -SessionId $sid -ErrorAction SilentlyContinue)\n" +
            "    if ($remaining.Count -eq 0) { Close-SmbSession -SessionId $sid -Force -ErrorAction SilentlyContinue }\n" +
            "}\n";

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        try {
            using var proc = Process.Start(psi);
            if (proc == null) return DisconnectShareResult.Failed;
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            return proc.ExitCode == 0 ? DisconnectShareResult.Done : DisconnectShareResult.Failed;
        } catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223) {
            return DisconnectShareResult.Cancelled;
        } catch (OperationCanceledException) {
            throw;
        } catch {
            return DisconnectShareResult.Failed;
        }
    }

    // ----- Path 1: Kernel-PnP Event ID 225 -----

    static async Task<(List<DriveBlocker> Blockers, bool KernelSystemVeto)> ReadKernelPnpEventsAsync(CancellationToken ct) {
        var blockers = new List<DriveBlocker>();
        bool kernelSystemVeto = false;
        string? xml = await RunCommandCaptureAsync(
            "wevtutil.exe",
            "qe System /q:\"*[System[(EventID=225)]]\" /c:5 /rd:true /f:xml",
            timeoutMs: 4000, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(xml)) return (blockers, false);

        try {
            var doc = XDocument.Parse("<Events>" + xml + "</Events>");
            var now = DateTimeOffset.UtcNow;
            var seenPids = new HashSet<int>();

            foreach (var ev in doc.Root?.Elements() ?? []) {
                if (!string.Equals(ev.Name.LocalName, "Event", StringComparison.OrdinalIgnoreCase)) continue;
                var sys = ev.Elements().FirstOrDefault(e => e.Name.LocalName == "System");
                var timeElem = sys?.Elements().FirstOrDefault(e => e.Name.LocalName == "TimeCreated");
                string? timeStr = timeElem?.Attribute("SystemTime")?.Value;
                if (timeStr == null || !DateTimeOffset.TryParse(timeStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var eventTime))
                    continue;

                double ageSec = (now - eventTime).TotalSeconds;
                if (ageSec > 20 || ageSec < -5) continue;

                var eventData = ev.Elements().FirstOrDefault(e => e.Name.LocalName == "EventData");
                if (eventData == null) continue;

                int pid = 0;
                string rawName = "";
                foreach (var data in eventData.Elements()) {
                    if (data.Name.LocalName != "Data") continue;
                    string? attr = data.Attribute("Name")?.Value;
                    if (string.Equals(attr, "ProcessId", StringComparison.OrdinalIgnoreCase)) {
                        int.TryParse(data.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);
                    } else if (string.Equals(attr, "ProcessName", StringComparison.OrdinalIgnoreCase)) {
                        rawName = data.Value.Trim();
                    }
                }

                bool isSystemOrKernel = pid == 4
                    || string.Equals(rawName, "System", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(rawName, "Kernel", StringComparison.OrdinalIgnoreCase);

                if (isSystemOrKernel) {
                    kernelSystemVeto = true;
                    if (seenPids.Add(4)) {
                        blockers.Add(new DriveBlocker {
                            Kind = DriveBlockerKind.SystemProtected,
                            Name = string.IsNullOrEmpty(rawName) ? "System" : rawName,
                            ProcessId = 4,
                            CanClose = false,
                        });
                    }
                    continue;
                }

                if (pid <= 0 || !seenPids.Add(pid)) continue;
                if (pid == Environment.ProcessId) continue;

                string procName = "";
                string exePath = rawName;
                bool alive = false;
                DateTime? startedAt = null;
                try {
                    using var proc = Process.GetProcessById(pid);
                    if (!proc.HasExited) {
                        alive = true;
                        procName = proc.ProcessName;
                        startedAt = StartTimeOf(proc);
                        try {
                            if (proc.MainModule?.FileName is { Length: > 0 } modPath) exePath = modPath;
                        } catch { }
                    }
                } catch { }

                if (!alive) continue;
                if (string.IsNullOrEmpty(procName)) {
                    procName = Path.GetFileNameWithoutExtension(rawName);
                }

                bool isProtected = IsProtectedProcess(pid, procName);
                // Explorer windows are handled individually by Path 2; don't show raw explorer.exe as killable.
                if (string.Equals(procName, "explorer", StringComparison.OrdinalIgnoreCase)) {
                    blockers.Add(new DriveBlocker {
                        Kind = DriveBlockerKind.SystemProtected,
                        Name = "explorer",
                        Detail = exePath,
                        ProcessId = pid,
                        CanClose = false,
                    });
                    continue;
                }

                blockers.Add(new DriveBlocker {
                    Kind = isProtected ? DriveBlockerKind.SystemProtected : DriveBlockerKind.Process,
                    Name = procName,
                    Detail = exePath,
                    ProcessId = pid,
                    ProcessStartTime = startedAt,
                    CanClose = !isProtected,
                });
            }
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
        }

        return (blockers, kernelSystemVeto);
    }

    // ----- Path 2: Open File Explorer windows -----

    static async Task<List<DriveBlocker>> FindExplorerWindowsAsync(List<string> letters, CancellationToken ct) {
        var found = new List<DriveBlocker>();
        const string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n" +
            "$shell = New-Object -ComObject Shell.Application\n" +
            "foreach ($w in $shell.Windows()) {\n" +
            "    try {\n" +
            "        $url = $w.LocationURL\n" +
            "        $hwnd = $w.HWND\n" +
            "        if ($url -and $url.StartsWith('file:', [System.StringComparison]::OrdinalIgnoreCase) -and $hwnd) {\n" +
            "            $path = ([System.Uri]$url).LocalPath\n" +
            "            Write-Output \"$hwnd`t$path\"\n" +
            "        }\n" +
            "    } catch {}\n" +
            "}\n";

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        string? output = await RunCommandCaptureAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            timeoutMs: 4000, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(output)) return found;

        var seenHwnds = new HashSet<nint>();
        foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
            int tab = line.IndexOf('\t');
            if (tab <= 0 || tab >= line.Length - 1) continue;
            if (!long.TryParse(line[..tab].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long rawHwnd) || rawHwnd == 0)
                continue;
            string path = line[(tab + 1)..].Trim();
            if (!MatchesAnyLetter(path, letters)) continue;
            nint hwnd = (nint)rawHwnd;
            if (!seenHwnds.Add(hwnd)) continue;
            found.Add(new DriveBlocker {
                Kind = DriveBlockerKind.ExplorerWindow,
                Detail = path,
                WindowHandle = hwnd,
                CanClose = true,
            });
        }
        return found;
    }

    // ----- Path 3: SMB Network Shares & Open Files -----

    static async Task<(List<string> ShareNames, List<string> OpenFiles)> FindSmbSharesAsync(List<string> letters, CancellationToken ct) {
        var shareNames = new List<string>();
        var openFiles = new List<string>();
        const string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8\n" +
            "try {\n" +
            "    Get-CimInstance Win32_Share -ErrorAction Stop | Where-Object { $_.Type -eq 0 -and $_.Path } | ForEach-Object {\n" +
            "        Write-Output (\"SHARE`t\" + $_.Name + \"`t\" + $_.Path)\n" +
            "    }\n" +
            "} catch {}\n" +
            "try {\n" +
            "    Get-SmbOpenFile -ErrorAction Stop | Where-Object { $_.Path } | ForEach-Object {\n" +
            "        Write-Output (\"OPEN`t\" + $_.Path)\n" +
            "    }\n" +
            "} catch {}\n";

        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        string? output = await RunCommandCaptureAsync(
            "powershell.exe",
            $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}",
            timeoutMs: 4000, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(output)) return (shareNames, openFiles);

        foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) {
            string[] parts = line.Split('\t');
            if (parts.Length >= 3 && parts[0] == "SHARE") {
                string name = parts[1].Trim();
                string path = parts[2].Trim();
                if (MatchesAnyLetter(path, letters) && name.Length > 0 && !shareNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                    shareNames.Add(name);
            } else if (parts.Length >= 2 && parts[0] == "OPEN") {
                string path = parts[1].Trim();
                if (MatchesAnyLetter(path, letters) && !openFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                    openFiles.Add(path);
            }
        }
        return (shareNames, openFiles);
    }

    // ----- Helpers -----

    static List<string> CleanLetters(IReadOnlyList<string> letters) {
        var list = new List<string>();
        foreach (string raw in letters) {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            char c = char.ToUpperInvariant(raw.Trim()[0]);
            if (char.IsAsciiLetter(c)) {
                string s = c.ToString();
                if (!list.Contains(s, StringComparer.OrdinalIgnoreCase)) list.Add(s);
            }
        }
        return list;
    }

    static bool MatchesAnyLetter(string path, List<string> letters) =>
        path.Length >= 2 && path[1] == ':' && letters.Contains(path[..1], StringComparer.OrdinalIgnoreCase);

    static async Task<string?> RunCommandCaptureAsync(string fileName, string arguments, int timeoutMs, CancellationToken ct) {
        var psi = new ProcessStartInfo {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        try {
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeoutMs);

            var outTask = proc.StandardOutput.ReadToEndAsync(linked.Token);
            var errTask = proc.StandardError.ReadToEndAsync(linked.Token);
            try {
                await proc.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
                return outTask.Result;
            } catch (OperationCanceledException) {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw;
                return null;
            }
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
            return null;
        }
    }
}
