using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Viewer;
using AlbumPlayer.Core;
using AlbumPlayer.Windows;

namespace AlbumPlayer.App.Windows;

// "Change the brightness formula yourself": one line under the brightness types, and the formula with its numbers
// only once it is clicked.
public sealed partial class OptionsWindow {
    static Control LightFormulaFold(Setting setting, Page on) {
        var formula = new LightFormula(inViewer: false) { IsVisible = false, Margin = new Thickness(0, 10, 0, 0), MaxWidth = 380, HorizontalAlignment = HorizontalAlignment.Left };
        var open = new Button { Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) }.Label(LightTexts.Open);
        TextBlock.SetTextWrapping(open, Avalonia.Media.TextWrapping.Wrap);
        Tx.Follow(open, b => ToolTip.SetTip(b, TextRules.KeepWords(LightTexts.OpenTip.Now)));
        open.Click += (_, _) => open.Classes.Set("chosen", formula.IsVisible = !formula.IsVisible);
        return new StackPanel { Children = { open, formula } };
    }

    // Brightness types cycled by the 4 key (all five enabled by default): a toggle tile for each,
    // or off, in the key's order. At least one stays on.
    Control LightCyclePicker(Setting setting, Page on) {
        var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var last = Words(T("적어도 한 종류는 남아야 해요.", "At least one type has to stay."), 12.5, true);
        last.Margin = new Thickness(0, 6, 0, 0);
        last.IsVisible = false;
        var tiles = new List<(LightStyle Style, Button Tile, TextBlock Name)>();
        foreach (var style in Light.Order) {
            var name = Words("", 14, bold: true);
            var tile = new Button { Classes = { "choice" }, Content = name, MinWidth = 0 };
            AutomationProperties.SetName(tile, ViewerTexts.StyleName(style).Now);
            var one = style;
            tile.Click += (_, _) => {
                var now = AppState.Settings.LightCycle.ToList();
                if (now.Contains(one)) {
                    if (now.Count == 1) { last.IsVisible = true; return; }
                    now.Remove(one);
                } else now.Add(one);
                last.IsVisible = false;
                NoteSaved(setting.Id);
                AppState.Change(AppSettings.LightCycle, LightCycleSetting.Stored(now));
                Show();
            };
            tiles.Add((style, tile, name));
            row.Children.Add(tile);
        }
        void Show() {
            var now = AppState.Settings.LightCycle;
            foreach (var (style, tile, name) in tiles) {
                bool chosen = now.Contains(style);
                tile.Classes.Set("chosen", chosen);
                name.Classes.Set("accent", chosen);
                name.Classes.Set("subtle", !chosen);
                string text = (chosen ? "✓  " : "") + ViewerTexts.StyleName(style).Now;
                if (name.Text != text) name.Text = text;
            }
        }
        Show();
        on.Updates.Add(Show);
        return new StackPanel { Children = { row, last } };
    }

    // [Ask my AI]: what it does, and the button. While an AI is connected the panel asks it inside the app, so the words
    // say that instead of copying and pasting; they turn back when the connection goes.
    static Control AskAiCard() {
        var box = Box(false);
        var stack = new StackPanel { Spacing = 8 };
        box.Child = stack;
        stack.Children.Add(Heading(AskAiTexts.Ask.Now));
        static LocalText AboutNow() => AiClient.IsReady(AppState.Settings, AppState.Paths) ? AskAiTexts.AboutConnected : AskAiTexts.About;
        var shown = AboutNow();
        var about = Marked(Words(shown.Now, 14), shown.Now);
        stack.Children.Add(about);
        stack.Children.Add(new AskAiPanel(small: false));
        void Follow() => Dispatcher.UIThread.Post(() => {
            var now = AboutNow();
            if (now == shown) return;
            shown = now;
            about.Inlines?.Clear();
            about.Text = TextRules.KeepWords(now.Now);
        });
        box.AttachedToVisualTree += (_, _) => {
            AppState.SettingsChanged += Follow;
            AiConnectionNotice.Changed += Follow;
            Follow();
        };
        box.DetachedFromVisualTree += (_, _) => {
            AppState.SettingsChanged -= Follow;
            AiConnectionNotice.Changed -= Follow;
        };
        return box;
    }
}
