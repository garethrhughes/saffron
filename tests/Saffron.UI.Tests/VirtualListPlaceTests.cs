using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.UI.Controls;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Re-check of 476eff0, n2, held at the list itself (feature 0023's brief): rows removed above the view, as a live
/// output's window slides, leave the view on the row it showed.
/// </summary>
public sealed class VirtualListPlaceTests
{
    private const double RowHeight = 20;

    [Fact]
    public void A_list_scrolled_up_keeps_its_row_when_rows_above_it_are_removed()
    {
        VirtualRows<string> rows = new();
        rows.Reset(Enumerable.Range(0, 100).Select(number => "line " + number));
        List<Action> posted = [];
        List<double> asked = [];
        VirtualList list = new() { FixedRowHeight = RowHeight, RowTemplate = new Lines(), Source = rows, Post = posted.Add };
        ((IScrollViewController)list).ScrollToRequested += (_, args) => asked.Add(args.ScrollY);
        ((IView)list).Arrange(new Rect(0, 0, 400, 200));
        ((IScrollViewController)list).SetScrolledPosition(0, 1800);
        ((IScrollViewController)list).SetScrolledPosition(0, 800);
        Run(posted);
        asked.Clear();

        rows.RemoveRange(0, 10);
        Run(posted);

        // Row 40 was at the top; it is row 30 now, 200 px higher.
        list.StickToBottom.ShouldBeFalse();
        asked.ShouldBe([600]);
    }

    private static void Run(List<Action> posted)
    {
        Action[] now = [.. posted];
        posted.Clear();
        foreach (Action action in now)
        {
            action();
        }
    }

    private sealed class Lines : IVirtualRowTemplate
    {
        public object KeyOf(object row) => "line";

        public View Create(object key) => new Label();
    }
}
