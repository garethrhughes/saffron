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
        bool holdsCodes = false;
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
            if (row.Text.Shape is not (RowShape.Call or RowShape.Line))
            {
                // Without the mark of the item it is: it isn't all of it.
                foreach (RowPart[] run in Runs(row.Text.Parts))
                {
                    if (PlainText.Of([row with { Text = new RowText(row.Text.Shape, () => run) }], most) is not { } text)
                    {
                        return null;
                    }

                    holdsCodes |= text.HoldsCodes;
                    if (text.Text.Length > 0)
                    {
                        parts.Add(run[0].IsCode ? new CopiedLines(text.Text) : new CopiedText(text.Text));
                    }
                }

                continue;
            }

            // Calls that follow each other are one block, as they are one box; so are the lines of a file, and those of a diff with what it leaves out between them.
            int first = index;
            while (index + 1 < rows.Count && rows[index + 1].Text.Shape == row.Text.Shape && (rows[index + 1].FollowsTheLast || row.Text.Shape == RowShape.Line))
            {
                index++;
            }

            if (PlainText.Of([.. rows.Skip(first).Take(index - first + 1)], most) is not { } calls)
            {
                return null;
            }

            holdsCodes |= calls.HoldsCodes;
            parts.Add(new CopiedLines(calls.Text));
        }

        return markdown.Write(parts, most) is { } made ? PlainSelection.Of(made) with { HoldsCodes = holdsCodes } : null;

        void Add(ReplyBlock block)
        {
            parts.Add(new CopiedBlock(block.Block, FollowsTheLast: reply == block.Reply));
            reply = block.Reply;
        }
    }

    // A command, an input or a returned value is a block of code; the words around it aren't (AC-26).
    private static IEnumerable<RowPart[]> Runs(IReadOnlyList<RowPart> parts)
    {
        for (int first = 0, index = 1; index <= parts.Count; index++)
        {
            if (index == parts.Count || parts[index].IsCode != parts[first].IsCode)
            {
                yield return [.. parts.Skip(first).Take(index - first)];
                first = index;
            }
        }
    }

    private static bool IsWhole(SelectedRow row)
    {
        IReadOnlyList<RowPart> parts = row.Text.Parts;
        return parts.All(part => part.Text.Length == 0 || row.Selection.In(part.Id, part.Text.Length) is { Start: 0 } letters && letters.Length == part.Text.Length);
    }
}
