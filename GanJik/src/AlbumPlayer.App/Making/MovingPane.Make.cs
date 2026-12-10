using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Media;

namespace AlbumPlayer.App.Making;

// [Make]: the window closes right away and the file is made behind (the bottom row of the folder windows says how far it
// is). A file that was made already with exactly these choices only has to be moved into place.
public sealed partial class MovingPane {
    void MakeIt() {
        if (!ready || gone) return;
        Apply(rate, true);
        Apply(side, false);
        var request = Request();
        var ready_ = PreparedFor(request) ? prepared : null;
        if (ready_ != null) handedOver = true;
        Keep();
        Began = true;
        // The GIF was made from the part, so the next one starts fresh.
        if (fromPart) partGiver?.DropPart(start.Path);
        Make(catalog, owner, request, ready_);
        Close();
    }

    /// <summary>For the checks: what the last [Make] made ("" when it could not), how big it is when it is over what was
    /// asked for, and whether the file that was looked at was used.</summary>
    static string? lastMade;
    static long lastOver;
    static bool lastPrepared;
    internal string? LastMadeForChecks => lastMade;
    internal long OverForChecks => lastOver;
    internal bool UsedPreparedForChecks => lastPrepared;

    /// <summary>One-line queue guidance matching the current <see cref="AppSettings.MakeWhen"/> setting.</summary>
    internal static string QueueHintNow() => AppState.Settings.Get(AppSettings.MakeWhen) switch {
        AppSettings.MakeOnPress => MovingTexts.QueueOnPress.Now,
        AppSettings.MakeSlowly => MovingTexts.QueueSlowly.Now,
        AppSettings.MakeAfterPlay => MovingTexts.QueueAfterPlay.Now,
        _ => MovingTexts.QueueWhenClosed.Now,
    };

    /// <summary>One-line notice when [Make] adds a GIF to the making queue.</summary>
    internal static string QueueStartedNow() => AppState.Settings.Get(AppSettings.MakeWhen) switch {
        AppSettings.MakeOnPress => MovingTexts.QueueStartedOnPress.Now,
        AppSettings.MakeSlowly => MovingTexts.QueueStartedSlowly.Now,
        AppSettings.MakeAfterPlay => MovingTexts.QueueStartedAfterPlay.Now,
        _ => MovingTexts.QueueStartedWhenClosed.Now,
    };

