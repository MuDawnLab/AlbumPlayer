using AlbumPlayer.Windows;

namespace AlbumPlayer.Files;

/// <summary>User settings for pausing between files during large cross-drive transfers to let drives cool.</summary>
public sealed record CoolSettings(bool Enabled, double StartTempC, double TargetTempC, double TauMinutes, double RoomTempC = 25.0, double EqTempC = 60.0, double BaseGbPerMin = 6.0);

/// <summary>A planned cooling rest between two files, computed by Newton's law of cooling.</summary>
public sealed record CoolPlan(double Seconds, double CurrentC, double TargetC, bool Measured, string DriveRoot);

/// <summary>
/// Tracks drive heat across cross-drive transfers and computes cooling rest durations using Newton's law of cooling:
///   t = τ × ln((T_now − T_room) / (T_target − T_room))
///
/// When Windows exposes the drive's real temperature without administrator rights (e.g. internal NVMe/SATA drives),
/// that reading is used directly (also respecting the drive's own warning threshold if lower).
/// When the drive does not expose temperature without admin rights (most USB external HDDs), temperature is estimated
/// from active transfer time and transferred bytes using a lumped heating/cooling model:
///   - Idle cooling between files/batches: T ← T_room + (T − T_room) × e^(−Δt_idle / τ)
///   - Active heating during transfer:     T ← T_eq + (T − T_eq) × e^(−Δt_eff / τ_heat)
///     where T_eq = T_room + 35°C (60°C at 25°C room), τ_heat = 0.75 × τ (15 min when τ = 20 min), and
///     Δt_eff = 0.5 × Δt_active + 0.5 × (bytes / 6 GB/min), calibrated so ~30 min at ~100 MB/s (~180 GB) reaches ~55°C
///     and rests ~8 min to cool to 45°C.
/// </summary>
public sealed class DriveCooler {
    sealed class DriveState {
        public double EstTempC;
        public long LastTick;
        public long SkipUntilTick;
    }

    const double EquilibriumRiseC = 35.0; // T_eq = 25 + 35 = 60°C under sustained heavy I/O
    const double BaselineBytesPerMinute = 6.0 * 1024.0 * 1024.0 * 1024.0; // 6 GB/min ≈ 100 MB/s
    const long SkipGraceMs = 5 * 60 * 1000; // 5 minutes after user clicks [Resume now]

    readonly Lock gate = new();
    readonly Dictionary<string, DriveState> states = new(StringComparer.OrdinalIgnoreCase);

    public static double CoolingTarget(double target, double room, double trigger) => Math.Clamp(target, room + 2.0, trigger - 2.0);

    /// <summary>Newton's law of cooling: t = τ × ln((T_now − T_room) / (T_target − T_room)), in minutes.</summary>
    public static double NewtonRestMinutes(double currentC, double targetC, double roomC, double tauMinutes) {
        if (currentC <= targetC || targetC <= roomC || tauMinutes <= 0) return 0;
        return tauMinutes * Math.Log((currentC - roomC) / (targetC - roomC));
    }

    /// <summary>Extracts a normalized local drive root (e.g. "E:\"), or null for network/invalid paths.</summary>
    public static string? LocalRoot(string? path) {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path[4..];
        if (path.Length >= 2 && path[1] == ':' && char.IsAsciiLetter(path[0]))
            return char.ToUpperInvariant(path[0]) + @":\";
        return null;
    }

