using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Support;
using Shouldly;

namespace Saffron.UI.Tests.Selecting;

/// <summary>A panel, a page or a dialog laid out by a stand-in platform, with the pointer and the keys in the test's hand.</summary>
internal sealed class ShownPlace(Harness harness, View view, Func<TextSurface> surface, double width, double height)
{
    private readonly List<Action> _posted = [];
    private readonly HashSet<VirtualList> _lists = [];
    private readonly HashSet<ScrollView> _scrollers = [];

    public View View => view;

    private TextSurface Surface => surface();

    private TextDrag Pointer => TextDrag.GetDrag(Surface.Root)!;

    public void Do(Action act) => harness.Ui.Run(() =>
    {
        act();
        return true;
    });

    /// <summary>Lays it out, with what it has made since.</summary>
    public void Settle() => Do(() =>
    {
        for (int turn = 0; turn < 4; turn++)
        {
            LaidOut.Attach(view);
            foreach (VisualElement element in ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<VisualElement>())
            {
                if (element is VirtualList list && _lists.Add(list))
                {
                    list.Post = _posted.Add;
                }

                if (element is ScrollView scroller && _scrollers.Add(scroller))
                {
                    ((IScrollViewController)scroller).ScrollToRequested += (_, args) => ((IScrollViewController)scroller).SetScrolledPosition(args.ScrollX, args.ScrollY);
                }
            }

            ((IView)view).Measure(width, height);
            ((IView)view).Arrange(new Rect(0, 0, width, height));
            Action[] now = [.. _posted];
            _posted.Clear();
            Array.ForEach(now, static action => action());
            ManualDispatch.Pump();
            foreach (VirtualList list in _lists.Where(static list => list.Height > 0))
            {
                ((IView)list.Content!).Arrange(new Rect(0, 0, list.Width, list.Extent));
            }
        }
    });

    /// <summary>The views' texts, each as it is drawn, from top to bottom.</summary>
    public string[] Drawn
    {
        get
        {
            string[] drawn = [];
            Do(() => drawn = [.. Shown().Select(static one => Letters(one.Text.Text.Label)[one.Text.Text.Before..])]);
            return drawn;
        }
    }

    private IEnumerable<(TextRow Row, ShownText Text)> Shown()
    {
        TextOnScreen screen = new(Surface);
        return Surface.Areas.SelectMany(area => area.Rows.SelectMany(one => TextOnScreen.TextsOn(one.View, area) is { } drawn ? screen.TextsOf(drawn).Select(text => (one.Row, text)) : []));
    }

    public static string Letters(Label label) => label.FormattedText is { } styled ? string.Concat(styled.Spans.Select(static span => span.Text)) : label.Text ?? string.Empty;

    /// <summary>Where a letter of the first text that has <paramref name="words"/> is.</summary>
    public Point PointOf(string words, int letter = 0)
    {
        Point at = default;
        Do(() =>
        {
            (_, ShownText text) = Shown().First(one => Letters(one.Text.Text.Label).Contains(words, StringComparison.Ordinal));
            int from = Letters(text.Text.Label).IndexOf(words, StringComparison.Ordinal) - text.Text.Before;
            Rect place = TextOnScreen.PlaceOf(text, Math.Max(0, from + letter))!.Value;
            at = new Point(place.Left, place.Center.Y);
        });
        return at;
    }

    /// <summary>The middle of a view.</summary>
    public Point MiddleOf(VisualElement part)
    {
        Point at = default;
        Do(() => at = Surface.BoundsOf(part).Center);
        return at;
    }

    public TextPress Press(Point at, int count = 1, bool shift = false)
    {
        TextPress press = default;
        Do(() => press = Pointer.Pressed(new PointerSpot(at.X, at.Y, at.Y, shift), count));
        return press;
    }

    public bool PressSecond(Point at)
    {
        bool taken = false;
        Do(() => taken = SecondPress.GetPressed(Surface.Root)!(new PointerSpot(at.X, at.Y, at.Y, false)));
        return taken;
    }

    public bool Move(Point to)
    {
        bool selects = false;
        Do(() => selects = Pointer.Moved(new PointerSpot(to.X, to.Y, to.Y, false)));
        return selects;
    }

    public void Release() => Do(Pointer.Released);

    public void Drag(Point from, Point to)
    {
        Press(from);
        Move(to);
        Release();
    }

    public bool Key(KeyModifiers modifiers, string key)
    {
        bool used = false;
        Do(() => used = harness.Keyboard.Press(new KeyChord(modifiers, key)));
        return used;
    }

    /// <summary>Copy as Markdown: what of the selection goes as text and what as a block of code (AC-26).</summary>
    public async Task<string> MarkdownAsync(ThreadSelection selection)
    {
        int before = harness.Copied.Count;
        Do(() => _ = selection.CopyAsync(false, new MarkdownDouble()));
        await harness.Ui.Until(() => harness.Copied.Count > before);
        return harness.Copied[^1];
    }

    /// <summary>Ctrl+C, and what it put on the clipboard.</summary>
    public async Task<string> CopyAsync()
    {
        int before = harness.Copied.Count;
        Key(KeyModifiers.Primary, "C").ShouldBeTrue();
        await harness.Ui.Until(() => harness.Copied.Count > before);
        return harness.Copied[^1];
    }
}
