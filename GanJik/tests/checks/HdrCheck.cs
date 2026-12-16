using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;
using AlbumPlayer.Media.Mpv;
using static AlbumPlayer.Checks.Harness;
using static AlbumPlayer.Checks.MovingHere;

namespace AlbumPlayer.Checks;

/// <summary>Uses only explicitly supplied test clips and an isolated library.</summary>
public static class HdrCheck {
    public static async Task Run(bool skipDv = false) {
        var folder = Environment.GetEnvironmentVariable("ALBUM_HDR_SAMPLES") ?? throw new InvalidOperationException("Set ALBUM_HDR_SAMPLES to the test folder with pq, dv, hlg and sdr MP4 clips.");
        string root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", "hdr-" + Guid.NewGuid().ToString("N"));
        AppState.UseForChecks(SettingsSnapshot.Empty.With(AppSettings.Theme, AppSettings.ThemeLight).With(AppSettings.Language, AppSettings.LanguageKorean));
        var opened = await MadeUp.Open(root, before: MadeUp.NoDrives);
        var catalog = opened.Catalog;
        AppState.UseForChecks(opened.Paths);
        await Task.Run(() => { ViewerSetup.PutFonts(opened.Paths); MpvLibrary.EnsureLoaded(); });
        ViewerWindow.TreatAsActive = true;
        ViewerWindow.StartMutedForChecks = true;
        try {
            foreach (var (name, ms) in new[] { ("pq", 13800), ("dv", 13033), ("hlg", 5000), ("sdr", 5000) }) {
                if (skipDv && name == "dv") { Say("Dolby Vision not supplied."); continue; }
                var path = Path.Combine(folder, name + ".mp4");
                var item = await Task.Run(() => new ViewerItem(path, Path.GetFileName(path), FileKinds.Of(path), new FileInfo(path).Length));
                var viewer = ViewerWindows.Open(catalog, [item], 0, null)!;
                Place(viewer, 960, 620);
                Check(await MadeUp.Until(() => viewer.Status.Showing && viewer.Status.VideoHdr == (name != "sdr"), 15000), name + " transfer");
                var engine = viewer.Engine!;
                engine.SetPaused(true);
                Check(await MadeUp.Until(() => viewer.Status.Paused && viewer.Status.DurationMs > ms, 15000), name + " paused");
                engine.Seek(ms);
                Check(await MadeUp.Until(() => Math.Abs(viewer.Status.PositionMs - ms) < 1000.0 / Math.Max(1, viewer.Status.VideoFps), 15000), name + " seek");
                await Task.Delay(1500);
                Say($"{name} at {viewer.Status.PositionMs} ms drops {viewer.Status.DroppedFrames}");
                if (name == "pq") {
                    var w = OptionsWindow.Open(viewer, "large.hdr");
                    Place(w, 960, 660);
                    await Task.Delay(600);
                    await Snap(w, "hdr-options");
                    w.Go("large.hdr", AppSettings.HdrMeasure.Key);
                    await Task.Delay(450);
                    await Snap(w, "hdr-peak");
                    w.Close();
                    await Task.Delay(1200);
                }
                await Snap(viewer, "hdr-" + name);
                var initial = await engine.HdrForChecks();
                Check(initial.Curve == (name == "sdr" ? "auto" : AppSettings.HdrCurve.Default), name + " initial curve " + initial.Curve);
                foreach (var curve in AppSettings.HdrCurve.Choices.Skip(1)) {
                    AppState.Change(AppSettings.HdrCurve, curve.Value);
                    await Task.Delay(500);
                    var active = await engine.HdrForChecks();
                    Check(active.Curve == (name == "sdr" ? "auto" : curve.Value), name + " curve " + active.Curve);
                }
                AppState.Change(AppSettings.HdrPeak, 123);
                AppState.Change(AppSettings.HdrTarget, "manual");
                AppState.Change(AppSettings.HdrMeasure, "yes");
                await Task.Delay(550);
                var manual = await engine.HdrForChecks();
                Say($"{name} settings {manual}");
                Check(name == "sdr" ? manual.Peak is "auto" or "0" : manual.Peak == "123", name + " target peak");
                Check(name == "sdr" ? manual.Measure == "auto" : manual.Measure is "yes" or "True", name + " measurement");
                foreach (var def in new SettingDef[] {AppSettings.HdrCurve, AppSettings.HdrPeak, AppSettings.HdrTarget, AppSettings.HdrMeasure})
                    AppState.Change(def, def.DefaultText);
                viewer.Close();
                await Task.WhenAny(engine.Ended, Task.Delay(4000));
            }
        } catch (Exception problem) { Fail(problem.ToString()); }
        finally {
            foreach (var open in ViewerWindows.Open_.ToArray()) { var ending = open.Engine?.Ended; open.Close(); if (ending != null) await Task.WhenAny(ending, Task.Delay(4000)); }
            ViewerWindow.TreatAsActive = false;
            ViewerWindow.StartMutedForChecks = false;
            await MpvSessions.ShutdownAll(4000);
            await MadeUp.Close(opened.Catalog, opened.Library, opened.Cache);
            AppState.UseForChecks((AppPaths?)null);
            AppState.UseForChecks(SettingsSnapshot.Empty);
            MadeUp.Remove(root);
        }
    }
}
