using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Settings;

namespace Saffron.UI.Threads;

/// <summary>
/// Directly over a card's buttons: how long the text is that they allow, where it may not all be on screen at once (feature 0049, AC-13; DQ-306, DQ-308, DQ-310): the
/// command, the input or the list, and under it what a server wrote. It says a length and never what was read. UI thread only.
/// </summary>
internal sealed class LengthLines : VerticalStackLayout
{
    private readonly MarkedLine _text;
    private readonly MarkedLine _server;

    // How high the row is without the line, and whether a box of it scrolls whatever the list's height.
    private double _highest;
    private bool _scrolls;

    /// <param name="drawn">Takes a label that shows a part of the card's text, and hands it back.</param>
    public LengthLines(Func<int, SelectableLabel, SelectableLabel> drawn)
    {
        Spacing = Metrics.ApprovalCard.Gap;
        _text = Line(TranscriptRowTemplate.CardLengthId, CardTexts.Length);
        _server = Line(TranscriptRowTemplate.CardServerLengthId, CardTexts.ServerLength);
        Add(_text);
        Add(_server);
        IsVisible = false;

        MarkedLine Line(string id, int part)
        {
            MarkedLine line = new(drawn(part, new SelectableLabel { StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop] })) { IsVisible = false };
            DesignId.SetId(line, id);
            return line;
        }
    }

    public void Show(string? text, string? server = null)
    {
        Say(_text, text);
        Say(_server, server);
        IsVisible = text is not null || server is not null;
    }

    /// <summary>Whether the text of <paramref name="row"/>, laid out so wide, may not all be on screen in a list so high.</summary>
    /// <param name="boxes">What scrolls by itself in it.</param>
    public bool MayNotFit(View row, string length, string? server, double width, double listHeight, params IEnumerable<ReadBox> boxes)
    {
        // Always measured without the line, so that the line itself never makes a card too high, and the answer is the same each time.
        Show(null, server);
        _highest = ((Microsoft.Maui.IView)row).Measure(width, double.PositiveInfinity).Height;
        _scrolls = boxes.Any(box => box.IsVisible && box.IsScrolling);
        bool mayNot = MayNotFit(listHeight);
        Show(mayNot ? length : null, server);
        return mayNot;
    }

    /// <summary>The same, for a list of another height.</summary>
    public bool MayNotFit(double listHeight) => _scrolls || listHeight <= 0 || _highest > listHeight;

    private static void Say(MarkedLine line, string? sentence)
    {
        line.Text = sentence ?? string.Empty;
        line.IsVisible = sentence is not null;
    }
}
