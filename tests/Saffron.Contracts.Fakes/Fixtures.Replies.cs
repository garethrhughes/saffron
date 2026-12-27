using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Replies drawn as Markdown (feature 0041, stream B): a coding agent's ordinary one with most forms, one with wide and long tables, one with deep nesting, one
/// with a link of each kind, and a long one that streams. The blocks are what Core's parser gives; the fakes don't reference it.
/// </summary>
public static partial class Fixtures
{
    public const string ReplyForms = "reply-forms";
    public const string ReplyTables = "reply-tables";
    public const string ReplyNested = "reply-nested";
    public const string ReplyLinks = "reply-links";
    public const string ReplyLong = "reply-long";

    /// <summary>The same as <see cref="ReplyLong"/>, slow enough for a script to Tab to a link of it and open its dialog before it ends.</summary>
    public const string ReplySlow = "reply-slow";

    /// <summary>What the long reply has, for its performance step (AC-17).</summary>
    public const int LongReplyTables = 20;
    public const int LongReplyLinks = 200;


    // Four times the usual, so that all of it streams in the ten seconds the performance step measures.
    private const double LongReplyTokensPerSecond = 400;
    private const double SlowReplyTokensPerSecond = 80;
    private const int LongReplyTableRows = 8;
    private const int LongTableRows = 99;

    private static readonly TextContainer[] InItem = [TextContainer.ListItem];
    private static readonly TextContainer[] InQuote = [TextContainer.Quote];

    private static TextSpan T(string text) => new(text);

    private static TextSpan Code(string text) => new(text, SpanStyle.Code);

    private static TextSpan Link(string text, string address, string host) => new(text, SpanStyle.None, new TextLink(address, host) { IsEncrypted = true });

    private static TextBlock Text(IReadOnlyList<TextContainer> within, params TextSpan[] spans) => new(TextBlockKind.Paragraph, spans) { Within = within };

    private static TextBlock Item(IReadOnlyList<TextContainer> within, string marker, params TextSpan[] spans) => new(TextBlockKind.ListItem, spans, Marker: marker) { Within = within };

    private static TextBlock CodeBlock(IReadOnlyList<TextContainer> within, string info, string text) => new(TextBlockKind.Code, [T(text)], Marker: info) { Within = within };

    private static TextBlock Heading(int level, string text) => new(TextBlockKind.Heading, [T(text)], Level: level);

    private static TextBlock Table(IReadOnlyList<ColumnAlignment> columns, IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<TextSpan>> rows)
    {
        TextTable table = new(columns, [.. header.Select(name => new TableCell([T(name)]))], [.. rows.Select(row => (IReadOnlyList<TableCell>)[.. row.Select(cell => new TableCell([cell]))])]);
        IEnumerable<string> lines = rows.Select(row => Row(row.Select(cell => cell.Text)));
        string source = string.Join('\n', [Row(header), Row(columns.Select(_ => "---")), .. lines]);
        return new TextBlock(TextBlockKind.Table, [T(source)]) { Table = table };

        static string Row(IEnumerable<string> cells) => $"| {string.Join(" | ", cells)} |";
    }

    private static IReadOnlyList<TextBlock> FormsReply { get; } =
    [
        Heading(1, "Model calls behind a provider"),
        Text([], T("The model list now comes from "), Code("provider.models()"), T(". "), new TextSpan("Core names no vendor", SpanStyle.Strong), T(", and the shared suite covers "),
            new TextSpan("cancelling", SpanStyle.Emphasis), T(" a stream part-way. The rule is in "), Link("the provider notes", "https://docs.example.com/providers#models", "docs.example.com"), T(".")),
        Heading(2, "What changed"),
        Item(InItem, "•", Code("src/core/session.ts"), T(" asks the provider for its models")),
        Item([.. InItem, .. InItem], "•", T("the default is the first one it lists")),
        Item([.. InItem, .. InItem], "•", T("an unknown one is refused before the turn starts")),
        Item(InItem, "•", new TextSpan("src/core/models.ts", SpanStyle.Strikethrough), T(" is gone")),
        Table([ColumnAlignment.Left, ColumnAlignment.Right, ColumnAlignment.None], ["Suite", "Tests", "Result"],
        [
            [Code("core"), T("214"), T("passed")],
            [Code("providers"), T("38"), T("passed, with the new one that cancels a stream part-way and checks that nothing is sent after it")],
            [Code("ui"), T("91"), T("not run: nothing there changed")],
        ]),
        Heading(3, "Still to do"),
        Item(InItem, "•", T("Move the model list")) with { IsDone = true },
        Item(InItem, "•", T("Add the cancel test to the shared suite")) with { IsDone = true },
        Item(InItem, "•", T("Run it against Bedrock, once there is an account")) with { IsDone = false },
        Text(InQuote, T("Core never names a vendor. A provider does.")),
        Text(InQuote, T("From the plan, section 4.")),
        CodeBlock([], "ts", "const models = await provider.models()\nconst model = models.find((m) => m.id === session.model)"),
        new TextBlock(TextBlockKind.Rule, [T("---")]),
        Text([], T("To run the suite yourself:")),
        Item(InItem, "1.", T("Install what it needs:")),
        CodeBlock(InItem, "sh", "npm ci"),
        Item(InItem, "2.", T("Run "), Code("npm test -- providers"), T(".")),
    ];

