using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>The reply that ReplyMarkdown.dc.html draws (feature 0047, round G), and what opens over it: a link's site, "Copied", and Open this link? with a warning and after a failure.</summary>
public static partial class Fixtures
{
    public const string ReplySheet = "reply-sheet";
    public const string ReplySite = "reply-site";
    public const string ReplyCopied = "reply-copied";
    public const string ReplyLinkWarning = "reply-link-warning";

    /// <summary>The dialog once the browser wasn't opened: this fixture's opener opens none.</summary>
    public const string ReplyLinkFailed = "reply-link-failed";

    /// <summary>The dialog at its highest: the longest site, everything there is to say of it, and the browser wasn't opened.</summary>
    public const string ReplyLinkFull = "reply-link-full";

    /// <summary>The words of the link each of the two dialogs is about.</summary>
    public const string SheetLink = "the adapter notes";
    public const string SheetWarnedLink = "github.com/example/adapters";

    private const string FullLinkWords = "github.com/example/adapters, all there is to say";

    private static IReadOnlyList<TextBlock> FullLinkReply { get; } =
    [
        Text([], T("It is at "), new TextSpan(FullLinkWords, SpanStyle.None,
            new TextLink("http://" + LongHost + ":8443/" + string.Concat(Enumerable.Range(1, 150).Select(number => $"part-{number:000}/")), LongHost, string.Concat(Enumerable.Repeat("m\u00fcnchen", 28)), "A title the agent wrote")
            {
                Port = 8443, IsLocal = true, OtherHost = "github.com",
            }), T(".")),
    ];

    /// <summary>The words of the link whose dialog a fixture shows.</summary>
    public static string LinkOf(string fixture) => fixture switch
    {
        ReplyLinkFull => FullLinkWords,
        ReplyLinkFailed => SheetLink,
        _ => SheetWarnedLink,
    };

    /// <summary>Whether no browser can be opened in a fixture.</summary>
    public static bool OpensNoBrowser(string fixture) => fixture is ReplyLinkFailed or ReplyLinkFull;

    private const string NotesHost = "docs.example.org";

    private static TextSpan NotesLink => Link(SheetLink, "https://docs.example.org/notes/adapters", NotesHost);

    /// <summary>The Markdown of the reply below.</summary>
    public const string SheetText = """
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

    /// <summary>The reply as Core gives it: ReplySheetTests of Core's tests holds the two together.</summary>
    public static IReadOnlyList<TextBlock> SheetReply { get; } =
    [
        Heading(1, "What I changed"),
        Text([], T("Core now asks the provider for its models. The change is in "), Code("session.ts"), T(", and the idea is from "), NotesLink, T(".")),
        Heading(2, "The files"),
        Cells([ColumnAlignment.None, ColumnAlignment.None, ColumnAlignment.Right], ["File", "Why", "Lines"],
        [
            [[Code("src/core/session.ts")], [T("Asks the provider, and no longer knows any model by name")], [T("38")]],
            [[Code("src/providers/registry.ts")], [T("New. See "), Link("issue 12", "https://example.com/issues/12", "example.com")], [T("61")]],
        ]),
        Heading(3, "Still to do"),
        Item(InItem, "\u2022", T("Cancel part-way")) with { IsDone = true },
        Item(InItem, "\u2022", T("Retry after a drop")) with { IsDone = false },
        Item([.. InItem, .. InItem], "1.", T("Read the retry header")),
        Item([.. InItem, .. InItem], "2.", T("Wait, then ask again")),
        Text(InQuote, T("A provider that stalls must be cancelled within one second.")),
        Text([.. InQuote, .. InQuote], T("From the plan.")),
        CodeBlock([], "ts", "const models = await provider.models();"),
        new TextBlock(TextBlockKind.Rule, [T("---")]),

        // As Core gives an image: its address after its link (DQ-515; ADR 0084, point 4), though the sheet leaves it out.
        Text([], new TextSpan("Image: ", SpanStyle.Quiet), Link("The flow, before and after", "https://docs.example.org/flow.png", NotesHost), new TextSpan(" (https://docs.example.org/flow.png)", SpanStyle.Quiet | SpanStyle.Code)),
        Text([], T("The old notes"), new TextSpan(" (http://user@old.example.org/notes)", SpanStyle.Quiet), T(" can't be opened.")),
        Text([], T("The same on another site's name: "), new TextSpan(SheetWarnedLink, SpanStyle.None, new TextLink("https://docs.example.org/notes/adapters?ref=thread&from=github.com", NotesHost) { IsEncrypted = true, OtherHost = "github.com" }), T(".")),
        Table([ColumnAlignment.None, ColumnAlignment.None], ["File", "Risk"], [[T("session.ts"), T("low")], [T("registry.ts"), T("none")]]),
    ];

    private static TextBlock Cells(IReadOnlyList<ColumnAlignment> columns, IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<IReadOnlyList<TextSpan>>> rows) =>
        new(TextBlockKind.Table, [T(string.Join(" | ", header))])
        {
            Table = new TextTable(columns, [.. header.Select(name => new TableCell([T(name)]))], [.. rows.Select(row => (IReadOnlyList<TableCell>)[.. row.Select(cell => new TableCell(cell))])]),
        };
}
