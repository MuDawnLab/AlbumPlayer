using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Media.Mpv;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

// Which speaker each monitor's sound comes from: a card for each monitor that is connected. The speakers are read
// behind, and only when a page that shows them is opened; their cards come when they have been read.
public sealed partial class OptionsWindow {
    /// <summary>Stands in a chapter for the cards of the monitors; what they are changes with what is plugged in.</summary>
    sealed class Speakers {
        public List<Setting> Settings = [];
    }

    // As they were read last, also by an earlier window of this run.
    static IReadOnlyList<(string Device, string Name)>? speakersNow;
    static long speakersAt = -10000;
    bool speakersAsked, closed;
    string speakersSign = "";
    readonly Speakers speakers = new();

    /// <summary>The checks put their own monitors and speakers here.</summary>
    internal static Func<IReadOnlyList<(string Device, string Name)>> ReadSpeakers = SpeakerList.Read;
    internal static Func<List<MonitorSpot>> ReadMonitors = Monitors.All;
    internal static void ForgetSpeakersForChecks() { speakersNow = null; speakersAt = -10000; }
    internal IReadOnlyList<Control> SpeakerCardsForChecks => (pages.GetValueOrDefault("large.sub") ?? pages.GetValueOrDefault("large"))?.Cards.Children.OfType<StackPanel>().FirstOrDefault(p => p.Tag is Speakers)?.Children.ToList() ?? [];

    static IEnumerable<Setting> SettingsOf(Section section) =>
        section.Items.SelectMany(SettingsInItem);

    static IEnumerable<Setting> SettingsInItem(object item) => item switch {
        Setting one => [one],
        Speakers many => many.Settings,
        FoldGroup fold => fold.Items.SelectMany(SettingsInItem),
        _ => Enumerable.Empty<Setting>(),
    };

    // Asked for when a page that shows them opens, and when the window comes to the front again.
    void AskSpeakers() {
        // (A search looks in the monitors' cards too.)
        if (finding == null && currentSection?.Id is not ("large.sub" or "large" or "all")) return;
        if (speakersAsked || Environment.TickCount64 - speakersAt < 3000) { UseSpeakers(); return; }
        speakersAsked = true;
        UseSpeakers();
        Task.Run(() => {
            try { return ReadSpeakers(); } catch (Exception problem) { ErrorLog.Quiet(problem); return null; }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() => {
            speakersAsked = false;
            if (task.Result == null) return;
            speakersNow = task.Result;
            speakersAt = Environment.TickCount64;
            if (!closed) UseSpeakers();
        }), TaskScheduler.Default);
    }

    // The cards are made anew only when a monitor or a speaker has come or gone.
    void UseSpeakers() {
        if (speakersNow is not { } list) return;
        var monitors = ReadMonitors();
        string sign = L.Code + "\n" + string.Join("\n", monitors) + "\n" + string.Join("\n", list);
        if (sign == speakersSign) return;
        speakersSign = sign;
        var choices = new List<Choice> { new(ViewerTexts.InfoDefaultSpeaker.Now, T("Windows에서 기본으로 정한 스피커로 소리가 나와요.", "The sound comes from the speaker set as the default in Windows.")) };
        choices.AddRange(list.Select(s => new Choice(s.Name)));
        bool sideBySide = monitors.Count == 2 && monitors[0].Monitor.Left != monitors[1].Monitor.Left;
        speakers.Settings = monitors.Select((monitor, n) => {
            string key = monitor.Key;
            string name = PlaceName(n, monitors.Count, sideBySide) + $" ({monitor.Monitor.Right - monitor.Monitor.Left}×{monitor.Monitor.Bottom - monitor.Monitor.Top})";
            return new Setting {
                Id = "speaker" + n, LagAt = _ => Lags.None, Title = L.PF("{0}의 소리는 어디로 내보낼까요?", "Where should the sound of the {0} go?", name), Choices = [.. choices], Default = 0,
                Get = () => {
                    string device = SpeakerChoices.DeviceFor(AppState.Settings, key);
                    if (device.Length == 0) return 0;
                    for (int i = 0; i < list.Count; i++) if (list[i].Device == device) return i + 1;
                    return -1;
                },
                Set = i => { if (i == 0) SpeakerChoices.Choose(key, "", ""); else SpeakerChoices.Choose(key, list[i - 1].Device, list[i - 1].Name); },
                Missing = () => SpeakerChoices.NameFor(AppState.Settings, key) + T(" (지금은 연결되어 있지 않아서 Windows 기본 스피커로 나와요)", " (not connected now, so the Windows default speaker plays)"),
            };
        }).ToList();
        RedrawSpeakers();
        // (A search that shows looks in them again.)
        if (finding != null) { ShowFound(finding, toTop: false); return; }
        // (The overview shows them too.)
        if (currentSection is { Id: "all" } allSec) {
            double at = scroller.Offset.Y;
            Show(allSec, false);
            FillAll();
            UpdateLayout();
            scroller.Offset = new Vector(0, at);
        }
    }

    static string PlaceName(int index, int count, bool sideBySide) => count switch {
        1 => T("모니터", "Monitor"),
        2 when sideBySide => index == 0 ? T("왼쪽 모니터", "Left monitor") : T("오른쪽 모니터", "Right monitor"),
        2 => index == 0 ? T("위쪽 모니터", "Upper monitor") : T("아래쪽 모니터", "Lower monitor"),
        _ => L.PF("왼쪽에서 {0}번째 모니터", "Monitor {0} from the left", index + 1),
    };

    Action? redrawSpeakers;
    void RedrawSpeakers() => redrawSpeakers?.Invoke();

    StackPanel DrawSpeakers(Page on) {
        var place = new StackPanel { Tag = speakers };
        var mine = new Page();
        void Fill() {
            mine.Updates.Clear();
            place.Children.Clear();
            foreach (var setting in speakers.Settings) place.Children.Add(DrawSetting(setting, mine));
        }
        redrawSpeakers = Fill;
        Fill();
        on.Updates.Add(() => { foreach (var update in mine.Updates.ToArray()) update(); });
        return place;
    }
}
