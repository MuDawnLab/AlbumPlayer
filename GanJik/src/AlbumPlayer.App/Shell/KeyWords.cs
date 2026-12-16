using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The words of a button with its key behind them: "원래대로(Z)". The brackets come right after the words (<see
/// cref="KeyNames.Behind"/>), pale, as big as the words. A button with no key has no brackets. Every button that
/// writes its key writes it through here.
/// </summary>
public static class KeyWords {
    /// <summary>A text for a button's content, written like that.</summary>
    public static TextBlock Make(string words = "", string key = "") {
        var text = new TextBlock { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        Write(text, words, key);
        return text;
    }

    /// <summary>Writes the words and the key into the text; nothing is made again while both are what it shows.
    /// <paramref name="pale"/>: false on a button filled with the accent color, where the key keeps the words' color.</summary>
    public static void Write(TextBlock text, string words, string key, bool pale = true, bool compact = false) {
        string behind = compact && key.Length > 0 ? "  " + key : KeyNames.Behind(key);
        if (text.Tag is Shown was && was.Words == words && was.Behind == behind) return;
        text.Tag = new Shown(words, behind);
        var inlines = text.Inlines!;
        inlines.Clear();
        inlines.Add(new Run(words));
        if (behind.Length == 0) return;
        var run = new Run(behind);
        if (compact) run.FontSize = 10;
        // (The pale color of the theme in force, also when it changes.)
        if (pale) run[!TextElement.ForegroundProperty] = text.GetResourceObservable("Subtle").ToBinding();
        inlines.Add(run);
    }

    /// <summary>What the text shows now, as one string ("원래대로(Z)").</summary>
    public static string Of(TextBlock text) => text.Tag is Shown shown ? shown.Words + shown.Behind : text.Text ?? "";

    sealed record Shown(string Words, string Behind);
}
