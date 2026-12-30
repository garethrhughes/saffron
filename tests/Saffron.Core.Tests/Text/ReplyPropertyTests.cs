using System.Text;
using Saffron.Contracts.Threads;
using Saffron.Core.Text;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Text;

/// <summary>Feature 0041, AC-2, AC-3 and AC-4: what holds for every reply, made up ones included.</summary>
public sealed class ReplyPropertyTests
{
    private const int Replies = 4000;

    private static readonly string[] Pieces =
    [
        "\n", "\n", "\n\n", "\n  ", "\n    ", "\n\t", " ", "  ", "word", "x1", "a_b", "*", "**", "_", "~~", "`", "```", "\n```\n", "\n~~~", "[", "](", "](https://example.test/p)", ")", "!", "<", ">",
        "\n> ", "\n- ", "\n1. ", "\n2) ", "\n# ", "#", "|", "\n|---|---|\n", "\n| a | b |", "---", "\n---\n", "===", "\n===", "- [x] ", "\\", "&amp;", "&", "https://example.test/q_r", "\"", ".", "\r",
        "\U0001F600", "\u202E", "\u00e9",
    ];

    /// <summary>
    /// Every bad input, cut into single characters. The bound is steps for each character over
    /// the splitter and the parser together, and it is the same at twice the length (AC-4).
    /// </summary>
    private const int MostStepsPerCharacter = 24;

    /// <summary>For <c>[a](</c> again and again: each address may open 32 brackets before it is given up.</summary>
    private const int MostStepsPerOpenAddress = 45;

    private const int BadLength = 100_000;

    /// <summary>Short enough that no input makes more blocks than are read, so that each of them is.</summary>
    private const int ReadLength = 8_000;

    public static TheoryData<string, string, string> BadInputs => new()
    {
        { "", "[", "" }, { "", "*", "" }, { "", "_", "" }, { "", "~", "" }, { "", ">", "" }, { "", "`", "" }, { "", "|", "" }, { "", "-", "" }, { "", "=", "" }, { "", "#", "" }, { "", "\\", "" }, { "", "&", "" }, { "", "<", "" }, { "", " ", "" }, { "", "\n", "" }, { "", "9", "" },
        { "a", "[", "" }, { "a", "*", "" }, { "a", "![", "" }, { "a", "~~", "" }, { "a", "]", "" },
        { "", "*a ", "" }, { "", "**a ", "" }, { "", "*a_ ", "" }, { "", "a* ", "" }, { "", "a** *b ", "" }, { "", "*a**b", "" }, { "a", "**b*c", "" }, { "", "_a *b ~~c ", "" }, { "", "~~a ", "" },
        { "", "[a](", "" }, { "", "[a](b", "" }, { "", "[a](<b", "" }, { "", "[a](b \"", "" }, { "", "[a](b '\" ", "" }, { "", "[a](b (", "" }, { "", "[a](b)", "" }, { "", "![a](b)", "" }, { "", "[a] ", "" }, { "a", "[", "](b)" },
        { "a", "![", "](b)" }, { "", "[`", "" }, { "", "` `` ``` ", "" }, { "", "`a", "" }, { "", "``a`", "" }, { "", "\\`", "" }, { "", "&#1", "" }, { "", "&amp;", "" },
        { "", "https://", "" }, { "", "https://a", "" }, { "https://a", ")", "" }, { "https://a", ".", "" }, { "https://a", "(.", "" }, { "", "<https://a", "" }, { "", "h", "" },
        { "", "- ", "a" }, { "", "- ", "" }, { "", "* ", "a" }, { "", "- * ", "************" }, { "", "1. ", "a" }, { "", "> ", "a" }, { "", "> - ", "a" }, { "", "-\t", "a" }, { "a\n", "> ", "" },
        { "- - - - - - - - a\n", "\n", "a" }, { "- - - - - - - - a", "\n> - a", "" }, { "> > > > > > > > a", "\na", "" }, { "", "- a\n", "" }, { "", "> a\n", "" }, { "", "> a\n\n", "" }, { "- a\n", "  b\n", "" }, { "- a\n\n", "  b\n\n", "" },
        { "```\n", "x\n", "" }, { "```\n", "``\n", "" }, { "```\n", "`", "" }, { "    a\n", "\n", "    b" }, { "", "    a\n\n", "" }, { "", "```\n", "" }, { "", "``` `\n", "" }, { "", "~~~", "" },
        { "|a|b|\n|-|-|\n", "|c|d|\n", "" }, { "|a|b|\n|-|-|\n", "|", "" }, { "|a|b|\n|-|-|\n", "`|", "" }, { "|a|b|\n|-|-|\n|", "\\|", "" }, { "", "|a|\n|-|\n", "" }, { "", "a\n|-|\n", "" }, { "", "|-|\n", "" }, { "", "|-|-|\n|-|\n", "" }, { "a", "\n|a|\n|-|-|", "" },
        { "", "a\n---\n", "" }, { "", "a\nb\n---\n", "" }, { "", "a\n", "" }, { "", "a  ", "" }, { "", "a \n", "" }, { "a", " ", "\nb" }, { "a", "\t", "\nb" }, { "", "[good.example](https://evil.example/) ", "" }, { "[", "good.example/", "](https://evil.example/)" }, { "[", "https://evil.example/", "](https://evil.example/)" }, { "", "\r", "" }, { "", "a\r", "" }, { "- - - - - - - - a", "\n                    a\n", "" }, { "- - - - - - - - a", "\n                a", "" }, { "- - - - - - - - a", "\n                    a", "" }, { "", "|`", "|" }, { "a\n", "-|", "" }, { "", "\u202E", "" }, { "", "\U0001F600", "" }, { "", "word ", "" },
    };

