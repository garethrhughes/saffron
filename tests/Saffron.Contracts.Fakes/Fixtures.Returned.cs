using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The transcript's 2026-12-07 answers (DQ-86, DQ-75): ThreadReturned's thread, a reply asked again and the block it
/// returned; and a second miss's card, which offers Open the agent (AgentsSheet).
/// </summary>
public static partial class Fixtures
{
    public const string ThreadReturned = "thread-returned";
    public const string SecondMiss = "second-miss";

    /// <summary>When ThreadReturned's thread was asked again: 14:41 on the day the frame was drawn.</summary>
    public static readonly DateTimeOffset AskedAgainAt = new(2026, 12, 7, 14, 41, 0, TimeSpan.Zero);

    private static readonly DefinitionRef Reviewer = new(DefinitionKind.Agent, "reviewer", AgentOrigin.Project);

    /// <summary>ThreadReturned's transcript: the user's message, a reply that missed, Asked again, and the reply's seven fields.</summary>
    private static IReadOnlyList<ThreadItem> ReturnedItems { get; } =
    [
        new UserMessageItem(1, "Review the provider change on this branch before I merge it."),
        new AgentMessageItem(
            3,
            [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("I read the diff against main and the contract tests. The interface is right, but two things should change before this merges.")])],
            IsStreaming: false, WasInterrupted: false, "sonnet"),
        new AskedAgainItem(5, AskedAgainAt),
        new AgentMessageItem(7, [], IsStreaming: false, WasInterrupted: false, "sonnet"),
        new ReturnedItem(
            8,
            [
                new ReturnedField("status", ReturnedValueKind.Status, ["changes_requested"], ReturnedMeaning.Danger),
                new ReturnedField("summary", ReturnedValueKind.Text, ["Two findings. Core still names a vendor's model ids, and nothing tests cancelling a stream part-way through."]),
                new ReturnedField(
                    "findings", ReturnedValueKind.Objects,
                    [
                        "severity: high · file: src/core/session.ts · note: imports Anthropic model ids; ask the provider",
                        "severity: medium · file: test/providers/ · note: no contract test cancels a stream part-way",
                    ],
                    Objects:
                    [
                        [new("severity", "high", Literal: false), new("file", "src/core/session.ts", Literal: true), new("note", "imports Anthropic model ids; ask the provider", Literal: false)],
                        [new("severity", "medium", Literal: false), new("file", "test/providers/", Literal: true), new("note", "no contract test cancels a stream part-way", Literal: false)],
                    ]),
                new ReturnedField("files", ReturnedValueKind.Paths, ["src/core/session.ts", "src/providers/provider.ts"], PathLines: 2),
                new ReturnedField("blocking", ReturnedValueKind.Value, ["true"]),
                new ReturnedField("confidence", ReturnedValueKind.Value, ["0.8"]),
                new ReturnedField("follow_ups", ReturnedValueKind.List, []),
            ],
            """
            {
              "status": "changes_requested",
              "summary": "Two findings. Core still names a vendor's model ids, and nothing tests cancelling a stream part-way through.",
              "findings": [
                {
                  "severity": "high",
                  "file": "src/core/session.ts",
                  "note": "imports Anthropic model ids; ask the provider"
                },
                {
                  "severity": "medium",
                  "file": "test/providers/",
                  "note": "no contract test cancels a stream part-way"
                }
              ],
              "files": [
                "src/core/session.ts",
                "src/providers/provider.ts"
              ],
              "blocking": true,
              "confidence": 0.8,
              "follow_ups": []
            }
            """.ReplaceLineEndings("\n")),
    ];

    private static ThreadHeader ReturnedHeader(ThreadState state) =>
        new(MainThread, "Review the provider change", new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron), state, ThreadStateReason.None, CanPause: false);

    private static FakeWorld WithReturned(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(ReturnedHeader(ThreadState.Done), ReturnedItems, new ComposerState(SendBlock.None, ReplyChips), ExampleEvents);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Review the provider change", ThreadState.Done, ThreadStateReason.None), ProjectSaffron, 0));
        return world;
    }

    /// <summary>AgentsSheet, "When the second reply doesn't match": the thread failed with Retry, Open the agent and Stop the thread.</summary>
    private static FakeWorld MissedTwice(TimeProvider? time)
    {
        FakeWorld world = ActiveThread(time);
        world.Threads.AddThread(
            ReturnedHeader(ThreadState.Failed),
            [.. ReturnedItems.Take(3), new RunErrorItem(9, RunErrorKind.OutputInvalid, Retryable: true, RetryAfter: null)],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents,
            new FailureCard(RunErrorKind.OutputInvalid, CanRetry: true, RetryAfter: null, ToolCallsFinished: 0, Reviewer));
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(MainThread, "Review the provider change", ThreadState.Failed, ThreadStateReason.None), ProjectSaffron, 0));
        return world;
    }
}
