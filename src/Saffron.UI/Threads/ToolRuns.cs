using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// Which rows of a thread draw nothing, and where each tool call is in the box it shares with the calls next to it (feature 0002, section 6.2;
/// DELTA-2026-12-27-tool-rows). A box ends only at something that is drawn: a reply with no words yet, or none at all, takes no room between two calls.
/// </summary>
internal static class ToolRuns
{
    /// <summary>Has <paramref name="rows"/> place each row before its list is told of it.</summary>
    public static VirtualRows<TranscriptRow> Follow(VirtualRows<TranscriptRow> rows)
    {
        rows.Placing = (start, count) => Place(rows, start, count);
        return rows;
    }

    /// <summary>
    /// Places the rows in <c>[start, start + count)</c>, which came or changed, and those on both sides that their coming changes. Returns the rows whose height it
    /// changed.
    /// </summary>
    private static List<int> Place(VirtualRows<TranscriptRow> rows, int start, int count)
    {
        // Back over replies with no words to the call they follow, and on to the call after them: the words that end the walk also end a box.
        int from = start;
        while (from > 0 && IsWordless(rows[from - 1]))
        {
            from--;
        }

        from = from > 0 && rows[from - 1] is ToolCallRow ? from - 1 : from;
        int to = start + count;
        while (to < rows.Count && IsWordless(rows[to]))
        {
            to++;
        }

        to = to < rows.Count && rows[to] is ToolCallRow ? to + 1 : to;

        SortedSet<int> changed = [];
        for (int index = from; index < to;)
        {
            index = PlaceReply(rows, index, to, changed);
        }

        for (int index = from; index < to; index++)
        {
            if (rows[index] is not ToolCallRow call)
            {
                continue;
            }

            GroupPosition position = (IsAfterCall(rows, index), IsBeforeCall(rows, index)) switch
            {
                (false, false) => GroupPosition.Only,
                (false, true) => GroupPosition.First,
                (true, true) => GroupPosition.Middle,
                _ => GroupPosition.Last,
            };
            if (call.Position != position)
            {
                call.Position = position;
                changed.Add(index);
            }
        }

        return [.. changed];
    }

    /// <summary>Says of each row of the reply at <paramref name="index"/> whether it draws anything. Returns the index after them.</summary>
    private static int PlaceReply(VirtualRows<TranscriptRow> rows, int index, int to, SortedSet<int> changed)
    {
        if (!IsOfReply(rows[index]))
        {
            return index + 1;
        }

        long seq = rows[index].Seq;

        // The rows before it that have words were not walked over: the reply is one with words then.
        bool hasWords = index > 0 && rows[index - 1].Seq == seq && IsOfReply(rows[index - 1]) && !IsWordless(rows[index - 1]);
        bool isWriting = false;
        int end = index;
        for (; end < rows.Count && rows[end].Seq == seq && IsOfReply(rows[end]); end++)
        {
            hasWords |= !IsWordless(rows[end]);
            isWriting |= rows[end] is WritingRow or AgentBlockRow { IsClosed: false };
        }

        bool isAfterCall = IsAfterCall(rows, index);
        int last = Math.Min(end, to);
        for (; index < last; index++)
        {
            // After no call its model line stands, and its dots while it is written: they say that the agent is at work. White space it ended with is nothing.
            bool drawsNothing = !hasWords && (isAfterCall || (!isWriting && rows[index] is AgentBlockRow));
            if (rows[index].DrawsNothing != drawsNothing)
            {
                rows[index].DrawsNothing = drawsNothing;
                changed.Add(index);
            }
        }

        return last;
    }

    private static bool IsAfterCall(VirtualRows<TranscriptRow> rows, int index)
    {
        do
        {
            index--;
        }
        while (index >= 0 && rows[index].DrawsNothing);

        return index >= 0 && rows[index] is ToolCallRow;
    }

    private static bool IsBeforeCall(VirtualRows<TranscriptRow> rows, int index)
    {
        do
        {
            index++;
        }
        while (index < rows.Count && rows[index].DrawsNothing);

        return index < rows.Count && rows[index] is ToolCallRow;
    }

    private static bool IsOfReply(TranscriptRow row) => row is ModelLineRow or AgentBlockRow or WritingRow or InterruptedRow;

    private static bool IsWordless(TranscriptRow row) => row switch
    {
        ModelLineRow or WritingRow => true,
        AgentBlockRow block => !HasWords(block),
        _ => false,
    };

    /// <summary>Something but white space: also a list item's bullet, and what is drawn without words (code's ground, a table's lines, a rule).</summary>
    private static bool HasWords(AgentBlockRow row) =>
        row.Kind is TextBlockKind.Code or TextBlockKind.Table or TextBlockKind.Rule
        || (row.Block is { } block
            ? block.Marker is { Length: > 0 } || block.Spans.Any(span => !string.IsNullOrWhiteSpace(span.Text))
            : !string.IsNullOrWhiteSpace(row.TailText));
}
