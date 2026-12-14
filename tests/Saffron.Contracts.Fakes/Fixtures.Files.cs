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

    /// <summary>The path both open: the sign-off card's <c>architect.files</c>.</summary>
    public const string FileViewPath = "docs/plans/provider-interface.md";

    /// <summary>WorkflowCards' plan, as the Markdown file the architect wrote.</summary>
    public const string FileViewPlan = """
        # Provider interface

        Every model call goes through one `Provider`, so Bedrock can be added without touching core.

        ## Steps

        1. The interface and its contract tests
        2. An Anthropic adapter
        3. A registry
        """;

    private static FakeWorld WithFileView(TimeProvider? time, FileViewResult result)
    {
        FakeWorld world = WithGateWaiting(time);
        world.Files.Set(MainThread, FileViewPath, result);
        return world;
    }
}