    private static IReadOnlyList<TextBlock> TablesReply { get; } =
    [
        Text([], T("The three tables you asked for.")),
        Table([ColumnAlignment.None, ColumnAlignment.None, ColumnAlignment.None], ["File", "Why it changes", "Risk"],
        [
            [Code("src/core/session.ts"), T("It imports the vendor's model ids. It should ask the provider for them, so that a second provider needs no change here."), T("Low")],
            [Code("src/providers/anthropic/a-very-long-folder-name-without-a-space/models.generated.ts"), T("New."), T("None")],
            [T(""), T("An empty cell, and one with "), Link("a link", "https://example.com/a", "example.com")],
        ]),
        Table([.. Enumerable.Repeat(ColumnAlignment.Right, 12)], [.. Enumerable.Range(1, 12).Select(month => "Month " + month)],
            [.. Enumerable.Range(1, 4).Select(row => (IReadOnlyList<TextSpan>)[.. Enumerable.Range(1, 12).Select(month => T($"{row * month * 1000} requests"))])]),
        Text([], T("And every one of them:")),
        Table([ColumnAlignment.Right, ColumnAlignment.None, ColumnAlignment.None], ["#", "Name", "State"],
            [.. Enumerable.Range(1, LongTableRows).Select(row => (IReadOnlyList<TextSpan>)[T($"{row}"), Code($"module-{row}"), T(row % 7 == 0 ? "waits for the one before it, which has not been looked at yet" : "done")])]),
        Text([], T("That is all of them.")),
    ];

    private static IReadOnlyList<TextBlock> NestedReply { get; } =
    [
        Text([], T("Lists and quotes, deep.")),
        .. Enumerable.Range(1, 8).Select(depth => Item([.. Enumerable.Repeat(TextContainer.ListItem, depth)], "•", T($"Level {depth}, with enough words that the line has to wrap when the window is at its smallest size and not much is left of it"))),
        Text([.. InItem, .. InItem], T("A paragraph of the second level.")),
        CodeBlock([.. InItem, .. InItem], "sh", "git status --short"),
        Text(InQuote, T("A quote of one level.")),
        Text([.. InQuote, .. InQuote], T("One inside it.")),
        Text([.. InQuote, .. InQuote, .. InQuote], T("And one inside that, which goes on long enough to wrap over two lines at every size of the window that Saffron has, or so one hopes.")),
        Item([.. InQuote, .. InItem], "•", T("A list in the quote")),
        CodeBlock([.. InQuote, .. InItem], string.Empty, "with code in it"),
        Heading(2, "A heading in a quote") with { Within = InQuote },
        Item([.. InItem, .. InQuote, .. InItem], "99.", T("A number in a quote in a list")),
        Item(InItem, "1000.", T("A long number")) with { IsDone = true },
        Table([ColumnAlignment.None, ColumnAlignment.None], ["In", "A quote"], [[T("a"), T("b")]]) with { Within = InQuote },
        Text([.. InItem, .. InItem], T("An address longer than the line: "), Link("the log", "https://example.com/" + string.Concat(Enumerable.Repeat("0123456789abcdef", 12)), "example.com")),
        Text([], T("The end.")),
    ];

    // Two thousand and forty-eight characters, the most Core lets through, numbered, so that each part can be looked for; names as long as names can be.
    private static TextLink EveryWarning { get; } = new(
        ("http://" + LongHost + "/" + string.Concat(Enumerable.Range(1, 200).Select(number => $"part-{number:000}/")))[..2048], LongHost, string.Concat(Enumerable.Repeat("m\u00fcnchen", 28)), string.Concat(Enumerable.Repeat("A title the agent wrote. ", 40)))
    {
        IsLocal = true,
        OtherHost = "www." + string.Concat(Enumerable.Repeat("bank", 60)) + ".example",
    };

