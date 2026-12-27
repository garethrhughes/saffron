using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Rows added, taken away, changed and written to at random, always from the same seeds: after each change every row draws nothing, or has its place in a box, as a
/// plain walk over all the rows says, and what is drawn stands row under row with no gap (from the code review of 8b530fac).
/// </summary>
public sealed class ToolRunRandomTests
{
    static ToolRunRandomTests() => PopoverHeightTests.Prepare();

    private static bool Reply(TranscriptRow r) => r is ModelLineRow or AgentBlockRow or WritingRow or InterruptedRow;
    private static bool Words(TranscriptRow r) => r is InterruptedRow || (r is AgentBlockRow b && (b.Kind == TextBlockKind.Code || (b.Block is { } x ? x.Spans.Any(s => s.Text.Trim().Length > 0) : b.TailText.Trim().Length > 0)));

    private static (bool[] Hidden, GroupPosition?[] Pos) Oracle(IReadOnlyList<TranscriptRow> rows)
    {
        bool[] hidden = new bool[rows.Count];
        bool afterCall = false;
        for (int i = 0; i < rows.Count;)
        {
            if (!Reply(rows[i])) { afterCall = rows[i] is ToolCallRow; i++; continue; }
            int j = i;
            while (j < rows.Count && Reply(rows[j]) && rows[j].Seq == rows[i].Seq) { j++; }
            bool words = false, writing = false;
            for (int k = i; k < j; k++) { words |= Words(rows[k]); writing |= rows[k] is WritingRow or AgentBlockRow { IsClosed: false }; }
            for (int k = i; k < j; k++) { hidden[k] = !words && (afterCall || (!writing && rows[k] is AgentBlockRow)); }
            if (Enumerable.Range(i, j - i).Any(k => !hidden[k])) { afterCall = false; }
            i = j;
        }
        GroupPosition?[] pos = new GroupPosition?[rows.Count];
        int[] shown = [.. Enumerable.Range(0, rows.Count).Where(i => !hidden[i])];
        for (int n = 0; n < shown.Length; n++)
        {
            if (rows[shown[n]] is ToolCallRow)
            {
                bool a = n > 0 && rows[shown[n - 1]] is ToolCallRow, b = n < shown.Length - 1 && rows[shown[n + 1]] is ToolCallRow;
                pos[shown[n]] = a ? (b ? GroupPosition.Middle : GroupPosition.Last) : b ? GroupPosition.First : GroupPosition.Only;
            }
        }
        return (hidden, pos);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Whatever_changes_the_rows_are_placed_as_a_walk_over_all_of_them_places_them(bool scrolled)
    {
        Harness harness = new();
        int anchorsHeld = 0, checks = 0;
        // Seed 23 is one that finds a hidden row at the top that never gets its view.
        for (int seed = 10; seed < 28; seed++)
        {
            Random random = new(seed);
            VirtualRows<TranscriptRow> rows = ToolRuns.Follow(new());
            List<Action> posted = [];
            VirtualList list = new() { RowTemplate = new LaidOutRows(), Post = posted.Add, Overscan = scrolled ? 60 : 0, Source = rows };
            LaidOut.Attach(list);
            double height = scrolled ? 300 : 20000;
            double at = 0;
            ((IScrollViewController)list).ScrollToRequested += (_, a) => at = a.ScrollY;
            long seq = 1000;
            void Settle()
            {
                for (int k = 0; k < 6; k++)
                {
                    ((IView)list).Arrange(new Rect(0, 0, 600, height));
                    ((IView)list.Content).Arrange(new Rect(0, 0, 600, list.Extent));
                    Action[] now = [.. posted]; posted.Clear();
                    foreach (Action a in now) { a(); }
                    double to = Math.Clamp(at, 0, Math.Max(0, list.Extent - height));
                    if (to != list.ScrollY) { ((IScrollViewController)list).SetScrolledPosition(0, to); }
                }
            }
            TranscriptRow[] New()
            {
                long s = seq++;
                switch (random.Next(8))
                {
                    case 0: return [new UserMessageRow(s, "Hello there")];
                    case 1:
                    case 2: return [new AgentBlockRow(s, 0, new TextBlock(TextBlockKind.Paragraph, [new TextSpan(random.Next(2) == 0 ? " " : "words")])), .. random.Next(2) == 0 ? new TranscriptRow[] { new InterruptedRow(s) } : []];
                    case 3: return [new ModelLineRow(s, "Claude", "x"), new AgentBlockRow(s, 0, TextBlockKind.Paragraph), new AgentBlockRow(s, 1, new TextBlock(TextBlockKind.Paragraph, [new TextSpan("")]))];
                    default: return [new ToolCallRow(new ToolCallItem(s, "Read", random.Next(2) == 0 ? ToolKind.File : ToolKind.Command, "n.md", ToolCallStatus.Succeeded, random.Next(3) == 0 ? "a\nb" : null), GroupPosition.Only)];
                }
            }
            harness.Ui.Run(() =>
            {
                rows.Reset(Enumerable.Range(0, 25).SelectMany(_ => New()).Prepend(new UserMessageRow(1, "Top")));
                Settle();
                if (scrolled)
                {
                    at = Math.Floor(list.Extent / 2);
                    ((IScrollViewController)list).SetScrolledPosition(0, at); Settle();
                }
                return true;
            });
            for (int op = 0; op < 40; op++)
            {
                string did = "";
                harness.Ui.Run(() =>
                {
                    double topBefore = double.NaN; TranscriptRow? held = null;
                    if (scrolled && !list.StickToBottom)
                    {
                        for (int i = 0; i < rows.Count; i++)
                        {
                            if (list.RealisedViewAt(i) is { } v && v.Frame.Height > 0 && v.Frame.Top <= list.ScrollY - list.TopInset && v.Frame.Bottom > list.ScrollY - list.TopInset) { held = rows[i]; topBefore = v.Frame.Top - list.ScrollY; }
                        }
                    }
                    int heldAt = held is null ? -1 : rows.Rows.ToList().IndexOf(held);
                    double heldHeight = held is null ? 0 : list.RealisedViewAt(heldAt)!.Frame.Height;
                    // Insert only between items: never within a reply.
                    int Between() { int i = 1 + random.Next(rows.Count); while (i > 0 && i < rows.Count && rows[i].Seq == rows[i - 1].Seq) { i++; } return i; }
                    switch (random.Next(5))
                    {
                        case 0: { int i = Between(); rows.InsertRange(i, [.. Enumerable.Range(0, random.Next(1, 4)).SelectMany(_ => New())]); did = "insert " + i; break; }
                        case 1: { if (rows.Count < 2) { break; } int i = random.Next(rows.Count - 1); int n = Math.Min(random.Next(1, 4), rows.Count - i); rows.RemoveRange(i, n); did = $"remove {i},{n}"; break; }
                        case 2: { int i = rows.LastIndexOf(r => r is AgentBlockRow { IsClosed: false }); if (i >= 0) { ((AgentBlockRow)rows[i]).Append(random.Next(2) == 0 ? " " : "x"); rows.Invalidate(i); did = "append " + i; } break; }
                        case 3: { int i = rows.LastIndexOf(r => r is AgentBlockRow { IsClosed: false }); if (i >= 0) { rows.Replace(i, new AgentBlockRow(rows[i].Seq, 0, new TextBlock(random.Next(2) == 0 ? TextBlockKind.Code : TextBlockKind.Paragraph, [new TextSpan(random.Next(2) == 0 ? "" : "y")]))); did = "replace " + i; } break; }
                        default:
                            {
                                int[] calls = [.. Enumerable.Range(0, rows.Count).Where(i => rows[i] is ToolCallRow)];
                                if (calls.Length > 0) { int i = calls[random.Next(calls.Length)]; ((ToolCallRow)rows[i]).Update(new ToolCallItem(rows[i].Seq, "Read", ToolKind.Command, "n.md", ToolCallStatus.Succeeded, random.Next(2) == 0 ? "q" : null)); rows.Invalidate(i); did = "tail " + i; }
                                break;
                            }
                    }
                    if (rows.Count == 0) { return true; }
                    Settle();
                    (bool[] hidden, GroupPosition?[] pos) = Oracle(rows.Rows);
                    double end = double.NaN;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        string where = $"seed {seed} op {op} {did} row {i} {rows[i].GetType().Name}";
                        rows[i].DrawsNothing.ShouldBe(hidden[i], where);
                        if (rows[i] is ToolCallRow c) { c.Position.ShouldBe(pos[i]!.Value, where); }
                        View? view = list.RealisedViewAt(i);
                        if (hidden[i]) { view.ShouldBeNull(where); continue; }
                        if (!scrolled) { view.ShouldNotBeNull(where); }
                        if (view is null) { end = double.NaN; continue; }
                        if (rows[i] is ToolCallRow call) { view.Frame.Height.ShouldBe(Math.Ceiling(call.Height), where); }
                        if (!double.IsNaN(end)) { view.Frame.Top.ShouldBe(end, 0.01, where); }
                        end = view.Frame.Bottom;
                        checks++;
                    }
                    if (held is not null && rows.Rows.ToList().IndexOf(held) is >= 0 and int now && list.RealisedViewAt(now) is { } still && still.Frame.Height == heldHeight && !list.StickToBottom && list.ScrollY > 1 && list.ScrollY < list.Extent - height - 1)
                    {
                        (still.Frame.Top - list.ScrollY).ShouldBe(topBefore, 1.01, $"anchor seed {seed} op {op} {did} held {now}");
                        anchorsHeld++;
                    }
                    return true;
                });
            }
        }
        checks.ShouldBeGreaterThan(1000);
        if (scrolled) { anchorsHeld.ShouldBeGreaterThan(25, $"checks {checks}"); }
        harness.Dispose();
    }
}
