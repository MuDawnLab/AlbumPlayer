using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Covers;

/// <summary>
/// The window asked for [내용 파악 도와주는 자동 썸네일 만들기] on a whole folder (chosen videos are made at once, unasked):
/// shows target video count, thumbnails per video (1–4 buttons + number box, starting at the setting),
/// existing-thumbnail handling (skip / add), moving-thumbnail note, and [Make now] or [Add to queue].
/// </summary>
public sealed class AutoCoverWindow : AskingWindow {
    readonly TextBlock targetLine;
    readonly TextBox countBox;
    readonly Button[] countButtons = new Button[4];
    readonly Button skipButton, addButton, enqueueButton, nowButton;

    IReadOnlyList<string> videos = [];
    int count = 1;
    bool skipExisting = true;
    bool syncingBox;
    bool closed;

    public (IReadOnlyList<string> Videos, int CountPerVideo, bool SkipExisting, bool Straight)? Chosen { get; private set; }

    AutoCoverWindow(IReadOnlyList<string>? initialVideos, string? folderPath, Catalog catalog) : base(CoverTexts.AutoMenu, 470) {
        Closed += (_, _) => closed = true;

        targetLine = Line("", 14, top: 0);
        targetLine.FontWeight = FontWeight.SemiBold;
        Line(CoverTexts.AutoAbout.Now, 12.5, subtle: true, top: 4);

        // 1. Thumbnails per video: 1 (default), 2, 3, 4 buttons + number box (1~4)
        Line(CoverTexts.AutoCountLabel.Now, 13, top: 14).FontWeight = FontWeight.SemiBold;
        var countRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        for (int i = 0; i < 4; i++) {
            int n = i + 1;
            var btn = new Button { Classes = { "plain" }, Content = n.ToString(CultureInfo.InvariantCulture), MinWidth = 42, MinHeight = 30 };
            btn.Click += (_, _) => SetCount(n);
            countButtons[i] = btn;
            countRow.Children.Add(btn);
        }
        countBox = new TextBox {
            Classes = { "plain" }, Width = 58, MinHeight = 30, FontSize = 13.5,
            VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
            Text = "1",
        };
        countBox.TextChanged += (_, _) => {
            if (syncingBox) return;
            if (int.TryParse((countBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= 1 && v <= 4) {
                count = v;
                UpdateCountButtons();
            }
        };
        countBox.LostFocus += (_, _) => {
            if (int.TryParse((countBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                SetCount(Math.Clamp(v, 1, 4));
            else
                SetCount(count);
        };
        countRow.Children.Add(countBox);
        Page.Children.Add(countRow);
        Line(CoverTexts.AutoCountHint.Now, 12, subtle: true, top: 5);

        // 2. Existing thumbnails: Skip (default) / Make additional
        Line(CoverTexts.AutoExistingLabel.Now, 13, top: 14).FontWeight = FontWeight.SemiBold;
        var existingRow = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        skipButton = new Button { Classes = { "plain" }, Content = CoverTexts.AutoSkipExisting.Now, MinHeight = 30 };
        addButton = new Button { Classes = { "plain" }, Content = CoverTexts.AutoAddExisting.Now, MinHeight = 30 };
        skipButton.Click += (_, _) => SetSkip(true);
        addButton.Click += (_, _) => SetSkip(false);
        existingRow.Children.Add(skipButton);
        existingRow.Children.Add(addButton);
        Page.Children.Add(existingRow);

        // 3. Moving thumbnail & queue notes
        Line(CoverTexts.AutoClipNote.Format(AppState.Settings.Get(AppSettings.ClipSeconds)), 12, subtle: true, top: 12);
        Line(CoverTexts.AutoQueueNote.Now, 12, subtle: true, top: 4);

        // 4. Actions
        Action(WorkTexts.Cancel.Now, Close);
        enqueueButton = Action(CoverTexts.AutoEnqueue.Now, () => Choose(straight: false));
        nowButton = Action(CoverTexts.AutoMakeNow.Now, () => Choose(straight: true), main: true);
        Finish();

        SetCount(AppState.Settings.Get(AppSettings.AutoCoverCount));
        SetSkip(true);

        if (initialVideos != null) {
            videos = initialVideos;
            targetLine.Text = TextRules.KeepWords(CoverTexts.AutoTargetVideos.Format(videos.Count));
            enqueueButton.IsEnabled = nowButton.IsEnabled = videos.Count > 0;
        } else if (folderPath != null) {
            targetLine.Text = TextRules.KeepWords(CoverTexts.AutoScanning.Now);
            enqueueButton.IsEnabled = nowButton.IsEnabled = false;
            _ = ScanFolderAsync(folderPath, catalog);
        }
    }

    void Choose(bool straight) {
        if (videos.Count == 0) return;
        Chosen = (videos, count, skipExisting, straight);
        Close();
    }

    async Task ScanFolderAsync(string folderPath, Catalog catalog) {
        List<string> found = [];
        try {
            found = await catalog.Disk.Run(folderPath, WorkRank.OnScreen, () => {
                var list = new List<string>();
                if (!Directory.Exists(folderPath)) return list;
                foreach (string file in Directory.EnumerateFiles(folderPath)) {
                    if (FileKinds.Of(Path.GetFileName(file)) == MediaKind.Video) list.Add(file);
                }
                list.Sort(StringComparer.CurrentCultureIgnoreCase);
                return list;
            }).ConfigureAwait(false);
        } catch (Exception problem) {
            ErrorLog.Quiet(problem);
        }
        Dispatcher.UIThread.Post(() => {
            if (closed) return;
            videos = found;
            string name = PathText.NameOf(folderPath);
            if (name.Length == 0) name = folderPath;
            targetLine.Text = TextRules.KeepWords(found.Count > 0
                ? CoverTexts.AutoTargetFolder.Format(name, found.Count)
                : CoverTexts.AutoNoVideos.Now);
            enqueueButton.IsEnabled = nowButton.IsEnabled = found.Count > 0;
        });
    }

    void SetCount(int n) {
        count = Math.Clamp(n, 1, 4);
        syncingBox = true;
        countBox.Text = count.ToString(CultureInfo.InvariantCulture);
        syncingBox = false;
        UpdateCountButtons();
    }

    void UpdateCountButtons() {
        for (int i = 0; i < countButtons.Length; i++)
            countButtons[i].Classes.Set("chosen", i + 1 == count);
    }

    void SetSkip(bool skip) {
        skipExisting = skip;
        skipButton.Classes.Set("chosen", skip);
        addButton.Classes.Set("chosen", !skip);
    }

    public static async Task<(IReadOnlyList<string> Videos, int CountPerVideo, bool SkipExisting, bool Straight)?> AskForFolder(
        Window owner, Catalog catalog, string folderPath) {
        var dialog = new AutoCoverWindow(null, folderPath, catalog);
        await dialog.ShowUntilClosed(owner);
        return dialog.Chosen;
    }
}