    /// <summary>A link of each kind the dialog has something else to say about (AC-11, AC-12), among text that looks like a link and isn't one (AC-13a).</summary>
    private static IReadOnlyList<TextBlock> LinksReply { get; } =
    [
        Text([], T("It is in "), Link("the guide", "https://docs.example.com/guide?q=caf%C3%A9#start", "docs.example.com"), T(", and "), Code("npm test"), T(" runs it. The rest is in "),
            Link("a longer piece on how a provider lists its models and what it must not do", "https://docs.example.com/models", "docs.example.com"), T(" and "), Link("the notes", "https://docs.example.com/notes", "docs.example.com"), T(".")),
        Text([], new TextSpan("Not encrypted", SpanStyle.None, new TextLink("http://plain.example/", "plain.example")), T(", "),
            new TextSpan("the dev server", SpanStyle.None, new TextLink("http://localhost:5173/", "localhost") { Port = 5173, IsLocal = true }), T(", "),
            new TextSpan("another script", SpanStyle.None, new TextLink("https://xn--mnchen-3ya.example:8443/", "xn--mnchen-3ya.example", "m\u00fcnchen.example") { Port = 8443, IsEncrypted = true }), T(", "),
            new TextSpan("www.bank.example", SpanStyle.None, new TextLink("https://other.example/login", "other.example") { IsEncrypted = true, OtherHost = "www.bank.example" }), T(" and "),
            new TextSpan("all of it at once", SpanStyle.Code, EveryWarning), T(".")),
        Text([], T("<a href=\"https://trap.example/\">press me</a> & a file (file:///etc/passwd)")),
        Text([], Link("<a href=\"https://trap.example/\">this & that</a>", "https://real.example/", "real.example")),
        new TextBlock(TextBlockKind.Table, [T("source")])
        {
            Table = new TextTable([ColumnAlignment.None, ColumnAlignment.Right], [new TableCell([T("Where")]), new TableCell([T("What")])],
                [.. Enumerable.Range(1, LongTableRows).Select(row => (IReadOnlyList<TableCell>)
                [
                    new TableCell([T($"Row {row}: "), .. row is 1 or 2 or 60 ? [Link($"first {row}", $"https://example.com/first/{row}", "example.com"), T(", some words that make the cell wrap over to a second line when it is as narrow as this, and "), Link($"second {row}", $"https://example.com/second/{row}", "example.com")] : Array.Empty<TextSpan>()]),
                    new TableCell([row is 1 or 60 ? Link($"third {row}", $"https://example.com/third/{row}", "example.com") : T("none")]),
                ])]),
        },
        .. Enumerable.Range(1, LaterLinks).Select(number => Text([], T("More of it is on "), Link($"page {number}", $"https://example.com/page/{number}", "example.com"), T("."))),
    ];

    private const int LaterLinks = 60;

    private static string LongHost => string.Join('.', Enumerable.Repeat("xn--" + new string('m', 44), 5)) + ".local";

    private static FakeWorld Replied(TimeProvider? time, IReadOnlyList<TextBlock> reply)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "A reply as Markdown";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
            [new UserMessageItem(1, "Put every model call behind one Provider interface."), new AgentMessageItem(2, reply, IsStreaming: false, WasInterrupted: false, Model: "sonnet")],
            new ComposerState(SendBlock.None, ReplyChips));
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Done, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    /// <summary>AC-17: the same reply twice, once there already and once streaming under it.</summary>
    private static FakeWorld LongMarkdown(TimeProvider? time, double tokensPerSecond = LongReplyTokensPerSecond)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        TextBlock[] reply = [.. Enumerable.Range(0, LongReplyTables).SelectMany(LongPart)];
        AddWorkingScratchpadThread(world, [new UserMessageItem(1, "Go through all of it."), new AgentMessageItem(2, reply, IsStreaming: false, WasInterrupted: false), new UserMessageItem(3, "Again.")]);
        world.TokensPerSecond = tokensPerSecond;
        world.Reply = [.. reply.Select(block => Block(string.Concat(block.Spans.Select(span => span.Text)), block))];
        return world;
    }

    private static IEnumerable<TextBlock> LongPart(int part)
    {
        const int linksInText = (LongReplyLinks / LongReplyTables) - LongReplyTableRows;
        yield return Heading(2, $"Part {part}");
        yield return Text([], [T("What was found, "), .. Enumerable.Range(0, linksInText).SelectMany(link => new[] { LinkOf(part, link), T(" and ") }), T("what comes of it.")]);
        yield return Table([ColumnAlignment.None, ColumnAlignment.None, ColumnAlignment.Right], ["Where", "What", "Lines"],
            [.. Enumerable.Range(0, LongReplyTableRows).Select(row => (IReadOnlyList<TextSpan>)[LinkOf(part, linksInText + row), T("It says more than fits on one line of its column when the window is small, so it wraps."), T($"{row * 12}")])]);

        static TextSpan LinkOf(int part, int link) => Link($"page {part}.{link}", $"https://example.com/{part}/{link}", "example.com");
    }
}
