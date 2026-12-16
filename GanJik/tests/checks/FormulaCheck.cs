using System.Globalization;
using AlbumPlayer.App;
using AlbumPlayer.App.Background;
using AlbumPlayer.App.Shell;
using AlbumPlayer.App.Windows;
using AlbumPlayer.Core;
using AlbumPlayer.Data;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using static AlbumPlayer.Checks.Harness;

namespace AlbumPlayer.Checks;

public static partial class OptionsCheck {
    public static async Task Formulas() {
        var root = Path.Combine(Path.GetTempPath(), "AlbumPlayer.Checks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var paths = new AppPaths(root);
        AppState.UseForChecks(paths);
        var defs = AppSettings.All.ToDictionary(d => d.Key);
        var cards = new HashSet<string>();
        var numbers = new Dictionary<string, (SettingDef Def, string Min, string Max)>();
        async Task<SettingsSnapshot> Reopen(SettingsSnapshot snapshot) {
            var library = new LibraryStore(paths.LibraryDb);
            try { await library.SaveSettings(snapshot); }
            finally { library.Close(); await library.Closed; }
            library = new LibraryStore(paths.LibraryDb);
            try { return await library.LoadSettings(); }
            finally { library.Close(); await library.Closed; }
        }
        try {
            AppState.UseForChecks(Start(true));
            var w = new OptionsWindow();
            Place(w, 960, 660);
            w.Show();
            await Settle(w);
            var groups = w.SectionIds.Where(id => id.StartsWith("math.", StringComparison.Ordinal)).ToArray();
            Check(groups.Length == 6 && w.SectionIds.Last() == "math.cut", "six formula chapters at the end");
            int routes = 0;
            foreach (string group in groups) {
                w.Go(group, null);
                var page = w.PageForChecks();
                foreach (var card in page.Children.OfType<Border>().Where(c => c.Tag is string id && id.StartsWith("formula.", StringComparison.Ordinal))) {
                    string id = (string)card.Tag!;
                    cards.Add(id);
                    foreach (var link in All<Button>(card).Where(b => b.Tag is string t && t.StartsWith("source.", StringComparison.Ordinal)).ToArray()) {
                        string key = ((string)link.Tag!)[7..];
                        Click(link);
                        var source = w.PageForChecks();
                        var fold = All<Button>(source).FirstOrDefault(b => Equals(b.Tag, "formulas." + key));
                        if (fold == null || !fold.IsEffectivelyVisible) {
                            Fail("missing link " + key + " -> " + id + " in " + w.ChapterForChecks);
                            w.Go(group, null);
                            continue;
                        }
                        if (!All<Button>((Control)fold.Parent!).Any(b => Equals(b.Tag, "open." + id) && b.IsEffectivelyVisible)) Click(fold);
                        w.UpdateLayout();
                        var back = All<Button>((Control)fold.Parent!).Single(b => Equals(b.Tag, "open." + id));
                        if (key == AppSettings.AutoCoverCount.Key && id.EndsWith("WeightFace", StringComparison.Ordinal)) {
                            await Settle(w);
                            await Snap(w, "formula-source");
                        }
                        if (!back.IsEffectivelyVisible) Fail("hidden return " + id);
                        Click(back);
                        if (w.ChapterForChecks != group || !card.IsEffectivelyVisible || !card.Classes.Contains("located"))
                            Fail("return did not locate " + id);
                        routes++;
                        await Task.Delay(1);
                    }
                    var tune = All<Button>(card).FirstOrDefault(b => b.Content?.ToString()?.Contains("수치 조정") == true);
                    if (tune == null) { Say($"route {id} dedicated"); continue; }
                    Click(tune);
                    w.UpdateLayout();
                    var rows = All<StackPanel>(card).Where(p => p.Tag is string k && defs.ContainsKey(k)).ToArray();
                    foreach (var row in rows) {
                        var d = defs[(string)row.Tag!];
                        var (min,max) = d switch {
                            NumberSetting n => (n.Min.ToString(CultureInfo.InvariantCulture), n.Max.ToString(CultureInfo.InvariantCulture)),
                            DecimalSetting r => (r.WriteValue(r.Min), r.WriteValue(r.Max)),
                            _ => throw new InvalidOperationException(d.Key)
                        };
                        numbers.Add(d.Key,(d,min,max));
                        var input = All<TextBox>((Control)row.Parent!).Single();
                        if (!input.IsEffectivelyVisible || input.Text != d.DefaultText) Fail("initial " + d.Key + "=" + input.Text);
                        foreach (string value in new[] { min, max }) {
                            input.Text = value;
                            input.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, Source = input });
                            if (AppState.Settings.Text(d) != value || input.Text != value) Fail("input " + d.Key + " " + value + " got " + input.Text);
                        }
                        Say($"value {id} {d.Key} {min} {d.DefaultText} {max}");
                    }
                    Click(All<Button>(card).Single(b => b.Content?.ToString()?.Contains("이 식 기본값") == true));
                    if (rows.Any(row => AppState.Settings.IsChanged(defs[(string)row.Tag!]))) Fail("reset " + id);
                }
                w.UpdateLayout();
                Cut(w, page, "ko " + group);
                if (group == "math.auto") {
                    foreach (var mode in new[] { "auto", "single", "off" }) {
                        AppState.Change(AppSettings.AutoCoverShape, mode == "single" ? AppSettings.AutoShapeOne : AppSettings.AutoShapeVideo);
                        AppState.Change(AppSettings.WideTiles, mode != "off" ? "1" : "0");
                        w.Go(group, "formula." + AppSettings.TileShape.Key);
                        await Settle(w);
                        var current = page.Children.OfType<Border>().Single(b => Equals(b.Tag, "formula." + AppSettings.TileShape.Key));
                        Check(All<TextBlock>(current).Any(t => Says(t).Contains(mode == "auto" ? "3칸" : "한 칸")), "cell example " + mode);
                        await Snap(w, "formula-" + mode);
                    }
                }
            }
            Check(cards.Count == 37 && routes >= cards.Count && numbers.Count == 100, $"{cards.Count} formulas, {routes} routes, {numbers.Count} number fields");
            w.Close();
            foreach (string pass in new[] { "min", "max", "reset" }) {
                var s = Start(false);
                foreach (var (d,min,max) in numbers.Values) s = s.With(d, pass == "min" ? min : pass == "max" ? max : d.DefaultText);
                var light = new LightNumbers(2, .05, .9, 3, .015) { Mid = .78, Strength = .85, Step = 12, SheetCap = .48 };
                if (pass != "reset") s = s.With(AppSettings.LightRule, light.ToStored());
                var stored = await Reopen(s);
                AppState.UseForChecks(stored);
                Check(numbers.Values.All(row => stored.Text(row.Def) == s.Text(row.Def)) && stored.RuleNumbers == (pass == "reset" ? null : light),
                    "database reopen " + pass + " and nine brightness fields");
                if (pass == "min") continue;
                var again = new OptionsWindow();
                Place(again, 960, 660);
                again.Show();
                await Settle(again);
                foreach (string group in groups) {
                    again.Go(group, null);
                    var page = again.PageForChecks();
                    foreach (var button in All<Button>(page).Where(b => Equals(b.Content, "Tune numbers ▾")).ToArray()) Click(button);
                    again.UpdateLayout();
                    foreach (var row in All<StackPanel>(page).Where(p => p.Tag is string key && numbers.ContainsKey(key))) {
                        var def = numbers[(string)row.Tag!].Def;
                        if (All<TextBox>((Control)row.Parent!).Single().Text != stored.Text(def)) Fail("reopened number " + def.Key);
                    }
                    Cut(again, page, "en " + pass + " " + group);
                }
                again.Close();
            }
            await File.WriteAllTextAsync(paths.FaceLikenessFile, "0.62");
            var earlier = await Task.Run(() => FaceSearch.WithStoredLikeness(paths, Start(true)));
            var reset = earlier.WithStored(AppSettings.MathFaceLikeness.Key, AppSettings.MathFaceLikeness.DefaultText);
            var restored = await Reopen(reset);
            var after = await Task.Run(() => FaceSearch.WithStoredLikeness(paths, restored));
            Check(earlier.Get(AppSettings.MathFaceLikeness) == .62 && after.Get(AppSettings.MathFaceLikeness) == .36, "older face record does not override an explicit reset");
        } finally {
            AppState.ResetForChecks();
            MadeUp.Remove(root);
        }
    }
}
