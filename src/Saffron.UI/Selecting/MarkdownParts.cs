using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;

namespace Saffron.UI.Selecting;

/// <summary>
/// What of a selection is whole blocks, plain text and calls, for the one who writes the Markdown (feature 0048, AC-4c): nothing here knows how that looks. Runs on any thread.
/// </summary>
internal static class MarkdownParts
{
    /// <summary>The Markdown; null when there is more than <paramref name="most"/> characters of it.</summary>
    public static PlainSelection? Of(IReadOnlyList<SelectedRow> rows, IReplyMarkdown markdown, int most)
    {
        List<CopiedPart> parts = [];
        long? reply = null;
        for (int index = 0; index < rows.Count; index++)
        {
            SelectedRow row = rows[index];
            foreach (ReplyBlock passed in row.Passed)
            {
                Add(passed);
            }

            if (row.Block is { } block && IsWhole(row))
            {
                Add(block);
                continue;
            }

            reply = null;
            if (row.Text.Shape != RowShape.Call)
            {
                // Without the mark of the item it is: it isn't all of it.
                RowText words = new(row.Text.Shape, () => row.Text.Parts);
                if (PlainText.Of([row with { Text = words }], most) is not { } text)
                {
                    return null;
                }

                parts.Add(new CopiedText(text.Text));
                continue;
            }

            // Calls that follow each other are one block, as they are one box.
            int first = index;
            while (index + 1 < rows.Count && rows[index + 1] is { Text.Shape: RowShape.Call, FollowsTheLast: true })
            {
                index++;
            }

            if (PlainText.Of([.. rows.Skip(first).Take(index - first + 1)], most) is not { } calls)
            {
                return null;
            }

            parts.Add(new CopiedLines(calls.Text));
        }

        return markdown.Write(parts, most) is { } made ? PlainSelection.Of(made) : null;

        void Add(ReplyBlock block)
        {
            parts.Add(new CopiedBlock(block.Block, FollowsTheLast: reply == block.Reply));
            reply = block.Reply;
        }
    }

    private static bool IsWhole(SelectedRow row)
    {
        IReadOnlyList<RowPart> parts = row.Text.Parts;
        return parts.All(part => part.Text.Length == 0 || row.Selection.In(part.Id, part.Text.Length) is { Start: 0 } letters && letters.Length == part.Text.Length);
    }
}
