using System.Runtime.CompilerServices;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// The bookkeeping of one editor's re-measuring: how many frames are still owed a measure, and whether a
/// measure is running (a measure can change the scroller, which asks for a measure).
/// </summary>
public sealed class EditorRemeasure(int frames)
{
    private int _pending;
    private bool _measuring;

    /// <summary>The text changed: owe a measure on each of the next frames. True when a frame callback must be added.</summary>
    public bool Arm()
    {
        bool add = _pending <= 0;
        _pending = frames;
        return add;
    }

    /// <summary>A frame has been measured. True keeps the frame callback, false ends it.</summary>
    public bool Tick()
    {
        if (_pending <= 0)
        {
            return false;
        }

        _pending--;
        return _pending > 0;
    }

    /// <summary>False when a measure is already running.</summary>
    public bool TryEnter()
    {
        if (_measuring)
        {
            return false;
        }

        _measuring = true;
        return true;
    }

    public void Exit() => _measuring = false;
}

/// <summary>
/// Backend gaps 25 and 27 (spike S6, RESULT.md "3. Editor", "Auto-size, precisely"). A MAUI
/// <c>ScrollView</c> does not size to its content on GTK4 and <c>Editor.AutoSize</c> does nothing useful, so
/// something has to set the height of the scroller around a composer's editor. Measuring in
/// <c>TextChanged</c> alone misses a multi-line paste, because the text view lays it out later (three pasted
/// lines stayed one line high); and when a line is added GTK scrolls to the caret before the box has grown
/// and stays there (two lines showed as one, the first scrolled away).
/// <para>
/// So, when the editor's text changes and when it is first shown: measure its natural height through its
/// handler at once and on each of the next three frames, and whenever the enclosing scrolled window's
/// vertical adjustment changes, and when the editor's width changes. The head is handed the height and applies it (it clamps it and sets its
/// scroll view's height); when it says everything fits, the scroller is put back at the top, at once and again
/// after the next dispatch. The enclosing scrolled window also gets
/// <see cref="Gtk4Stylesheet.EditorScrollerClass"/>, which is how the stylesheet finds its scroll bar.
/// </para>
/// <para>
/// The editor needs <c>AutoSize="TextChanges"</c>: with the default, MAUI's <c>Editor</c> answers a measure at the same width with its first
/// answer, before it reaches the handler, and the box never grew (issue #83). And it must be the scroll view's own content: with a layout
/// between them GTK scrolls a viewport around the text view, which doesn't follow the caret.
/// </para>
/// Delete when a <c>ScrollView</c> around an <c>Editor</c> grows with it on GTK4.
/// </summary>
public static class EditorDoesNotGrowWithItsText
{
    // RESULT.md: "again on each of the next three frames".
    private const int FramesToRemeasure = 3;

    // GTK sizes are whole pixels, so an extent this much over the page still fits.
    private const double FitTolerance = 0.5;

    private const double ScrollTop = 0;

    private static readonly ConditionalWeakTable<Gtk.Widget, Tracker> Trackers = [];

    /// <param name="applyNaturalHeight">Given the editor and its natural height; applies it and returns true when all the text then fits.</param>
    public static void Register(Func<BindableObject, double, bool> applyNaturalHeight) =>
        EditorHandler.Mapper.AppendToMapping(nameof(IText.Text), (handler, _) =>
        {
            if (handler.PlatformView is not { } native)
            {
                return;
            }

            if (!Trackers.TryGetValue(native, out Tracker? tracker))
            {
                tracker = new Tracker(native, handler, applyNaturalHeight);
                Trackers.Add(native, tracker);
                native.OnMap += (_, _) => tracker.TextChanged();
            }

            tracker.TextChanged();
        });

    /// <summary>The editor's current width when it has been laid out, else no constraint.</summary>
    public static double WidthConstraint(double currentWidth) => currentWidth > 0 ? currentWidth : double.PositiveInfinity;

