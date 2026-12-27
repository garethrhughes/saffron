using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// Slice 4c's UI (feature 0018, sections 2 and 3): Main's thread with its workflow strip (StagesDetails, DQ-188), and
/// RunView's Stages opened at the reviewer's first round (RunView, StagesDetails).
/// </summary>
public static partial class Fixtures
{
    /// <summary>Main's thread at round 2 of its loop: the strip under the header, the Changes panel open (Main).</summary>
    public const string WorkflowStrip = "workflow-strip";

    /// <summary>RunView's finished run, Stages open at the reviewer's first round on its Result tab (RunView).</summary>
    public const string StagesOpen = "stages-open";

    /// <summary>As <see cref="StagesOpen"/>, with Feature cycle's longest headline under the Done row's name (review of 3206997, Major 2).</summary>
    public const string StagesHeadline = "stages-headline";

    /// <summary>
    /// As <see cref="StagesOpen"/>, on its What it was given tab (review of 3206997, Minor 7), given <see cref="WrappedGiven"/>:
    /// its box is as tall as its rows, so how a line wraps sets its height.
    /// </summary>
    public const string StagesGiven = "stages-given";

    /// <summary>As <see cref="StagesGiven"/>, given more lines than the tab has room for and one past the 2,000-character cut.</summary>
    public const string StagesGivenLong = "stages-given-long";

    /// <summary>The row <see cref="StagesOpen"/> opens: the reviewer of round 1.</summary>
    public const string ReviewerRoundOneKey = "s12";

    private static readonly StageRow ArchitectRow = new("s4", StageKind.Agent, "plan", "Architect", 1, null, StageMark.Done, "plan");

    /// <summary>Main's strip (StagesDetails, DQ-188): Architect done, Developer working in round 2 of 3, Reviewer not yet.</summary>
    public static StagesView StripView { get; } = new(
        IsWorkflow: true,
        [
            new StripPill("plan", StageKind.Agent, "Architect", StageMark.Done, IsCurrent: false, "s4"),
            new StripPill("build", StageKind.Agent, "Developer", StageMark.Working, IsCurrent: true, "s20"),
            new StripPill("review", StageKind.Agent, "Reviewer", StageMark.NotYet, IsCurrent: false, "s12"),
        ],
        new StripLoop(["Developer", "Reviewer"], "approved", Round: 2, MaxRounds: 3, "Developer and Reviewer loop until approved"),
        [
            new StageSection(StageSectionKind.Steps, null, [], null, [ArchitectRow]),
            new StageSection(StageSectionKind.LoopRound, "Loop · round 1", [1], null,
            [
                new StageRow("s8", StageKind.Agent, "build", "Developer", 2, 1, StageMark.Done, "diff"),
                new StageRow("s12", StageKind.Agent, "review", "Reviewer", 3, 1, StageMark.Done, "changes requested", ReturnedMeaning.Danger),
            ]),
            new StageSection(StageSectionKind.LoopRound, "Loop · round 2", [2], null,
            [
                new StageRow("s20", StageKind.Agent, "build", "Developer", 2, 2, StageMark.Working, "working"),
            ]),
        ],
        CurrentKey: "s20",
        Finished: false,
        ReportPath: null);

    /// <summary>RunView's list (RunView): two rounds, the infosec branch passed over, then the report and Done.</summary>
    public static StagesView RunViewStages { get; } = new(
        IsWorkflow: true,
        [
            new StripPill("plan", StageKind.Agent, "Architect", StageMark.Done, IsCurrent: false, "s4"),
            new StripPill("build", StageKind.Agent, "Developer", StageMark.Done, IsCurrent: false, "s20"),
            new StripPill("review", StageKind.Agent, "Reviewer", StageMark.Done, IsCurrent: false, "s24"),
            new StripPill("security", StageKind.Agent, "Infosec", StageMark.Skipped, IsCurrent: false, "skipped:27", "Skipped: its branch wasn't taken."),
        ],
        Loop: null,
        [
            new StageSection(StageSectionKind.Steps, null, [], null, [ArchitectRow]),
            new StageSection(StageSectionKind.LoopRound, "Loop · round 1", [1], null,
            [
                new StageRow("s8", StageKind.Agent, "build", "Developer", 2, 1, StageMark.Done, "diff"),
                new StageRow(ReviewerRoundOneKey, StageKind.Agent, "review", "Reviewer", 3, 1, StageMark.Done, "changes requested", ReturnedMeaning.Danger),
            ]),
            new StageSection(StageSectionKind.LoopRound, "Loop · round 2", [2], null,
            [
                new StageRow("s20", StageKind.Agent, "build", "Developer", 2, 2, StageMark.Done, "diff"),
                new StageRow("s24", StageKind.Agent, "review", "Reviewer", 3, 2, StageMark.Done, "approved", ReturnedMeaning.Ok),
            ]),
            new StageSection(StageSectionKind.If, "If · Security check needed?", [], "Security check needed?",
            [
                new StageRow("skipped:27", StageKind.Skipped, "security", "Infosec", 4, null, StageMark.Skipped, "skipped, branch not taken"),
            ]),
            new StageSection(StageSectionKind.Finish, "Finish", [], null,
            [
                new StageRow("s30", StageKind.Report, "report", "Report", null, null, StageMark.Done, "written"),
                new StageRow("done", StageKind.Done, string.Empty, "Done", null, null, StageMark.Done, "ready to commit"),
            ]),
        ],
        CurrentKey: null,
        Finished: true,
        ReportPath: ".saffron/reports/provider-interface.md");