    static void Make(Catalog catalog, Window? owner, MovingRequest request, MovingResult? prepared) {
        lastMade = null;
        lastPrepared = prepared != null;
        // Asked for from a large view, nothing covers the video: its own line says how it goes.
        var viewer = owner as ViewerWindow;
        bool quiet = viewer?.GifBegun(prepared != null ? null : QueueStartedNow()) == true;
        var host = quiet ? null : (owner is AppWindow { IsVisible: true } from ? from : FolderWindows.Front)?.Notices;
        string body = prepared != null ? PathText.NameOf(request.Source) : PathText.NameOf(request.Source) + "\n" + QueueHintNow();
        NoticeAction[] actions = prepared != null ? [] : [new NoticeAction(MovingTexts.OpenQueue.Now, () => QueueWindow.Show(catalog, owner is AppWindow { IsVisible: true } w ? w : FolderWindows.Front, true))];
        long card = host?.Show(new Notice(MovingTexts.Making.Now, body, NoticeKind.Busy) { Actions = actions }) ?? 0;
        catalog.SaveMoving(request, prepared, quiet ? share => viewer!.GifProgress(request, share) : null, why: quiet ? words => viewer!.MakingWaits(words) : null).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            var (file, problem, over) = task.IsCompletedSuccessfully ? task.Result : (null, "", 0);
            if (card != 0) host!.Close(card);
            var notice = EndNotice(file, problem, over, request.Options);
            // (With the large view closed or put away meanwhile, a folder window says it.)
            bool said = quiet && viewer!.GifEnded(file, file != null && over > 0 ? OverWords(request.Options, over) : null, request, WasStopped(file, problem));
            if (notice != null && !said) (owner is AppWindow { IsVisible: true } shown && !quiet ? shown.Notices : FolderWindows.Front?.Notices)?.Show(notice);
            lastOver = over;
            lastMade = file ?? "";
        }), TaskScheduler.Default);
    }

    /// <summary>The person stopped the making in the list of work (Catalog.SaveMoving says "stopped").</summary>
    internal static bool WasStopped(string? file, string problem) => file == null && problem == "stopped";

    /// <summary>What a folder window says when a moving picture is made or could not be (null: it was stopped, and nothing is said).</summary>
    internal static Notice? EndNotice(string? file, string problem, long over, MovingOptions options) =>
        file != null ? new Notice(MovingTexts.Made.Format(PathText.NameOf(file)), over > 0 ? OverWords(options, over) : PathText.Parent(file), over > 0 ? NoticeKind.Warning : NoticeKind.Done) {
                // Auto-dismiss after 5 seconds (pauses while hovered).
                Seconds = over > 0 ? 6 : 5, Stays = false, Actions = [new NoticeAction(MovingTexts.Show.Now, () => { if (PathText.Parent(file) is { } folder) FolderWindows.Open(AlbumPlayer.Core.Place.Folder(folder)); })] }
            : WasStopped(file, problem) ? null : new Notice(MovingTexts.Failed.Now, problem == "long" ? MovingTexts.TooLong.Now : null, NoticeKind.Warning) {
                // (Too long is a limit, not a fault: nothing to report then.)
                Seconds = 6, Report = problem == "long" ? null : ProblemCase.Failed(MovingTexts.Failed) };

    // ----- for the checks -----

    internal bool ReadyForChecks { get; private set; }
    internal int ResultForChecks { get; private set; }
    internal (double Mb, bool Own, string Note) LimitForChecks => (options.LimitMb, ownLimit, limitNote.IsVisible ? Plain(limitNote) : "");
    internal MovingOptions OptionsForChecks => options;
    internal MovingOptions EffectiveForChecks => Effective;
    internal MovingRequest RequestForChecks => Request();
    internal AdjustValues LookForChecks => adjust.Values;
    internal (CropFraction Crop, double Turn) CutForChecks => (crop, turn);
    internal void ChangeForChecks(Func<MovingOptions, MovingOptions> change) { var o = change(options).Clamped(); if (o.LimitMb != options.LimitMb) ownLimit = o.LimitMb != AppState.Settings.Get(AppSettings.MovingLimit); Change(_ => o); }
    internal void SetPartForChecks(double a, double b) { model.Set(StripModel.EndHandle, Math.Max(b, model.Start + 400)); model.Set(StripModel.StartHandle, a); model.Set(StripModel.EndHandle, b); strip.Update(); PartChanged(); }
    internal void CutTheseForChecks(CropFraction cut, double angle) { UseCut(cut, angle); strip.Renew(keep: false); Fit(); NewDraft(); ShowAll(); UpdateSummary(); }
    internal void MakeForChecks() { Keep(); Make(catalog, owner, Request(), null); }   // (the window stays, for the next one)
    internal void SeeForChecks() => See();
    internal ScrollViewer SideForChecks => rightScroll;
    internal StripModel ModelForChecks => model;
    internal SceneStrip StripForChecks => strip;
    internal PreviewStage StageForChecks => stage;
    internal Border FrameBoxForChecks => previewFrame;
    internal Border GripForChecks => grip;
    internal (Border Start, Border End) ChipsForChecks => (startChip, endChip);
    internal (TextBlock Start, TextBlock End) TimesForChecks => (startTime, endTime);
    internal (TextBox Start, TextBox End) TypeForChecks => (startType, endType);
    internal (Button Make, Button Cancel, Button Play, Button Back, Button See, Button Ways, Button Fold, Button Explain) ButtonsForChecks =>
        (makeButton, cancelButton, playButton, backButton, realButton, waysButton, foldButton, explain);
    internal (Button Reset, Button Slower, Button Faster, Button Double, TextBlock Words) SpeedForChecks => (speedReset, slower, faster, doubleSpeed, speedText);
    internal Button[] LoopForChecks => loopChoices;
    internal (TextBox Box, Button Presets, TextBlock Note, TextBlock Original, Button Settings) RateForChecks => (rate.Box, rate.Presets, rate.Note, rate.OriginalLabel, rate.Settings);
    internal (TextBox Box, Button Presets, TextBlock Note, TextBlock Original, Button Settings, TextBlock Name, TextBlock Smaller) SideNumberForChecks => (side.Box, side.Presets, side.Note, side.OriginalLabel, side.Settings, sideName, sideNote);
    internal (ComboBox Quality, ComboBox Format) CombosForChecks => (quality, format);
    internal (NumberBox Quality, NumberBox Plays, NumberBox Hold, NumberBox Blend, NumberBox Limit, NumberBox X, NumberBox Y, NumberBox TextSize) NumbersForChecks => (qualityNumber, plays, hold, blend, limit, textX, textY, textSize);
    internal (CheckBox Sound, CheckBox Blend, CheckBox Limit, CheckBox FlipX, CheckBox FlipY) BoxesForChecks => (sound, blendOn, limitOn, flipX, flipY);
    internal string PlayWordsForChecks => (playMark.IsVisible ? "▶ " : "⏸ ") + playWords.Text;
    internal string SoundNoteForChecks => soundNote.IsVisible ? Plain(soundNote) : "";
    internal TextBox TextForChecks => text;
    internal AdjustFold AdjustForChecks => adjust;
    internal TextStyleFold StyleForChecks => style;
    internal string StatusForChecks => statusPill.IsVisible ? status.Text ?? "" : "";
    internal string GuideForChecks => Plain(guideTitle) + "|" + Plain(guideBody) + "|" + (guideProgress.IsVisible ? Plain(guideProgress) : "") + "|" + (guideFoot.IsVisible ? Plain(guideFoot) : "");
    internal string CompactForChecks => compactText.Text ?? "";
    internal bool GuideShownForChecks => guideCard.IsVisible;
    internal bool LiveVideoForChecks => LiveVideoOn;
    internal string SummaryForChecks => summary.Text ?? "";
    internal string HelpForChecks => help.IsVisible ? Plain(help) : "";
    internal (bool Folded, bool CardAside, bool ButtonsUnder, bool HintsInRow) ArrangedForChecks => (foldedNow, cardAside, stacked, hintPlace == HintPlace.Row);
    internal int PointedForChecks => pointed;
    internal TextBlock[] HintsForChecks => hintCaps;
    internal (bool Held, bool DraftOn, bool Own, double Preparing, double At) StateForChecks => (held, draftOn, showingOwn, preparing, atMs);
    internal (int Draft, int Strip) KeptForChecks => (draft?.Count ?? 0, strip.KeptForChecks);
    internal string? PreparedFileForChecks => prepared?.File;
    internal Control CompactForLayoutChecks => compactGuide;
    internal Control HintBarForChecks => hintBar;
    internal (Control Page, Control LeftCard, Control Middle, Control LastRow) LayoutForChecks => (page, leftScroll, middle, lastRow);
    internal static IReadOnlyList<MovingPane> OpenForChecks => open;
    internal void CloseForChecks() => Close();
    internal MovingStart StartForChecks => start;
    internal static void ForgetForChecks() { columnFolded = false; TextStyleFold.ForgetForChecks(); }
    static string Plain(TextBlock block) => (block.Text ?? "").Replace("⁠", "");
}