    public static TheoryData<string> Forms => [.. ReplyCorpus.Forms];

    [Theory]
    [MemberData(nameof(Forms))]
    public void A_form_is_the_same_however_it_was_cut(string message) => SameHoweverCut(message, new Random(3), attempts: 60);

    [Fact]
    public void A_made_up_reply_is_the_same_however_it_was_cut()
    {
        Random random = new(20261225);
        for (int reply = 0; reply < Replies; reply++)
        {
            SameHoweverCut(MadeUp(random), random, attempts: 2);
        }
    }

    [Theory]
    [MemberData(nameof(Forms))]
    public void Nothing_in_a_form_is_lost(string message) => Letters(Shown(message)).ShouldBe(Letters(message));

    /// <summary>
    /// AC-3's rule: letters and digits in their order, in what is shown and in what a block or a link carries for the view.
    /// White space and signs may be markers, so the forms' own tests say what becomes of those.
    /// </summary>
    [Fact]
    public void Nothing_in_a_made_up_reply_is_lost()
    {
        Random random = new(1225);
        for (int reply = 0; reply < Replies; reply++)
        {
            string message = MadeUp(random);
            Letters(Shown(message)).ShouldBe(Letters(message), message);
        }
    }

    [Fact]
    public void Nothing_shown_or_carried_has_a_misleading_character_and_every_link_may_be_opened()
    {
        Random random = new(7);
        int links = 0;
        for (int reply = 0; reply < Replies; reply++)
        {
            foreach (TextBlock block in BlockParser.ParseMessage(MadeUp(random)))
            {
                block.Within.Count.ShouldBeLessThanOrEqualTo(BlockSplitter.MostDepth);
                IsExact(block.Marker);
                foreach (TextSpan span in AllSpans(block))
                {
                    HiddenCharacters.ReplaceInProse(span.Text).ShouldBe(span.Text);
                    if (span.Link is not null || block.Kind == TextBlockKind.Code || span.Style.HasFlag(SpanStyle.Code))
                    {
                        IsExact(span.Text);
                    }

                    IsExact(span.Link?.Title);
                    if (span.Link is { } link)
                    {
                        links++;
                        LinkAddress.Read(link.Address, link.Title).ShouldBe(link with { OtherHost = null });
                    }
                }
            }
        }

        links.ShouldBeGreaterThan(100);

        static void IsExact(string? text) => HiddenCharacters.Replace(text ?? string.Empty, keepLineBreaksAndTabs: true).ShouldBe(text ?? string.Empty);
    }

