using System.Globalization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;

namespace Saffron.Contracts.Fakes;

/// <summary>
/// The named fixtures the Linux head shows in place of the engine (feature brief 0001, section 7.3): the
/// three frames' own example content, and scripted states no frame draws. A name may end in
/// <c>@workspace</c> or <c>@providers</c> to choose the screen it opens on.
/// The vendor's names appear here because this is example content; production UI code never writes them.
/// </summary>
public static class Fixtures
{
    public const string WsNew = "WsNew";
    public const string Main = "Main";
    public const string Providers = "Providers";
    public const string FirstRun = "first-run";
    public const string KeychainUnavailable = "keychain-unavailable";
    public const string KeychainLocked = "keychain-locked";
    public const string TokenRejected = "token-rejected";
    public const string RuntimeMissing = "runtime-missing";
    public const string UsageLimit = "usage-limit";
    public const string Streaming = "streaming";
    public const string LongThread = "long-thread";
    public const string MigrationFailed = "migration-failed";
    public const string DatabaseNewer = "database-newer";
    public const string StorageUnavailable = "storage-unavailable";

    public const int LongThreadItems = 5000;

    private const char ScreenSeparator = '@';
    private const string ProjectSaffron = "saffron";
    private const string ProviderName = "Anthropic";
    private const string CredentialLabel = "Claude token";
    private const string RuntimeName = "Claude Code";
    private const string RuntimeVersion = "2.1.332";
    private const int LongThreadSeed = 20261130;
    private const int LongReplyParagraphs = 400;
    private const int ScriptedReplyRepeats = 12;

    public static readonly ThreadId MainThread = new("fixture-model-calls");
    public static readonly ThreadId WorkflowFileThread = new("fixture-workflow-file");
    public static readonly ThreadId OutlineThread = new("fixture-outline");
    public static readonly ThreadId EmbeddingThread = new("fixture-embedding");
    public static readonly ThreadId ScriptedThread = new("fixture-scripted");
    public static readonly ProviderId Provider = new("anthropic");

    /// <summary>12:30 on the day the frames were exported: the usage-limit fixture's reset time.</summary>
    public static readonly DateTimeOffset UsageLimitResetsAt = new(2026, 11, 30, 12, 30, 0, TimeSpan.Zero);

    public static IReadOnlyList<string> Names { get; } =
    [
        WsNew, Main, Providers, FirstRun, KeychainUnavailable, KeychainLocked, TokenRejected, RuntimeMissing, UsageLimit,
        Streaming, LongThread, MigrationFailed, DatabaseNewer, StorageUnavailable,
    ];

    /// <summary>The fixture called <paramref name="name"/>, or null when there is none.</summary>
    public static FakeWorld? Create(string name, TimeProvider? time = null)
    {
        string[] parts = name.Split(ScreenSeparator, 2);
        FakeWorld? world = parts[0] switch
        {
            WsNew => NewThread(time),
            Main => ActiveThread(time),
            Providers => Connected(time, FixtureScreen.Providers),
            FirstRun => NotConnected(time, ProviderConnection.NotConnected, SecretStoreProblem.None, SendBlock.CredentialMissing, isStored: false),
            KeychainUnavailable => NotConnected(time, ProviderConnection.SecretStoreUnavailable, SecretStoreProblem.NoProvider, SendBlock.SecretStoreUnavailable, isStored: false),
            KeychainLocked => Locked(time),
            TokenRejected => Failed(time, ProviderConnection.CredentialRejected, SendBlock.CredentialRejected, new RunErrorItem(3, RunErrorKind.CredentialRejected, Retryable: false, RetryAfter: null)),
            RuntimeMissing => MissingRuntime(time),
            UsageLimit => Failed(time, ProviderConnection.Connected, SendBlock.None, new RunErrorItem(3, RunErrorKind.UsageLimit, Retryable: true, UsageLimitResetsAt)),
            Streaming => Stream(time),
            LongThread => Long(time),
            MigrationFailed => new FakeWorld(time, new EngineStart(EngineStartOutcome.MigrationFailedAndRestored, FakeEngineHost.FixtureLogDirectory)),
            DatabaseNewer => new FakeWorld(time, new EngineStart(EngineStartOutcome.DatabaseNewerThanApp, FakeEngineHost.FixtureLogDirectory)),
            StorageUnavailable => new FakeWorld(time, new EngineStart(EngineStartOutcome.StorageUnavailable, FakeEngineHost.FixtureLogDirectory)),
            _ => null,
        };
        if (world is not null && parts.Length == 2)
        {
            if (!Enum.TryParse(parts[1], ignoreCase: true, out FixtureScreen screen))
            {
                return null;
            }

            world.Screen = screen;
        }

        return world;
    }