    /// <summary>
    /// Records a completed cross-drive file transfer and returns a <see cref="CoolPlan"/> if either drive should rest
    /// before the next file, or null if no rest is needed.
    /// </summary>
    public CoolPlan? RecordTransfer(
        string fromPath,
        string toFolder,
        long bytes,
        double elapsedMinutes,
        CoolSettings settings,
        Func<string, DriveTemp?> readTemp,
        long nowTick) {
        string? fromRoot = LocalRoot(fromPath), toRoot = LocalRoot(toFolder);
        if (fromRoot == null || toRoot == null || string.Equals(fromRoot, toRoot, StringComparison.OrdinalIgnoreCase))
            return null;

        double tau = Math.Clamp(settings.TauMinutes, 5.0, 60.0);
        double room = settings.RoomTempC;
        double startThreshold = Math.Clamp(settings.StartTempC, 40.0, 75.0);
        double targetTemp = CoolingTarget(settings.TargetTempC, room, startThreshold);
        double activeMin = Math.Max(0.0, elapsedMinutes);
        double baseBytesPerMin = Math.Max(0.5, settings.BaseGbPerMin) * 1024.0 * 1024.0 * 1024.0;
        double bytesMin = bytes > 0 ? bytes / baseBytesPerMin : 0.0;
        // Blend active duration and transferred volume; clamp bytes contribution so fast SSD bursts don't spike unrealistically.
        double effMin = 0.5 * activeMin + 0.5 * Math.Min(bytesMin, Math.Max(activeMin * 3.0, 2.0));
        double tauHeat = Math.Max(5.0, tau * 0.75);
        double eqTemp = Math.Max(room + 5.0, settings.EqTempC);

        string[] roots = [fromRoot, toRoot];
        double bestExcess = -1;
        CoolPlan? plan = null;

        lock (gate) {
            foreach (string root in roots) {
                if (!states.TryGetValue(root, out var st)) {
                    st = new DriveState { EstTempC = room, LastTick = nowTick };
                    states[root] = st;
                } else {
                    // Cool down for any idle time before this file started.
                    double totalSinceLastMin = Math.Max(0.0, (nowTick - st.LastTick) / 60000.0);
                    double idleMin = Math.Max(0.0, totalSinceLastMin - activeMin);
                    if (idleMin > 0.01)
                        st.EstTempC = room + (st.EstTempC - room) * Math.Exp(-idleMin / tau);
                }

                // Heat up for this file's transfer.
                if (effMin > 0)
                    st.EstTempC = eqTemp + (st.EstTempC - eqTemp) * Math.Exp(-effMin / tauHeat);
                st.LastTick = nowTick;

                if (!settings.Enabled || nowTick < st.SkipUntilTick) continue;

                DriveTemp? sensor = null;
                try { sensor = readTemp(root); } catch (Exception) { }
                bool measured = sensor != null;
                double currentC = measured ? sensor!.CurrentC : st.EstTempC;
                double triggerC = startThreshold;
                if (measured && sensor!.WarningC > 0)
                    triggerC = Math.Min(triggerC, Math.Max(room + 5.0, sensor.WarningC - 3.0));

                if (currentC < triggerC) continue;

                double effectiveTarget = CoolingTarget(targetTemp, room, triggerC);
                double restMin = NewtonRestMinutes(currentC, effectiveTarget, room, tau);
                if (restMin <= 0) continue;

                double excess = currentC - triggerC;
                if (excess > bestExcess) {
                    bestExcess = excess;
                    double seconds = Math.Clamp(restMin * 60.0, 60.0, 3600.0);
                    plan = new CoolPlan(seconds, currentC, effectiveTarget, measured, root);
                }
            }
        }
        return plan;
    }

    /// <summary>Updates estimated temperatures after a cooling rest ends (or is skipped by the user).</summary>
    public void FinishRest(string? fromRoot, string? toRoot, double restedMinutes, CoolSettings settings, bool skipped, long nowTick) {
        double tau = Math.Clamp(settings.TauMinutes, 5.0, 60.0);
        double room = settings.RoomTempC;
        double rested = Math.Max(0.0, restedMinutes);
        lock (gate) {
            foreach (string? root in new[] { fromRoot, toRoot }) {
                if (string.IsNullOrEmpty(root) || !states.TryGetValue(root, out var st)) continue;
                if (rested > 0)
                    st.EstTempC = room + (st.EstTempC - room) * Math.Exp(-rested / tau);
                if (skipped) st.SkipUntilTick = nowTick + SkipGraceMs;
                st.LastTick = nowTick;
            }
        }
    }
}
