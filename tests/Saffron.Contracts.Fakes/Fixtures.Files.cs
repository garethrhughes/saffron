using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Slice 4c's file view (feature 0018, section 4; WorkflowCards, DQ-193, DQ-194): the sign-off card's plan path opened
/// read-only, and the same path refused. The head opens the card's link once the card is drawn.
/// </summary>
public static partial class Fixtures
{
    /// <summary>The gate's plan opened in the file view (WorkflowCards, "Opening a path a step returned").</summary>
    public const string FileView = "file-view";

    /// <summary>The gate's plan refused as outside the thread's folder (WorkflowCards; DQ-194).</summary>
    public const string FileViewRefused = "file-view-refused";

    /// <summary>
    /// The same path holding 2 MiB less a byte, the most the engine reads (review of 4c stream D, Major 4; infosec M-3): one
    /// line of a whole MiB, then lines of 80 characters. For measuring how long the view takes to open; no frame draws it.
    /// </summary>
    public const string FileViewLarge = "file-view-large";

    /// <summary>The path both open: the sign-off card's <c>architect.files</c>.</summary>
    public const string FileViewPath = "docs/plans/provider-interface.md";

    /// <summary>
    /// WorkflowCards' plan, as the Markdown file the architect wrote, with forty more steps so it is taller than the file
    /// view's room at either window size: FileViewMinimum holds the text at its cap.
    /// </summary>
    public const string FileViewPlan = """
        # Provider interface

        Every model call goes through one `Provider`, so Bedrock can be added without touching core.

        ## Steps

        1. The interface and its contract tests
        2. An Anthropic adapter
        3. A registry
        4. Contract test 1: the provider streams
        5. Contract test 2: the provider stops
        6. Contract test 3: the provider retries
        7. Contract test 4: the provider times out
        8. Contract test 5: the provider reports usage
        9. Contract test 6: the provider streams
        10. Contract test 7: the provider stops
        11. Contract test 8: the provider retries
        12. Contract test 9: the provider times out
        13. Contract test 10: the provider reports usage
        14. Contract test 11: the provider streams
        15. Contract test 12: the provider stops
        16. Contract test 13: the provider retries
        17. Contract test 14: the provider times out
        18. Contract test 15: the provider reports usage
        19. Contract test 16: the provider streams
        20. Contract test 17: the provider stops
        21. Contract test 18: the provider retries
        22. Contract test 19: the provider times out
        23. Contract test 20: the provider reports usage
        24. Contract test 21: the provider streams
        25. Contract test 22: the provider stops
        26. Contract test 23: the provider retries
        27. Contract test 24: the provider times out
        28. Contract test 25: the provider reports usage
        29. Contract test 26: the provider streams
        30. Contract test 27: the provider stops
        31. Contract test 28: the provider retries
        32. Contract test 29: the provider times out
        33. Contract test 30: the provider reports usage
        34. Contract test 31: the provider streams
        35. Contract test 32: the provider stops
        36. Contract test 33: the provider retries
        37. Contract test 34: the provider times out
        38. Contract test 35: the provider reports usage
        39. Contract test 36: the provider streams
        40. Contract test 37: the provider stops
        41. Contract test 38: the provider retries
        42. Contract test 39: the provider times out
        43. Contract test 40: the provider reports usage
        """;

    /// <summary>A thread's report opened to be read, drawn as a reply is (feature 0050, AC-11): the reply sheet twice, with front matter and a comment, which nothing leaves out.</summary>
    public const string FileViewFormatted = "file-view-formatted";

    /// <summary>The same, with a line too long to be drawn (AC-12).</summary>
    public const string FileViewNotFormatted = "file-view-not-formatted";

    /// <summary>The plan as the engine gives it.</summary>
    public static FileViewText FileViewShown => new(FileViewPlan.ReplaceLineEndings("\n"), IsMarkdown: true) { Blocks = PlanBlocks() };

    /// <summary>The report as the engine gives it: ReplySheetTests of Core's tests holds its text and its blocks together.</summary>
    public static FileViewText FormattedFile => new(
        "---\nname: provider-interface\nstatus: draft\n---\n\n" + SheetText.ReplaceLineEndings("\n") + "\n\n<!-- run this -->\n\n" + SheetText.ReplaceLineEndings("\n"), IsMarkdown: true)
    {
        Blocks = [new TextBlock(TextBlockKind.Code, [new TextSpan("---\nname: provider-interface\nstatus: draft\n---")]), .. SheetReply, Text([], T("<!-- run this -->")), .. SheetReply],
    };

    private const string OpenedReport = "docs/plans/provider-interface.md";

    /// <summary>The large fixture's text: 2 MiB less a byte.</summary>
    public static string FileViewLargeText { get; } = LargeText();

    private static string LargeText()
    {
        const int Size = (2 * 1024 * 1024) - 1;
        const int Mebibyte = 1024 * 1024;
        System.Text.StringBuilder text = new(Size);
        text.Append('a', Mebibyte - 1).Append('\n');
        while (text.Length + 81 <= Size)
        {
            text.Append('b', 80).Append('\n');
        }

        return text.Append('c', Size - text.Length).ToString();
    }

    private static List<TextBlock> PlanBlocks()
    {
        List<TextBlock> blocks = [];
        foreach (string line in FileViewPlan.ReplaceLineEndings("\n").Split('\n').Where(static line => line.Length > 0))
        {
            int words = line.IndexOf(' ') + 1;
            blocks.Add(line.StartsWith('#') ? Heading(words - 1, line[words..])
                : char.IsAsciiDigit(line[0]) ? Item(InItem, line[..(words - 1)], T(line[words..]))
                : Text([], T("Every model call goes through one "), Code("Provider"), T(", so Bedrock can be added without touching core.")));
        }

        return blocks;
    }

    private static FakeWorld WithReport(TimeProvider? time, FileViewText report)
    {
        FakeWorld world = WithStagesOpen(time, RunViewStages with { ReportPath = OpenedReport });
        world.Files.Set(MainThread, OpenedReport, report);
        return world;
    }

    private static FakeWorld WithFileView(TimeProvider? time, FileViewResult result)
    {
        FakeWorld world = WithGateWaiting(time);
        world.Files.Set(MainThread, FileViewPath, result);
        return world;
    }
}
