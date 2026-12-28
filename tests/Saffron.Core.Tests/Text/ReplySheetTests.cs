using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0047, round G: the fixture the sheet is judged with is what Core makes of its Markdown, styles and links and all. A picture of a reply Core never gives holds nothing.</summary>
public sealed class ReplySheetTests
{
    private const string Markdown = """
        # What I changed

        Core now asks the provider for its models. The change is in `session.ts`, and the idea is from [the adapter notes](https://docs.example.org/notes/adapters).

        ## The files

        | File | Why | Lines |
        |---|---|---:|
        | `src/core/session.ts` | Asks the provider, and no longer knows any model by name | 38 |
        | `src/providers/registry.ts` | New. See [issue 12](https://example.com/issues/12) | 61 |

        ### Still to do

        - [x] Cancel part-way
        - [ ] Retry after a drop
          1. Read the retry header
          2. Wait, then ask again

        > A provider that stalls must be cancelled within one second.
        >
        > > From the plan.

        ```ts
        const models = await provider.models();
        ```

        ---

        ![The flow, before and after](https://docs.example.org/flow.png)

        [The old notes](http://user@old.example.org/notes) can't be opened.

        The same on another site's name: [github.com/example/adapters](https://docs.example.org/notes/adapters?ref=thread&from=github.com).

        | File | Risk |
        |---|---|
        | session.ts | low |
        | registry.ts | none |
        """;

    [Fact]
    public void The_sheets_reply_is_what_core_makes_of_it() =>
        Fixtures.SheetReply.Select(Written).ShouldBe(BlockParser.ParseMessage(Markdown).Select(Written));

    // A table's own spans are its source, which the fixture has no need of.
    private static string Written(TextBlock block) =>
        $"{string.Join(',', block.Within)} {block.Kind} {block.Level} {block.Marker} {block.IsDone} {block.IsClosed}: "
        + (block.Table is { } table
            ? $"{string.Join(',', table.Columns)} " + string.Join(" / ", table.Rows.Prepend(table.Header).Select(row => string.Join(" | ", row.Select(cell => Written(cell.Spans)))))
            : Written(block.Spans));

    private static string Written(IReadOnlyList<TextSpan> spans) => string.Concat(spans.Select(span => span.Link is { } link
        ? $"<{span.Text}:{span.Style}:{link.Address} {link.Site} {link.ReadableHost} {link.Title} {link.IsEncrypted} {link.IsLocal} {link.OtherHost}>"
        : $"<{span.Text}:{span.Style}>"));
}