    [Theory]
    [MemberData(nameof(BadInputs))]
    public void The_steps_grow_with_the_text_and_no_faster(string before, string repeated, string after)
    {
        int most = repeated.StartsWith("[a](", StringComparison.Ordinal) ? MostStepsPerOpenAddress : MostStepsPerCharacter;
        StepsPerCharacter(ReadLength).ShouldBeLessThan(most);
        StepsPerCharacter(BadLength).ShouldBeLessThan(most);
        StepsPerCharacter(BadLength * 2).ShouldBeLessThan(most);

        double StepsPerCharacter(int length)
        {
            StringBuilder text = new(before);
            while (text.Length < length)
            {
                text.Append(repeated);
            }

            string message = text.Append(after).ToString();
            StepCount steps = new();
            BlockSplitter splitter = new(steps);
            List<SplitEvent> events = [];
            foreach (char c in message)
            {
                splitter.Append(c.ToString(), events);
            }

            splitter.Complete(events);
            foreach (SplitEvent split in events)
            {
                if (split.Block is { } block)
                {
                    BlockParser.Parse(block, steps);
                }
            }

            steps.Total.ShouldBeGreaterThanOrEqualTo(message.Length, "every character is looked at");
            return (double)steps.Total / message.Length;
        }
    }

    private static void SameHoweverCut(string message, Random random, int attempts)
    {
        string[] whole = ReplyText.Lines(message);
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            BlockSplitter splitter = new();
            List<SplitEvent> events = [];
            for (int at = 0; at < message.Length;)
            {
                int length = Math.Min(message.Length - at, random.Next(1, attempt == 0 ? 2 : 9));
                splitter.Append(message.Substring(at, length), events);
                at += length;
            }

            splitter.Complete(events);
            events.Where(split => split.Block is not null).Select(split => ReplyText.Line(BlockParser.Parse(split.Block!))).ShouldBe(whole, message);
        }
    }

    internal static string MadeUp(Random random) => string.Concat(Enumerable.Range(0, random.Next(1, 30)).Select(_ => Pieces[random.Next(Pieces.Length)]));

    private static IEnumerable<TextSpan> AllSpans(TextBlock block) =>
        block.Table is { } table ? table.Rows.Prepend(table.Header).SelectMany(row => row).SelectMany(cell => cell.Spans) : block.Spans;

    private static string Shown(string message)
    {
        StringBuilder shown = new();
        foreach (TextBlock block in BlockParser.ParseMessage(message))
        {
            shown.Append(block.Marker).Append(block.IsDone == true ? "x" : string.Empty);
            string linkText = string.Empty;
            // The word before an image is Core's own, not the reply's (feature 0047, G-S1).
            TextSpan[] spans = [.. AllSpans(block).Where(span => span is not { Text: "Image: ", Style: var style } || !style.HasFlag(SpanStyle.Quiet))];
            for (int index = 0; index < spans.Length; index++)
            {
                shown.Append(spans[index].Text);
                linkText = spans[index].Link is null ? string.Empty : linkText + spans[index].Text;
                if (spans[index].Link is { } link && (index + 1 == spans.Length || !ReferenceEquals(spans[index + 1].Link, link)))
                {
                    string address = Uri.UnescapeDataString(link.Address);
                    shown.Append(Uri.UnescapeDataString(linkText).Contains(address, StringComparison.Ordinal) || IsAfter(spans, index, link) ? string.Empty : address).Append(link.Title);
                    linkText = string.Empty;
                }
            }
        }

        // A canonical address is percent-encoded, and the made up replies hold no percent sign of their own.
        return Uri.UnescapeDataString(shown.ToString());
    }

    /// <summary>An image's address is after its link already (DQ-515).</summary>
    private static bool IsAfter(TextSpan[] spans, int index, TextLink link) =>
        index + 1 < spans.Length && spans[index + 1].Style.HasFlag(SpanStyle.Quiet) && spans[index + 1].Text.StartsWith($" ({link.Address})", StringComparison.Ordinal);

    /// <summary>An entity is the sign it stands for, and "&amp;copy;" and "&amp;#65;" in the forms are known.</summary>
    private static string Letters(string text) => string.Concat(text.Replace("&amp;", "&", StringComparison.Ordinal).Replace("&copy;", "©", StringComparison.Ordinal)
        .Replace("&#65;", "A", StringComparison.Ordinal).Replace("[X]", "[x]", StringComparison.Ordinal).Where(char.IsLetterOrDigit));
}
