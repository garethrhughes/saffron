using System.Globalization;
using Saffron.Contracts.Commits;
using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

/// <summary>The cards and lines of a thread's text-selection fixture (feature 0048, part 3): one after the other, as the drive asks for them by name.</summary>
public static partial class Fixtures
{
    private const string LongName = "a_very_long_name/of_a_folder/";
    private const int LongCommandLines = 5_000;

    private static readonly DateTimeOffset SaidAt = new(2026, 12, 28, 14, 41, 0, TimeSpan.Zero);

    /// <summary>What says something between the messages, with more to say than fits in a line; and what an agent returned.</summary>
    public static IReadOnlyList<ThreadDelta> TextSelectionLines =>
    [
        new ItemsAppended(
        [
            new CommitItem(1_001, "a1b2c3d", string.Concat(Enumerable.Repeat("WWW mmm ", 30)), "saffron/" + LongName + LongName, WithoutReview: true, ChangedByHooks: true, SaidAt)
            {
                Steps = [.. Enumerable.Range(1, 20).Select(step => new StepRan("a step with a name " + step.ToString(CultureInfo.InvariantCulture), StepRanStatus.Ran))],
            },
            new CommitItem(1_002, "b1b2c3d", "Keep the exporter's rows apart: iIl1 fi ffi AVATAR Tofu", "saffron/fix-exporter", WithoutReview: false, ChangedByHooks: false, SaidAt),
            new PushItem(1_003, "origin", "main", string.Concat(Enumerable.Repeat(LongName, 9)), "a1b2c3d", HooksRan: false, SetUpstream: false, SaidAt),
            new MergeOutcomeItem(1_004, MergeWatchStatus.Removed, BranchDeleted: true, SaidAt),
            new StepHeaderItem(1_005, 1, "build", "developer", "opus", StepOutcome.Done),
            new ReturnedItem(1_006, CardFields, "{\n  \"summary\": \"Both findings fixed.\"\n}"),
        ]),
    ];

    private static IReadOnlyList<ReturnedField> CardFields =>
    [
        new("summary", ReturnedValueKind.Text, ["Both findings fixed."]),
        new("tests", ReturnedValueKind.Status, ["passed"], ReturnedMeaning.Ok),
        new("files_changed", ReturnedValueKind.Paths, ["src/a.cs", string.Concat(Enumerable.Repeat(LongName, 9)) + "end.cs"], PathLines: 2),
        new("score", ReturnedValueKind.Value, ["3.5"], Note: "Set by the reviewer."),
    ];

    /// <summary>The card of this name, in the place of the one there was; none for a name that isn't one.</summary>
    public static IReadOnlyList<ThreadDelta> TextSelectionCard(string name)
    {
        const long seq = 2_000;
        ApprovalCard command = new(seq, 1, "Bash", ToolKind.Command, "npm install --save-dev msw\nnpm test", Reason: null, EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0);
        ThreadDelta? card = name switch
        {
            "command" => new ApprovalChanged(command with { Allowance = ThreadAllowance.BuildsAndTests }),
            "network" => new ApprovalChanged(command with { RequestSeq = seq + 1, Offer = ApprovalOfferKind.Network, RuleSentence = "This line is not in the last commit's commands.yml.", Reason = "I need the \\u{202E}list.", StartFolder = "src/app" }),
            "long" => new ApprovalChanged(command with { RequestSeq = seq + 2, Input = string.Join('\n', Enumerable.Range(1, LongCommandLines).Select(line => string.Create(CultureInfo.InvariantCulture, $"echo line {line}"))) }),
            "connection" => new ApprovalChanged(CardOfConnection(seq + 3)),
            "changed" => new ApprovalChanged(CardOfConnection(seq + 4) with
            {
                Input = string.Join('\n', Enumerable.Range(1, 80).Select(line => string.Create(CultureInfo.InvariantCulture, $"input {line}"))),
                Connection = new ConnectionAsk("notes", "append", OffersThread: true, OffersAccept: true) { Change = ConnectionAskChange.Description, Description = "Adds text to a note.", Takes = "{\n  \"type\": \"object\"\n}" },
            }),
            "commands" => new GateCardChanged(new GateCard(seq + 5, "commands", [], [GateAnswers.Accept])
            {
                Kind = GateCardKind.ProjectCommands,
                Commands = [new CommandToAccept("build", "dotnet build", ProjectCommandOrigin.Repository), new CommandToAccept("test", "npm test\n--all", ProjectCommandOrigin.Repository)],
            }),
            "gate" => new GateCardChanged(new GateCard(seq + 6, "brief_ok", CardFields, [GateAnswers.Accept, GateAnswers.Revise], Agent: "architect", Round: 1, MaxRounds: 3)),
            "rounds" => new RoundsCardChanged(new RoundsCard(seq + 7, 3, "reviewer")),
            _ => null,
        };
        return [new ApprovalChanged(null), new GateCardChanged(null), new RoundsCardChanged(null), .. card is null ? Array.Empty<ThreadDelta>() : [card]];
    }

    private static ApprovalCard CardOfConnection(long seq) =>
        new(seq, 1, "mcp__notes__append", ToolKind.Connection, "{\n  \"note\": \"Shopping\"\n}", Reason: null, "Asks for every call.", ApprovalOfferKind.None, OfferLabel: null, MoreWaiting: 0)
        {
            Connection = new ConnectionAsk("notes", "append", OffersThread: true, OffersAccept: false) { Agent = "developer" },
        };
}