    /// <summary>The longest headline Feature cycle's Done row says (review of 3206997, Major 2).</summary>
    public const string HeadlineNote = "Security review: requires changes, accepted at the round limit";

    /// <summary>RunView's list with Feature cycle's headline under the Done row's name (review of 3206997, Major 2).</summary>
    public static StagesView HeadlinedStages { get; } = RunViewStages with
    {
        Sections =
        [
            .. RunViewStages.Sections.Take(RunViewStages.Sections.Count - 1),
            RunViewStages.Sections[^1] with
            {
                Rows = [RunViewStages.Sections[^1].Rows[0], RunViewStages.Sections[^1].Rows[1] with { Note = HeadlineNote, NoteWarns = true }],
            },
        ],
    };

    /// <summary>RunView's opened stage: the reviewer of round 1, what it returned, and the loop going round again.</summary>
    public static StageDetail ReviewerRoundOne { get; } = new(
        new StageRow(ReviewerRoundOneKey, StageKind.Agent, "review", "Reviewer", 3, 1, StageMark.Done, "changes requested", ReturnedMeaning.Danger),
        new ReturnedItem(
            14,
            [
                new ReturnedField("verdict", ReturnedValueKind.Status, ["changes_requested"], ReturnedMeaning.Danger),
                new ReturnedField("summary", ReturnedValueKind.Text, ["The interface is right, but core still knows about one vendor and cancelling is untested."]),
                new ReturnedField(
                    "findings", ReturnedValueKind.Objects,
                    [
                        "file: src/core/session.ts · note: Imports Anthropic model ids. Core should ask the provider.",
                        "file: test/providers/ · note: No contract test covers cancelling a stream part-way.",
                    ],
                    Objects:
                    [
                        [new("file", "src/core/session.ts", Literal: true), new("note", "Imports Anthropic model ids. Core should ask the provider.", Literal: false)],
                        [new("file", "test/providers/", Literal: true), new("note", "No contract test covers cancelling a stream part-way.", Literal: false)],
                    ]),
            ],
            """
            {
              "verdict": "changes_requested",
              "summary": "The interface is right, but core still knows about one vendor and cancelling is untested.",
              "findings": [
                {
                  "file": "src/core/session.ts",
                  "note": "Imports Anthropic model ids. Core should ask the provider."
                },
                {
                  "file": "test/providers/",
                  "note": "No contract test covers cancelling a stream part-way."
                }
              ]
            }
            """.ReplaceLineEndings("\n")),
        Given: "## plan\ndocs/plans/provider-interface.md\n## diff\nThe thread's diff when this step began: 12,408 characters. The diff itself isn't kept.",
        ToolCalls:
        [
            new ToolCallItem(10, "Read", ToolKind.File, "src/core/session.ts", ToolCallStatus.Succeeded, null),
            new ToolCallItem(11, "Grep", ToolKind.Other, "cancel", ToolCallStatus.Succeeded, null),
        ],
        Conversation:
        [
            new AgentMessageItem(
                13,
                [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("The interface is right, but two things should change before this merges.")])],
                IsStreaming: false, WasInterrupted: false, "sonnet"),
        ],
        new StageNext("until reviewer.verdict == \"approved\"", Result: false, "The loop went round again: Developer, round 2.", StageNextKind.WentRoundAgain, "build", Round: 2),
        DiffLine: "The thread's diff when this step began: 12,408 characters. The diff itself isn't kept.");

    private static FakeWorld WithStrip(TimeProvider? time)
    {
        FakeWorld world = WithChanges(time);
        world.Stages.Publish(MainThread, StripView);
        return world;
    }

    /// <summary>
    /// What <see cref="StagesGiven"/>'s reviewer was given: a line of ten 60-character words, which wraps to fewer rows at any
    /// character than at spaces (re-review of 20175f1: the geometry guard tells CharacterWrap from WordWrap).
    /// </summary>
    public static string WrappedGiven { get; } = string.Join(
        "\n",
        [
            "## plan", "docs/plans/provider-interface.md", "## findings",
            string.Join(' ', Enumerable.Range(0, 10).Select(word => new string((char)('a' + word), 60))),
            "## diff", ReviewerRoundOne.DiffLine!,
        ]);

    /// <summary>What <see cref="StagesGivenLong"/>'s reviewer was given: 80 numbered lines, one of 3,000 characters, then the diff's line.</summary>
    public static string LongGiven { get; } = string.Join(
        "\n",
        [
            "## plan", "docs/plans/provider-interface.md", "## findings", new string('x', 3000),
            .. Enumerable.Range(1, 80).Select(line => "line " + line.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of what the reviewer was given"),
            "## diff", ReviewerRoundOne.DiffLine!,
        ]);

    private static FakeWorld WithStagesOpen(TimeProvider? time, StagesView? view = null, StageDetail? detail = null)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(MainHeader(ThreadState.Done), WorkflowItems, new ComposerState(SendBlock.None, ReplyChips), ExampleEvents);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Done, ThreadStateReason.None), ProjectSaffron, 0));
        world.Stages.Publish(MainThread, view ?? RunViewStages);
        world.Stages.PublishDetail(MainThread, ReviewerRoundOneKey, detail ?? ReviewerRoundOne);
        return world;
    }
}
