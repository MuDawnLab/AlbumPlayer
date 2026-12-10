using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Templates;
using Avalonia.Styling;
using AlbumPlayer.Core;

namespace AlbumPlayer.App.Shell;

/// <summary>
/// The toolkit has a title strip of its own for windows that are full screen to it: when the pointer touches the top
/// line of the screen it comes down over whatever the window shows there. Our windows draw their own title bar, so
/// that strip has no words and no buttons: it was a blank white band over our title bar, until the pointer left it.
/// (the person: in and out of full screen with Enter, and "the title bar is only white, with no buttons": the large
/// view was maximized over a folder window in full screen, where a maximized window is full screen to the toolkit, see
/// AppWindow.CoversMonitor. The folder window itself in full screen had it too.) So our windows are made without it.
/// </summary>
static class OwnDecorations {
    public static void Use(Application app) {
        var key = typeof(WindowDrawnDecorations);
        if (!app.TryGetResource(key, null, out object? found)) { ErrorLog.Quiet(new InvalidOperationException("the toolkit's window frame has no theme")); return; }
        for (var theme = found as ControlTheme; theme != null; theme = theme.BasedOn)
            foreach (var one in theme.Setters)
                if (one is Setter { Property: { } property, Value: IWindowDrawnDecorationsTemplate whole } && property == WindowDrawnDecorations.TemplateProperty) {
                    app.Styles.Add(new Style(x => x.OfType<WindowDrawnDecorations>()) { Setters = { new Setter(WindowDrawnDecorations.TemplateProperty, new WithoutStrip(whole)) } });
                    return;
                }
        ErrorLog.Quiet(new InvalidOperationException("the toolkit's window frame has no template"));
    }

    /// <summary>The toolkit's own frame, without the strip.</summary>
    sealed class WithoutStrip(IWindowDrawnDecorationsTemplate whole) : IWindowDrawnDecorationsTemplate {
        object? ITemplate.Build() => Build();
        public TemplateResult<WindowDrawnDecorationsContent> Build() {
            var built = whole.Build();
            built.Result.FullscreenPopover = null;
            return built;
        }
    }
}
