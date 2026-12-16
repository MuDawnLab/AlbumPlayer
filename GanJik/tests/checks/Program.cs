using AlbumPlayer.Checks;

// AlbumPlayer.Checks <name> [more names]   (all = every check that needs no extra files)
//   hidden   measure first #3: does the hidden-window way work on this toolkit
//   scale    measure first #2: "text and button size" reaches menus, lists, tooltips and pop-ups exactly once
//   frame    layer 4: the shared window frame at the real monitor scale (maximize, full screen)
//   look     pictures of the first window at the sizes and scales the person uses (to look at)
//   optionslive  the options with other windows open: [Reset] and back, the speaker cards, F1 (no drive of this PC is looked at)
//   tree     the folder tree with five made-up drives and a long list of folders, pictures in out (no drive of this PC is looked at)
//   gifsize  the biggest size of a moving picture: from the options and the window, really kept to (gifover: only what can not be made as small)
//   optionsnumbers  the numbers of the options only
//   lag      layer 5: how long the screen thread keeps input waiting
//   sleep    step 2, measure first: an added folder shows its remembered tiles within 100 ms while its drive sleeps
//   big      step 2, measure first: searching and dragging the width with 100,000 files in one page
//   everything  step 2b: the real Everything is asked for folders with photos (made-up files; skipped when it is not running)
//   overfull    a window maximized over a full-screen window; needs VISIBLE windows (set GANJIK_CHECK_SHOW=1), about ten seconds
//   mpvprobe    step 3, measure first: stalls with mpv in the process, photos through mpv, the turning shader
//   mpvmouse    step 3, measure first: the mouse path over the video and pop-ups above it; VISIBLE windows, moves the pointer
//   mpvaudio    step 3: how long the speaker takes to open, and ways around it
//   mpvkeep     step 3: a folder of files with and without sound, with and without the silent sound file that keeps the speaker open
//   mpvsubs     step 3: where subtitles are drawn when the video leaves black bars
//   real        step 3: the large view with local sample test media (no sound; override folder via GANJIK_REAL)
//   viewer      step 3: the large view with the real player (made-up videos; lag numbers count in tools\check-aot.ps1 viewer)
//   seekhover   measure seek previews while sweeping the pointer over short, hour-long and 4K videos
//   steps       D and F in the large view: one picture at a time, a time, the ends, a key held down (made-up videos)
//   broken      a thumbnail whose file is damaged: what stands in for it in the grid and in the large view (made-up files)
//   reveal      [save as new file] into the folder a window shows: the file is chosen there and in view (made-up files)
//   about       what a thumbnail's menu lines do, said beside the menu: mouse and arrow keys, Korean and English (made-up files)
//   full        a thumbnail's picture at the original's size: made, read, changed, deleted, brought back, the settings' card (made-up files)
//   barmoving   [Make a GIF] in the large view: its key, a thumbnail's menu (made-up files)
//   recycletop  the controls window's first button: never under the pointer, and a shuffled folder goes on in its order (bin played by a folder)
//   eject       taking a drive out: what the program lets go of first (Windows is played by the check, no real device is asked)
//   covers      measure first: a thousand covers of 2,400 scrolled (numbers count in tools\check-aot.ps1 covers)
//   tileplay    step 4, measure first: the tile player and what saving a cover costs (local sample test media)
//   firstscene  step 4: a player just opened gives the scene asked for, not the file's first one (test files)
//   coverpane   making a thumbnail inside the large view: the column, the row under a box, from the folder window
//   coverflow   step 4 from end to end with the test files: cover window, scenes, bin, the / key, tags, a tile moving
//   files       step 5: moving, copying, renaming, the real Recycle Bin, the real clipboard (put back after), Explorer's menu
//   filesleep   step 5: beginning a drag, right click, Ctrl+C and Delete while the drive sleeps (numbers count in tools\check-aot.ps1)
//   similar     measure first: finding similar photos among 1,000 and 10,000 made-up pictures, and the screen meanwhile
//   similarflow step 6d: the collection and its compare window as used (choosing, closing, the Recycle Bin played by a folder), pictures in out
//   hashprobe   step 6d, measure first: why finding exact copies among 10,000 made-up pictures takes 0.3 s one time and 15 s another
//   similarbin  step 6d: the real Windows Recycle Bin from the collection and the compare window, every question answered (made-up files, taken out again)
//   similarreal step 6d: finding and comparing with local sample test media (read only), HEIC through FFmpeg
//   facenumbers  face detection counts against reference implementation (local sample test media, read only; tests\oldapp\build.ps1 first)
//   facegroups   grouping faces: the very same groups as the old app's own code makes (made-up numbers; tests\oldapp\build.ps1 first)
//   facemany     grouping 10,000 and 100,000 made-up faces: time, memory, how soon it stops (numbers count in tools\check-aot.ps1)
//   facefind     looking for faces from the records: thumbnails, tiles, missing tiles, resting, moves, renames, deleting all (Pexels files, copied)
//   facescreens  the window about people by face as used, pictures in out, Korean and English, light and dark (Pexels files, copied)
//   facescreen   the same window with very many made-up faces (GANJIK_FACES; numbers count in tools\check-aot.ps1)
//   faceold      names of faces LoveMyShelf knows, from records made by its own code in a folder of the check's own
//   facewords    the card of the guide and the licenses of what finds faces, pictures in out
//   submake     making subtitles from a video's sound: pieces, translation, names, stopping, several at once (a made-up server; made-up files)
//   titleback   the title bar after full screen: its words and buttons, also with the mouse at the top line (120; made-up files)
//   storepictures-ko, storepictures-en  README and Store pictures, Korean and English (no check; the demo collection named in .demo-media.txt, virtual drives)
// Windows never show. The exit code is the number of failed checks.
internal static class Entry {
    [STAThread]
    static int Main(string[] args) {
        // The helper that reads pictures for "similar photos" is this program started again with --similar, as in the app.
        if (args.Length > 0 && args[0] is AlbumPlayer.Core.StartArgs.SimilarSwitch or AlbumPlayer.Core.StartArgs.FacesSwitch) {
            var worker = AlbumPlayer.Core.StartArgs.Parse(args);
            if (worker.DataRoot == null) return AlbumPlayer.App.Background.ChildJobs.NotThereYet;
            var paths = new AlbumPlayer.Core.AppPaths(worker.DataRoot);
            if (!string.Equals(System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath()), paths.WorkDir, StringComparison.OrdinalIgnoreCase))
                return AlbumPlayer.App.Background.ChildJobs.NotThereYet;
            AlbumPlayer.Core.ErrorLog.Use(paths.Root);
            AlbumPlayer.Core.ErrorLog.WatchCrashes();
            return AlbumPlayer.App.Background.ChildJobs.Run(worker);
        }
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (args is ["--seed-export", "--data", var root]) return Harness.Run(() => SharingCheck.Seed(root));
        var names = args.Length == 0 || args[0] == "all" ? new[] { "hidden", "scale", "frame", "lag" } : args;
        if (args.Length > 0 && args[0] == "probe") return AotProbe.Run(args.Skip(1).ToArray());
        return Harness.Run(async () => {
            foreach (string name in names) {
                switch (name) {
                    case "foldshots": await FoldShotsCheck.Run(); break;
                    case "settingsorder": await SettingsOrderCheck.Run(); break;
                    case "controlsmenu": await ControlsMenuCheck.Run(); break;
                    case "seekshot": await SeekShotCheck.Run(); break;
                    case "hidden": await HiddenWindowCheck.Run(); break;
                    case "scale": await ScaleCheck.Run(); break;
                    case "frame": await FrameCheck.Run(); break;
                    case "appearance": await AppearanceCheck.Run(); break;
                    case "look": await LookCheck.Run(); break;
                    case "formulaeffects": await FormulaEffects.Run(); break;
                    case "formulas": await OptionsCheck.Formulas(); break;
                    case "playbackmath": await OptionsCheck.Run(playbackOnly: true); break;
                    case "optionslayout": await OptionsCheck.Run(layoutOnly: true); break;
                    case "options": await OptionsCheck.Run(); break;
                    case "gifover": await GifSizeCheck.Run(onlyOver: true); break;
                    case "gifsize": await GifSizeCheck.Run(); break;
                    case "optionsnumbers": await OptionsLiveCheck.OnlyNumbers(); break;
                    case "tree": await TreeCheck.Run(); break;
                    case "albums": await AlbumRecordsCheck.Run(); break;
                    case "hdr": await HdrCheck.Run(); break;
                    case "hdrsubset": await HdrCheck.Run(skipDv: true); break;
                    case "optionslive": await OptionsLiveCheck.Run(); break;
                    case "lag": await LagCheck.Run(); break;
                    case "sleep": await SleepingDriveCheck.Run(); break;
                    case "big": await BigFolderCheck.Run(); break;
                    case "everything": await EverythingCheck.Run(); break;
                    case "overfull": await OverFullCheck.Run(); break;
                    case "mpvprobe": await MpvProbe.Run(); break;
                    case "mpvmouse": await MpvProbe.Mouse(); break;
                    case "mpvaudio": await MpvProbe.Audio(); break;
                    case "mpvsubs": await MpvProbe.Subtitles(); break;
                    case "mpvkeep": await MpvProbe.KeepSpeaker(); break;
                    case "slides": await ViewerChecks.Slides(); break;
                    case "playlist": await PlaylistCheck.Run(); break;
                    case "viewer": await ViewerChecks.Run(); break;
                    case "seekhover": await SeekHoverCheck.Run(); break;
                    case "steps": await StepCheck.Run(); break;
                    case "broken": await NightCheck.Broken(); break;
                    case "reveal": await NightCheck.Reveal(); break;
                    case "picker": await NightCheck.Picker(); break;
                    case "bothways": await NightCheck.BothWays(); break;
                    case "adjustlines": await NightCheck.AdjustLines(); break;
                    case "offer": await NightCheck.Offer(); break;
                    case "explorer": await NightCheck.Explorer(); break;
                    case "info": await NightCheck.Info(); break;
                    case "subplace": await NightCheck.SubtitlePlace(); break;
                    case "fonts": await NightCheck.Fonts(); break;
                    case "capture": await NightCheck.Capture(); break;
                    case "noticewhere": await NightCheck.NoticeWhere(); break;
                    case "pausedaftermove": await NightCheck.PausedAfterMove(); break;
                    case "tips": await NightCheck.Tips(); break;
                    case "about": await DuskCheck.About(); break;
                    case "pickerclosed": await DuskCheck.PickerClosed(); break;
                    case "quicksub": await DuskCheck.QuickSub(); break;
                    case "undoagain": await DuskCheck.UndoAgain(); break;
                    case "folderdelete": await DuskCheck.FolderDelete(); break;
                    case "noticeclock": await DuskCheck.NoticeClock(); break;
                    case "fullmin": await DuskCheck.FullMin(); break;
                    case "partend": await DuskCheck.PartEnd(); break;
                    case "textlook": await DuskCheck.TextLook(); break;
                    case "sharingoptions": await OptionsCheck.Run(sharingOnly: true); break;
                    case "sharing": await SharingCheck.Run(); break;
                    case "exportwait": await SharingCheck.Waiting(); break;
                    case "autoresume": await SubtitleMakeCheck.AutoRestart(); break;
                    case "makequeue": await SubtitleMakeCheck.MakeQueue(); break;
                    case "sharemenus": await SharingCheck.Menus(); break;
                    case "exportprocess": await SharingCheck.ProcessRestart(); break;
                    case "coverfull": await DuskCheck.CoverFull(); break;
                    case "barmoving": await BarMovingCheck.Run(); break;
                    case "full": await FullCheck.Run(); break;
                    case "made": await MadeCheck.Run(); break;
                    case "madedrag": await MadeCheck.Tiles(); break;
                    case "oldapp": await OldAppCheck.Run(); break;
                    case "oldmany": await OldAppCheck.Many(); break;
                    case "oldletter": await OldAppCheck.Letter(); break;
                    case "oldscreens": await OldAppScreensCheck.Run(); break;
                    case "oldcolors": await OldAppCheck.Colors(); break;
                    case "facenumbers": await FaceCheck.Numbers(); break;
                    case "facefind": await FaceCheck.Find(); break;
                    case "titleback": await TitleBarCheck.Run(); break;
                    case "facewords": await FaceCheck.Words(); break;
                    case "faceold": await FaceCheck.Old(); break;
                    case "facescreens": await FaceCheck.Screens(); break;
                    case "facescreen": await FaceCheck.Screen(); break;
                    case "facegroups": await FaceCheck.Groups(); break;
                    case "facemany": await FaceCheck.Many(); break;
                    case "dragmany": await DragManyCheck.Run(); break;
                    case "workspace": await WorkspaceCheck.Run(); break;
                    case "compact": await SelectionCheck.Compact(); break;
                    case "selection": await SelectionCheck.Run(); break;
                    case "edits": await EditCheck.Run(); break;
                    case "editui": await EditCheck.Run(screen: true); break;
                    case "recycletop": await RecycleTopCheck.Run(); break;
                    case "eject": await EjectCheck.Run(); break;
                    case "moving": await MovingCheck.Run(); break;
                    case "movingfiles": await MovingFilesCheck.Run(); break;
                    case "movingpictures": await MovingFeelCheck.Pictures(); break;
                    case "movingcroplarge": await MovingFeelCheck.CropLarge(); break;
                    case "peekstress": await PeekStress.Run(); break;
                    case "movingstrip": await MovingFeelCheck.Strip(); break;
                    case "movingstriprest": await MovingFeelCheck.StripRest(); break;
                    case "movingkeys": await MovingFeelCheck.Keys(); break;
                    case "movingchoices": await MovingFeelCheck.Choices(); break;
                    case "movinglook": await MovingFeelCheck.Look(); break;
                    case "movingfile": await MovingFeelCheck.RealFile(); break;
                    case "movingmake": await MovingFeelCheck.Making(); break;
                    case "movingviewer": await MovingFeelCheck.Viewer(); break;
                    case "movingoptions": await MovingFeelCheck.Options(); break;
                    case "movingmore": await MovingFeelCheck.More(); break;
                    case "makingswitches": await MovingFeelCheck.Switches(); break;
                    case "prescan": await PreScanCheck.Run(); break;
                    case "news": await NewsCheck.Run(); break;
                    case "aimenu": await AiMenuCheck.Run(); break;
                    case "aichat": await AiChatCheck.Run(); break;
                    case "aiactions": await AiActionCheck.Run(); break;
                    case "aiprepare": await AiPrepareCheck.Run(); break;
                    case "aidrafts": await AiDraftCheck.Run(); break;
                    case "submake-ui": await SubtitleMakeCheck.Run(picturesOnly: true); break;
                    case "subresume": await SubtitleMakeCheck.ResumeChecks(); break;
                    case "submake": await SubtitleMakeCheck.Run(); break;
                    case "subpress":
                        await SubtitleMakeCheck.Run(playbackOnly: true);
                        await SubtitleMakeCheck.Watch();
                        break;
                    case "subwatch": await SubtitleMakeCheck.Watch(); break;
                    case "subreview": await SubtitleMakeCheck.ReviewChecks(); break;
                    case "subresults": await SubtitleMakeCheck.ResultChecks(); break;
                    case "subview": await SubtitleViewCheck.Run(); break;
                    case "basics": await BasicsCheck.Run(); break;
                    case "realrates": await RealFilesCheck.Run(ratesOnly: true); break;
                    case "real": await RealFilesCheck.Run(); break;
                    case "mpvscene": await MpvProbe.Scenes(); break;
                    case "mpvaspect": await MpvProbe.Aspect(); break;
                    case "mpvlight": await MpvProbe.Lighter(); break;
                    case "mpvsmall": await MpvProbe.Smaller(); break;
                    case "covers": await CoverChecks.Thousand(); break;
                    case "tileplay": await CoverChecks.TilePlay(); break;
                    case "cliplength": await ClipLengthCheck.Run(); break;
                    case "coverpane": await CoverPaneCheck.Run(); break;
                    case "coverflow": await CoverFlowCheck.Run(); break;
                    case "coverturn": await CoverFlowCheck.Turned(); break;
                    case "coverscenes": await CoverFlowCheck.Scenes(); break;
                    case "firstscene": await CoverChecks.FirstScene(); break;
                    case "files": await FileWorkChecks.Files(); break;
                    case "filesleep": await FileWorkChecks.Sleeping(); break;
                    case "workloadmedia": await WorkloadCheck.Media(); break;
                    case "workloads": WorkloadCheck.Run(); break;
                    case "similar": await SimilarChecks.Run(); break;
                    case "similarflow": await SimilarChecks.Flow(); break;
                    case "hashprobe": await HashProbe.Run(); break;
                    case "similarbin": await SimilarRealChecks.Bin(); break;
                    case "similarreal": await SimilarRealChecks.Real(); break;
                    case "storepictures-ko": await StorePictures.Run(korean: true); break;
                    case "storepictures-en": await StorePictures.Run(korean: false); break;
                    case "demoreel": await DemoReel.Run(); break;
                    default: Harness.Fail("no check named " + name); break;
                }
            }
        }, keepAppWindows: names.Contains("frame") && names.Length == 1);
    }
}
