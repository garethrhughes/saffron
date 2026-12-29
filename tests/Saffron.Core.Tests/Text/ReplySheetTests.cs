using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0047, round G: the fixture the sheet is judged with is what Core makes of its Markdown, styles and links and all. A picture of a reply Core never gives holds nothing.</summary>
public sealed class ReplySheetTests
{
    [Fact]
    public void The_sheets_reply_is_what_core_makes_of_it() =>
        Fixtures.SheetReply.Select(Written).ShouldBe(BlockParser.ParseMessage(Fixtures.SheetText).Select(Written));

    /// <summary>Feature 0050: the same for the two files the fixtures open.</summary>
    [Fact]
    public void The_files_the_fixtures_open_are_what_core_makes_of_them()
    {
        Fixtures.FormattedFile.Blocks.Select(Written).ShouldBe(FormattedFile.Read(Fixtures.FormattedFile.Text).Blocks.Select(Written));
        Fixtures.FileViewShown.Blocks.Select(Written).ShouldBe(FormattedFile.Read(Fixtures.FileViewShown.Text).Blocks.Select(Written));
    }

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