    /// <summary>The reply the fixtures stream: a heading, paragraphs with inline styles, a list and a code block.</summary>
    public static IReadOnlyList<ScriptedBlock> ExampleReply { get; } =
    [
        Block("## Provider interface", new TextBlock(TextBlockKind.Heading, [new TextSpan("Provider interface")], Level: 2)),
        Block(
            "Both findings stand. I'll move the model list behind `provider.models()` so core never names a vendor, then add the cancel test to the shared suite so Bedrock has to pass it when it lands.",
            new TextBlock(TextBlockKind.Paragraph,
            [
                new TextSpan("Both findings stand. I'll move the model list behind "),
                new TextSpan("provider.models()", SpanStyle.Code),
                new TextSpan(" so core never names a vendor, then add the cancel test to the shared suite so Bedrock has to pass it when it lands."),
            ])),
        Block("- Core asks the provider for its **models**.", new TextBlock(TextBlockKind.ListItem, [new TextSpan("Core asks the provider for its "), new TextSpan("models", SpanStyle.Strong), new TextSpan(".")], Marker: "•")),
        Block("- A contract test covers *cancelling* a stream part-way.", new TextBlock(TextBlockKind.ListItem, [new TextSpan("A contract test covers "), new TextSpan("cancelling", SpanStyle.Emphasis), new TextSpan(" a stream part-way.")], Marker: "•")),
        Block(
            "```\nconst models = await provider.models()\nconst model = models.find((m) => m.id === session.model)\n```",
            new TextBlock(TextBlockKind.Code, [new TextSpan("const models = await provider.models()\nconst model = models.find((m) => m.id === session.model)")])),
        Block("That keeps every model call behind one interface.", new TextBlock(TextBlockKind.Paragraph, [new TextSpan("That keeps every model call behind one interface.")])),
    ];

    private static ScriptedBlock Block(string source, TextBlock closed) => new(source, closed);