    /// <summary>The height was measured at one width and the editor now has another.</summary>
    public static bool ShouldRemeasureForWidth(double measuredAt, double width) => Math.Abs(width - measuredAt) > FitTolerance;

    /// <summary>Everything fits, so any scroll offset is GTK having followed the caret before the box grew.</summary>
    public static bool ShouldResetNow(double scrollValue) => scrollValue != ScrollTop;

    /// <summary>After the box has had a dispatch to grow: reset only if the scroller agrees that everything fits.</summary>
    public static bool ShouldResetAfterDispatch(double scrollValue, double upper, double pageSize) =>
        scrollValue != ScrollTop && upper <= pageSize + FitTolerance;

    private static Gtk.ScrolledWindow? EnclosingScroller(Gtk.Widget widget)
    {
        for (Gtk.Widget? parent = widget.GetParent(); parent is not null; parent = parent.GetParent())
        {
            if (parent is Gtk.ScrolledWindow scroller)
            {
                return scroller;
            }
        }

        return null;
    }

    private sealed class Tracker(Gtk.Widget native, IElementHandler handler, Func<BindableObject, double, bool> applyNaturalHeight)
    {
        private readonly EditorRemeasure _remeasure = new(FramesToRemeasure);
        private readonly OncePerInstance<Gtk.Adjustment> _watched = new();
        private double _measuredAt = double.NaN;
        private bool _watchingWidth;

        public void TextChanged()
        {
            // Not in the widget tree yet: there is no frame clock and no scroller. OnMap comes back here.
            if (native.GetParent() is null)
            {
                return;
            }

            Measure();
            if (_remeasure.Arm())
            {
                native.AddTickCallback((_, _) =>
                {
                    Measure();
                    return _remeasure.Tick();
                });
            }
        }

        private void Measure()
        {
            if (handler.VirtualView is not BindableObject editor || editor is not IView view || !_remeasure.TryEnter())
            {
                return;
            }

            try
            {
                Gtk.Adjustment? adjustment = Watch(EnclosingScroller(native));

                WatchWidth(editor);

                // Through the handler, which clears the size request first; a bare gtk_widget_measure never shrinks.
                _measuredAt = view.Frame.Width;
                double natural = view.Measure(WidthConstraint(view.Frame.Width), double.PositiveInfinity).Height;
                if (!applyNaturalHeight(editor, natural) || adjustment is null)
                {
                    return;
                }

                if (ShouldResetNow(adjustment.GetValue()))
                {
                    adjustment.SetValue(ScrollTop);
                }

                editor.Dispatcher.Dispatch(() =>
                {
                    if (ShouldResetAfterDispatch(adjustment.GetValue(), adjustment.GetUpper(), adjustment.GetPageSize()))
                    {
                        adjustment.SetValue(ScrollTop);
                    }
                });
            }
            finally
            {
                _remeasure.Exit();
            }
        }

        /// <summary>
        /// The window can lay the editor out narrow before it has its size, and a measure then never comes again: the
        /// reply input stayed 26 px high instead of 22.5 (CI run 47016839797). Its natural height depends on its width,
        /// so a new width is measured again.
        /// </summary>
        private void WatchWidth(BindableObject editor)
        {
            if (_watchingWidth || editor is not VisualElement element)
            {
                return;
            }

            _watchingWidth = true;
            element.SizeChanged += (_, _) =>
            {
                if (ShouldRemeasureForWidth(_measuredAt, element.Width))
                {
                    Measure();
                }
            };
        }

        /// <summary>Marks the scroller for the stylesheet and measures again whenever its extent or page changes.</summary>
        private Gtk.Adjustment? Watch(Gtk.ScrolledWindow? scroller)
        {
            if (scroller?.GetVadjustment() is not { } adjustment)
            {
                return null;
            }

            if (_watched.TryClaim(adjustment))
            {
                scroller.AddCssClass(Gtk4Stylesheet.EditorScrollerClass);
                adjustment.OnChanged += (_, _) => Measure();
            }

            return adjustment;
        }
    }
}
