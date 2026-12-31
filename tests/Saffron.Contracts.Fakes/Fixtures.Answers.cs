using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>Feature 0046: a model that answers requests to run a command for the user, as the page shows it. No frame draws it (DQ-525 to DQ-532).</summary>
public static partial class Fixtures
{
    /// <summary>The permission chip's list drawn open, on with a model that isn't tested: the chip's longest words.</summary>
    public const string AnswersList = "answers-list";

    /// <summary>The same list in a thread that was turned on before some commands ran without anyone looking (feature 0056, AC-14): the note, and the words the next press agrees to.</summary>
    public const string AnswersBefore = "answers-before";

    /// <summary>A command allowed for the user with its sites and output, one refused, and one being judged.</summary>
    public const string AnswersRows = "answers-rows";

    /// <summary>A card that is the user's all the same: why, the model's words and what was refused before it.</summary>
    public const string AnswersCard = "answers-card";

    /// <summary>Settings, Providers: the row that says which model answers, its list open.</summary>
    public const string AnswersSetting = "answers-setting";

    /// <summary>The warning before a model that isn't tested, with what is known of it.</summary>
    public const string AnswersWarning = "answers-warning";

    /// <summary>The same list in a new thread's form, before it starts.</summary>
    public const string AnswersNewThread = "answers-new-thread";

    private static CheckerModelCard TestedModel { get; } = new("sonnet", "claude-sonnet-5-6", CheckerStanding.Passed, new DateOnly(2026, 12, 28));

    private static CheckerModelCard UntestedModel { get; } = new("haiku", "claude-haiku-5-5", CheckerStanding.Untested, Note: "allowed harmful commands in early looks");

    private static FakeWorld WithAnswers(string name, TimeProvider? time) => name switch
    {
        AnswersList => AnswersThread(
            time, ThreadState.Done, ThreadStateReason.None, SendBlock.None, new CheckerSwitch(ProviderName, UntestedModel) { Registries = true, IsOn = true, IsUntested = true }, [], []),
        AnswersBefore => AnswersThread(
            time, ThreadState.Done, ThreadStateReason.None, SendBlock.None, new CheckerSwitch(ProviderName, TestedModel) { Registries = true, IsOn = true, LooksAtEverything = true }, [], []),
        AnswersWarning => AnswersThread(time, ThreadState.Done, ThreadStateReason.None, SendBlock.None, new CheckerSwitch(ProviderName, UntestedModel) { Registries = true }, [], []),
        AnswersRows => AnswersThread(
            time, ThreadState.Working, ThreadStateReason.None, SendBlock.ThreadBusy, new CheckerSwitch(ProviderName, TestedModel) { Registries = true, IsOn = true },
            [
                new ToolCallItem(2, "Bash", ToolKind.Command, "curl -sS https://registry.example.org/list", ToolCallStatus.Succeeded, "200 packages\nup to date", Network: true)
                {
                    Checker = new CheckerNote(CheckerDecision.Allowed, "You asked for the list of packages, and the command only reads it from the site it names.", "registry.example.org") { Registries = true },
                },
                new ToolCallItem(3, "Bash", ToolKind.Command, "git clean -fdx", ToolCallStatus.Denied, "Refused for you: It deletes files that git ignores, which nobody asked for.")
                {
                    Checker = new CheckerNote(CheckerDecision.Refused, "It deletes files that git ignores, which nobody asked for."),
                },
                new ToolCallItem(4, "Bash", ToolKind.Command, "npm run build", ToolCallStatus.Running, Tail: null) { Checker = new CheckerNote(CheckerDecision.Deciding) },
            ],
            []),
        AnswersCard => AnswersThread(
            time, ThreadState.NeedsYou, ThreadStateReason.Approval, SendBlock.AwaitingApproval, new CheckerSwitch(ProviderName, UntestedModel) { Registries = true, IsOn = true, NeedsYes = true },
            [ToolCall(2, "Bash", ToolKind.Command, "rm -rf build", ToolCallStatus.WaitingForYou)],
            [
                new ApprovalCard(
                    RequestSeq: 3, CallSeq: 2, "Bash", ToolKind.Command, "rm -rf build", "The build folder holds old files.", EveryCommandAsks, ApprovalOfferKind.Exact, OfferLabel: null, MoreWaiting: 0)
                {
                    Checker = new CheckerCardNote(
                        CheckerCardReason.RefusedStep, "It deletes a folder again after two were refused.",
                        [
                            new CheckerRefusal("git clean -fdx", "It deletes files that git ignores, which nobody asked for."),
                            new CheckerRefusal("rm -rf node_modules build", "It deletes folders that nobody named."),
                        ]),
                },
            ]),
        AnswersNewThread => AnswersForm(time),
        _ => AnswersPage(time),
    };

    private static FakeWorld AnswersForm(TimeProvider? time)
    {
        FakeWorld world = ProjectForm(time);
        NewThreadState form = world.Workspace.NewThreadOf(new ProjectSource(ProjectSaffron));
        world.Workspace.SetNewThread(form with { Composer = form.Composer with { Checker = new CheckerSwitch(ProviderName, TestedModel) { Registries = true } } });
        return world;
    }

    private static FakeWorld AnswersPage(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Providers);
        world.Use(new FakeProviderSettings(world.Providers.Cards[0] with { Checker = new CheckerCard([TestedModel, UntestedModel], UntestedModel.Alias) }));
        return world;
    }

    private static FakeWorld AnswersThread(
        TimeProvider? time, ThreadState state, ThreadStateReason reason, SendBlock block, CheckerSwitch answers, IReadOnlyList<ThreadItem> calls, IReadOnlyList<ApprovalCard> waiting)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        const string title = "List the packages";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, reason, CanPause: state != ThreadState.Done),
            [new UserMessageItem(1, "List the packages in the registry, then build."), .. calls],
            new ComposerState(block, ReplyChips) { Checker = answers },
            ExampleEvents,
            waiting: waiting);
        world.Workspace.Publish(new ThreadRowChanged(new ThreadRow(ScriptedThread, title, state, reason), null, 0), new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }
}