    // docs/design/WsNew.dc.html.
    private static FakeWorld NewThread(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        ProjectSource source = new(ProjectSaffron);
        world.Workspace.Publish(new SelectionChanged(new NewThreadSelected(source)));
        world.Workspace.SetNewThread(new NewThreadState(
            source,
            new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron),
            string.Empty,
            new ComposerState(SendBlock.None, [Chip("workflow", "Feature build"), Chip("permissions", "Ask before edits"), Chip("provider", ProviderName)]),
            OtherWorkingThreads: 1));
        return world;
    }

    // docs/design/Main.dc.html.
    private static FakeWorld ActiveThread(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        world.Workspace.Publish(new SelectionChanged(new ThreadSelected(MainThread)));
        return world;
    }

    /// <summary>The frames' side panel, a connected provider and the Main frame's thread.</summary>
    private static FakeWorld Connected(TimeProvider? time, FixtureScreen screen)
    {
        FakeWorld world = new(time) { Screen = screen, AvatarInitials = "GH", Reply = ExampleReply };
        world.Use(new FakeProviderSettings(Card(ProviderConnection.Connected, SecretStoreProblem.None, isStored: true, Runtime(RuntimeState.Found))));
        world.Use(new FakeWorkspaceService(new WorkspaceSnapshot(
            [new ThreadRow(OutlineThread, "Outline for the agents talk", ThreadState.Done, ThreadStateReason.None), new ThreadRow(EmbeddingThread, "Compare embedding models", ThreadState.Done, ThreadStateReason.None)],
            [
                new ProjectRow(ProjectSaffron, ProjectSaffron,
                [
                    new ThreadRow(MainThread, "Model calls behind a Provider", ThreadState.Working, ThreadStateReason.None),
                    new ThreadRow(WorkflowFileThread, "Document the workflow file", ThreadState.NeedsYou, ThreadStateReason.Approval),
                ]),
                new ProjectRow("squirrel-notes", "squirrel-notes", []),
                new ProjectRow("fragile", "fragile", []),
            ],
            new NewThreadSelected(new ScratchpadSource()),
            NeedsYouCount: 1,
            new ProviderFooter(ProviderName, CredentialLabel, ProviderConnection.Connected)))
        {
            DefaultComposer = new ComposerState(SendBlock.None, ReplyChips),
        });
        world.Threads.StartedComposer = new ComposerState(SendBlock.None, ReplyChips);

        world.Threads.AddThread(
            new ThreadHeader(MainThread, "Model calls behind a Provider", new ThreadLocation(ThreadLocationKind.Project, ProjectSaffron), ThreadState.Working, ThreadStateReason.None, CanPause: true),
            [
                new UserMessageItem(1, "Put every model call behind one Provider interface, so Bedrock can be added later without touching core."),
                new AgentMessageItem(4,
                [
                    new TextBlock(TextBlockKind.ListItem, [new TextSpan("src/core/session.ts", SpanStyle.Code), new TextSpan(" imports Anthropic model ids. Core should ask the provider.")], Marker: "1."),
                    new TextBlock(TextBlockKind.ListItem, [new TextSpan("No contract test covers cancelling a stream part-way.")], Marker: "2."),
                    ExampleReply[1].Closed,
                ], IsStreaming: false, WasInterrupted: false),
            ],
            new ComposerState(SendBlock.None, ReplyChips),
            ExampleEvents);
        AddQuietThread(world, OutlineThread, "Outline for the agents talk");
        AddQuietThread(world, EmbeddingThread, "Compare embedding models");
        AddQuietThread(world, WorkflowFileThread, "Document the workflow file");
        return world;
    }

    private static FakeWorld NotConnected(TimeProvider? time, ProviderConnection connection, SecretStoreProblem problem, SendBlock block, bool isStored)
    {
        // A reply long enough to pause by hand, or by a script, before it ends.
        FakeWorld world = new(time) { Reply = [.. Enumerable.Repeat(ExampleReply, ScriptedReplyRepeats).SelectMany(blocks => blocks)] };
        world.Use(new FakeProviderSettings(Card(connection, problem, isStored, Runtime(RuntimeState.Found))));
        world.Use(new FakeWorkspaceService(new WorkspaceSnapshot([], [], new NewThreadSelected(new ScratchpadSource()), 0, new ProviderFooter(ProviderName, CredentialLabel, connection)))
        {
            DefaultComposer = new ComposerState(block, ReplyChips),
        });
        world.Threads.StartBlock = block;
        world.Threads.StartedComposer = new ComposerState(SendBlock.None, ReplyChips);

        // Saving a token connects the provider, as the engine would: the composer unblocks and the footer follows.
        world.Providers.SaveResult = call =>
        {
            if (call.Value.IsEmpty)
            {
                return new CredentialSaveResult(CredentialSaveOutcome.Empty);
            }

            if (problem != SecretStoreProblem.None)
            {
                return new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, problem);
            }

            Connect(world);
            return new CredentialSaveResult(CredentialSaveOutcome.Saved);
        };
        return world;
    }

    private static FakeWorld Locked(TimeProvider? time)
    {
        FakeWorld world = NotConnected(time, ProviderConnection.SecretStoreLocked, SecretStoreProblem.Locked, SendBlock.SecretStoreLocked, isStored: true);
        world.Providers.OnRefresh = call =>
        {
            // "Unlock" is a refresh that may prompt; the fixture's keychain then opens.
            if (call.MayPrompt)
            {
                world.Providers.Change(call.Provider, card => card with { Connection = ProviderConnection.Connected, StoreProblem = SecretStoreProblem.None });
                Connect(world);
            }
        };
        return world;
    }

    private static FakeWorld MissingRuntime(TimeProvider? time)
    {
        FakeWorld world = NotConnected(time, ProviderConnection.RuntimeMissing, SecretStoreProblem.None, SendBlock.RuntimeMissing, isStored: true);
        world.Providers.Publish(Card(ProviderConnection.RuntimeMissing, SecretStoreProblem.None, isStored: true, Runtime(RuntimeState.Missing)));
        return world;
    }

    private static void Connect(FakeWorld world)
    {
        world.Threads.StartBlock = SendBlock.None;
        world.Workspace.DefaultComposer = new ComposerState(SendBlock.None, ReplyChips);
        world.Workspace.SetNewThread(world.Workspace.NewThreadOf(new ScratchpadSource()) with { Composer = new ComposerState(SendBlock.None, ReplyChips) });
        world.Workspace.Publish(new ProviderFooterChanged(new ProviderFooter(ProviderName, CredentialLabel, ProviderConnection.Connected)));
    }

    /// <summary>One Scratchpad thread whose turn broke with <paramref name="error"/>.</summary>
    private static FakeWorld Failed(TimeProvider? time, ProviderConnection connection, SendBlock block, RunErrorItem error)
    {
        FakeWorld world = NotConnected(time, connection, SecretStoreProblem.None, block, isStored: true);
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, "Compare embedding models", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Failed, ThreadStateReason.None, CanPause: false),
            [new UserMessageItem(1, "Compare embedding models for the notes search."), error],
            new ComposerState(block, ReplyChips),
            ExampleEvents);
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, "Compare embedding models", ThreadState.Failed, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        return world;
    }

    private static FakeWorld Stream(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        AddWorkingScratchpadThread(world, [new UserMessageItem(1, "Put every model call behind one Provider interface.")]);
        return world;
    }

    /// <summary>5,000 items, the newest still streaming: the performance fixture (AC-25).</summary>
    private static FakeWorld Long(TimeProvider? time)
    {
        FakeWorld world = Connected(time, FixtureScreen.Workspace);
        Random random = new(LongThreadSeed);
        List<ThreadItem> items = [];
        for (int seq = 1; seq <= LongThreadItems; seq++)
        {
            string text = Filler(random, seq);
            items.Add(seq % 2 == 1
                ? new UserMessageItem(seq, text)
                : new AgentMessageItem(seq, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)])], IsStreaming: false, WasInterrupted: false));
        }

        AddWorkingScratchpadThread(world, items);
        world.Reply = [.. Enumerable.Range(0, LongReplyParagraphs).Select(index =>
        {
            string text = Filler(random, index);
            return Block(text, new TextBlock(TextBlockKind.Paragraph, [new TextSpan(text)]));
        })];
        return world;
    }

    private static void AddWorkingScratchpadThread(FakeWorld world, IEnumerable<ThreadItem> items)
    {
        const string title = "Streaming reply";
        world.Threads.AddThread(
            new ThreadHeader(ScriptedThread, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Working, ThreadStateReason.None, CanPause: true),
            items,
            new ComposerState(SendBlock.ThreadBusy, ReplyChips));
        world.Workspace.Publish(
            new ThreadRowChanged(new ThreadRow(ScriptedThread, title, ThreadState.Working, ThreadStateReason.None), null, 0),
            new SelectionChanged(new ThreadSelected(ScriptedThread)));
        world.StreamsOnStart = ScriptedThread;
    }

    private static void AddQuietThread(FakeWorld world, ThreadId id, string title) => world.Threads.AddThread(
        new ThreadHeader(id, title, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false),
        [new UserMessageItem(1, title), new AgentMessageItem(2, [new TextBlock(TextBlockKind.Paragraph, [new TextSpan("Done.")])], IsStreaming: false, WasInterrupted: false)],
        new ComposerState(SendBlock.None, ReplyChips),
        ExampleEvents);

    private static string Filler(Random random, int index)
    {
        const string sentence = "The provider interface keeps every model call in one place so another adapter is a new file. ";
        int length = random.Next(4) == 0 ? random.Next(300, 900) : random.Next(20, 260);
        string text = string.Create(CultureInfo.InvariantCulture, $"#{index} ") + string.Concat(Enumerable.Repeat(sentence, (length / sentence.Length) + 1));
        return text[..length].TrimEnd();
    }

    private static ComposerChip Chip(string id, string label, bool isLiteral = false) => new(id, label, isLiteral, HasMenu: true);

    private static IReadOnlyList<ComposerChip> ReplyChips { get; } = [Chip("agent", "developer"), Chip("model", "sonnet", isLiteral: true), Chip("permissions", "Ask before edits")];

    private static RuntimeCard Runtime(RuntimeState state) => new(RuntimeName, state, state == RuntimeState.Found ? RuntimeVersion : null, IsTestedVersion: true);

    private static ProviderCard Card(ProviderConnection connection, SecretStoreProblem problem, bool isStored, RuntimeCard runtime) => new(
        Provider, ProviderName, IsDefault: true, connection, problem,
        new CredentialCard("claude-token", CredentialLabel, "Paste the token from `claude setup-token`", isStored),
        runtime,
        [new ModelChip("opus", false), new ModelChip("sonnet", true), new ModelChip("haiku", false)]);

    // The seven events a finished turn leaves, in the order AC-3 gives. Sizes and names only, never text.
    private static IReadOnlyList<EventLogRow> ExampleEvents { get; } =
    [
        Event(1, "message", null, ("role", "user"), ("chars", "104")),
        Event(2, "state_changed", null, ("from", "draft"), ("to", "working")),
        Event(3, "step_started", "s1", ("step", "1")),
        Event(4, "message", "s1", ("role", "agent"), ("chars", "187")),
        Event(5, "usage", "s1", ("input", "1204"), ("output", "58"), ("cache_read", "0"), ("cache_write", "0")),
        Event(6, "step_finished", "s1", ("step", "1")),
        Event(7, "state_changed", null, ("from", "working"), ("to", "done")),
    ];

    private static EventLogRow Event(long seq, string kind, string? step, params (string Name, string Value)[] fields) => new(
        seq,
        new DateTimeOffset(2026, 11, 30, 9, 14, 0, TimeSpan.Zero).AddSeconds(seq),
        kind,
        step,
        [.. fields.Select(field => new EventLogField(field.Name, field.Value))]);
}
