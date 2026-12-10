using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace AlbumPlayer.App.Faces;

/// <summary>One card of the list: how high it is (worked out, until it was made and measured), and how it is made.</summary>
internal sealed class FaceCard {
    /// <summary>How high it is in so much room, before it is made.</summary>
    public required Func<double, double> Guess { get; init; }
    public required Func<Control> Make { get; init; }
    /// <summary>It stays although it is out of sight (something is typed in it).</summary>
    public Func<bool>? Keep { get; init; }
    internal Control? Made;
    internal double Height = -1;
}

/// <summary>
/// Cards under one another. However many there are, only those on screen (and a little above and below) are made; the others
/// are only their height. A card that is measured higher or lower than was worked out moves nothing that is on screen.
/// </summary>
internal sealed class FaceList : Panel {
    const double Around = 320;
    // Cards made at one go take this long at most: the rest comes in the next moment, so scrolling never waits.
    const double MostMs = 5;

    IReadOnlyList<FaceCard> cards = [];
    readonly ScrollViewer scroller;
    Rect view;
    double widthMeasured = -1;
    bool waiting;

    public FaceList(ScrollViewer scroller) {
        this.scroller = scroller;
        EffectiveViewportChanged += (_, e) => {
            view = e.EffectiveViewport;
            Fill();
        };
    }

    public IReadOnlyList<FaceCard> Cards => cards;

    public void Show(IReadOnlyList<FaceCard> next) {
        foreach (var card in cards) card.Made = null;
        Children.Clear();
        cards = next;
        InvalidateMeasure();
        Fill();
    }

    double Room => widthMeasured > 0 ? widthMeasured : Bounds.Width > 0 ? Bounds.Width : 600;
    double HeightOf(FaceCard card) => card.Height >= 0 ? card.Height : card.Guess(Room);

    // Makes the cards that came into sight and lets go of those that left it.
    void Fill() {
        if (cards.Count == 0 || widthMeasured <= 0) return;
        double from = view.Top - Around, to = view.Bottom + Around, y = 0;
        var clock = Stopwatch.StartNew();
        bool changed = false, left = false;
        // Those really in sight first.
        for (int pass = 0; pass < 2; pass++) {
            y = 0;
            foreach (var card in cards) {
                double height = HeightOf(card);
                bool near = y + height >= from && y <= to, seen = y + height >= view.Top && y <= view.Bottom;
                y += height;
                if (pass == 0 && !near && card.Made is { } old && !(card.Keep?.Invoke() ?? false) && !old.IsKeyboardFocusWithin) {
                    card.Made = null;
                    Children.Remove(old);
                    changed = true;
                }
                if (card.Made != null || !(pass == 0 ? seen : near)) continue;
                if (clock.Elapsed.TotalMilliseconds > MostMs) { left = true; continue; }
                card.Made = card.Make();
                Children.Add(card.Made);
                changed = true;
            }
        }
        if (changed) InvalidateMeasure();
        if (left && !waiting) {
            waiting = true;
            Dispatcher.UIThread.Post(() => { waiting = false; Fill(); }, DispatcherPriority.Background);
        }
    }

    protected override Size MeasureOverride(Size available) {
        double width = double.IsInfinity(available.Width) ? 600 : available.Width;
        bool first = widthMeasured <= 0;
        if (Math.Abs(width - widthMeasured) > 0.5) {
            widthMeasured = width;
            foreach (var card in cards) card.Height = -1;
        }
        double total = 0, shift = 0;
        foreach (var card in cards) {
            double before = HeightOf(card);
            if (card.Made is { } made) {
                made.Measure(new Size(width, double.PositiveInfinity));
                card.Height = made.DesiredSize.Height;
                // (Above what is on screen: what is on screen stays where it is.)
                if (total + before <= view.Top) shift += card.Height - before;
            }
            total += HeightOf(card);
        }
        if (Math.Abs(shift) > 0.5) {
            double by = shift;
            Dispatcher.UIThread.Post(() => scroller.Offset = scroller.Offset.WithY(Math.Max(0, scroller.Offset.Y + by)), DispatcherPriority.Render);
        }
        if (first) Dispatcher.UIThread.Post(Fill, DispatcherPriority.Render);
        return new Size(width, total);
    }

    protected override Size ArrangeOverride(Size final) {
        double y = 0;
        foreach (var card in cards) {
            double height = HeightOf(card);
            card.Made?.Arrange(new Rect(0, y, final.Width, height));
            y += height;
        }
        return final;
    }

    internal int MadeForChecks => cards.Count(c => c.Made != null);
}
