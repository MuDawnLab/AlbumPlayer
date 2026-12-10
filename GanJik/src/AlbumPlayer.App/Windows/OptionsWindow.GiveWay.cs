using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

// Under '영상을 보는 동안 고른 프로그램이 양보하기' while it is on: the programs chosen, each with [빼기], and [지금 켜져 있는 프로그램에서 고르기],
// which lists the programs running now, the ones using the most memory first, to add or take off with one click.
// Nothing is asked of the programs but their names, how many copies run and the memory they use.
public sealed partial class OptionsWindow {
    // How many of the programs running now are listed (the rest use less memory).
    const int RunningShown = 20;

    Control GiveWayPicker(Setting setting, Page on) {
        var label = Words(T("우선순위를 낮출 프로그램", "Programs that give way"), 13, bold: true);
        var chosen = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var none = Words(T("아직 고른 프로그램이 없어요. 아래 버튼을 눌러 지금 켜져 있는 프로그램에서 골라 주세요.", "No program is chosen yet. Press the button below to choose from the programs running now."), 13, true);
        none.Margin = new Thickness(0, 6, 0, 0);
        var list = new StackPanel { Spacing = 6, Margin = new Thickness(0, 10, 0, 0), IsVisible = false };
        var said = Words("", 13, true);
        said.Margin = new Thickness(0, 8, 0, 0);
        said.IsVisible = false;
        IReadOnlyList<GiveWay.Running> running = [];
        var panel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };

        static IReadOnlyList<string> Names() => AppSettings.GiveWayNames(AppState.Settings.Get(AppSettings.GiveWayPrograms));
        void Keep(IEnumerable<string> names) {
            NoteSaved(setting.Id);
            AppState.Change(AppSettings.GiveWayPrograms, string.Join('|', names));
            Update();
        }
        void Toggle(string name) {
            var names = Names().ToList();
            int at = names.FindIndex(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) names.RemoveAt(at); else names.Add(name);
            Keep(names);
        }

        var pick = new Button { Classes = { "plain", "chosen" }, Content = T("지금 켜져 있는 프로그램에서 고르기", "Choose from the programs running now"), Margin = new Thickness(0, 10, 0, 0) };
        pick.Click += async (_, _) => {
            pick.IsEnabled = false;
            try {
                // (Off the screen thread: the programs' files are read for their names.)
                running = await Task.Run(GiveWay.Now);
                if (closed) return;
                said.IsVisible = false;
                if (running.Count == 0) { said.Text = TextRules.KeepWords(T("켜져 있는 프로그램을 읽지 못했어요.", "The programs running now could not be read.")); said.IsVisible = true; }
                DrawRunning();
            } catch (Exception problem) { ErrorLog.Quiet(problem); }
            finally { if (!closed) pick.IsEnabled = true; }
        };

        void DrawRunning() {
            list.Children.Clear();
            var names = Names();
            foreach (var program in running.Take(RunningShown)) {
                bool isChosen = names.Contains(program.Name, StringComparer.OrdinalIgnoreCase);
                string title = (isChosen ? "✓  " : "") + program.Title;
                string detail = program.Name + ".exe  ·  " + FileTexts.Bytes(program.Bytes) + (program.Copies > 1 ? L.PF("  ·  {0}개", "  ·  {0} running", program.Copies.ToString("N0", L.Culture)) : "");
                var titleBlock = Words(title, 14, bold: true);
                if (isChosen) titleBlock.Classes.Add("accent");
                var tile = new Button { Classes = { "choice" }, Content = new StackPanel { Children = { titleBlock, Words(detail, 12.5, true) } } };
                if (isChosen) tile.Classes.Add("chosen");
                AutomationProperties.SetName(tile, program.Title);
                string name = program.Name;
                tile.Click += (_, _) => Toggle(name);
                list.Children.Add(tile);
            }
            list.IsVisible = list.Children.Count > 0;
        }

        void Show() {
            bool onNow = AppState.Settings.Get(AppSettings.GiveWay);
            panel.IsVisible = onNow;
            if (!onNow) return;
            var names = Names();
            chosen.Children.Clear();
            foreach (string name in names) {
                var take = new Button { Classes = { "plain" }, Content = name + "  ✕" };
                AutomationProperties.SetName(take, L.PF("{0} 빼기", "Remove {0}", name));
                ToolTip.SetTip(take, T("이 프로그램은 우선순위를 낮추지 않게 해요.", "This program no longer gives way."));
                string one = name;
                take.Click += (_, _) => Toggle(one);
                chosen.Children.Add(take);
            }
            chosen.IsVisible = names.Count > 0;
            none.IsVisible = names.Count == 0;
            if (list.IsVisible) DrawRunning();
        }

        foreach (var part in new Control[] { label, chosen, none, pick, said, list }) panel.Children.Add(part);
        Show();
        on.Updates.Add(Show);
        return panel;
    }
}
