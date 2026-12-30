using Saffron.Contracts.Threads;

namespace Saffron.Contracts.Fakes;

public sealed record StartCall(ThreadSource Source, string Text);

public sealed record SendCall(ThreadId Thread, string Text)
{
    /// <summary>What was attached (feature 0044, AC-16).</summary>
    public IReadOnlyList<MessageAttachment> Attachments { get; init; } = [];
}

public sealed record AnswerCall(ThreadId Thread, long RequestSeq, ApprovalAnswer Answer, string? Note);

/// <summary>
/// Threads in memory. <see cref="Publish"/> is the engine's voice: it applies deltas to the stored thread
/// (so a later subscriber's reset is right) and sends them to every subscriber as one batch. Start, send and
/// pause do the smallest believable thing and then call <see cref="TurnStarted"/>, where a fixture plays a
/// reply. An unknown thread behaves as the contract rules: commands do nothing, an observer gets one
/// <see cref="ThreadRemoved"/>, reads are empty.
/// </summary>
public sealed class FakeThreadService : IThreadService
{
    public const int TitleLength = 60;

    private readonly Lock _gate = new();
    private readonly Dictionary<ThreadId, Record> _threads = [];
    private readonly List<StartCall> _starts = [];
    private readonly List<SendCall> _sends = [];
    private readonly List<ThreadId> _pauses = [];
    private readonly List<ThreadId> _deletes = [];
    private readonly List<Placement> _placements = [];
    private readonly List<string?> _agentStarts = [];
    private readonly List<AgentOrigin> _agentOrigins = [];
    private readonly List<(ThreadId Thread, WorkspaceRemoval Removal)> _removals = [];
    private readonly Dictionary<ThreadId, DeletionPrompt> _deletionPrompts = [];
    private int _nextId;

    /// <summary>Why a start is refused. <see cref="SendBlock.None"/> lets it through.</summary>
    public SendBlock StartBlock { get; set; } = SendBlock.None;

    /// <summary>With <see cref="StartBlock"/>: the git setting it names.</summary>
    public string? StartSetting { get; set; }

    /// <summary>The composer a started thread gets.</summary>
    public ComposerState StartedComposer { get; set; } = new(SendBlock.None, []);

    /// <summary>Raised once a start or a send has been accepted and the thread is working.</summary>
    public event Action<ThreadId>? TurnStarted;

    /// <summary>Raised after a thread's header changed, was created (<c>true</c>) or was removed (header null).</summary>
    public event Action<ThreadId, ThreadHeader?>? HeaderPublished;

    public IReadOnlyList<StartCall> Starts => Snapshot(_starts);

    public IReadOnlyList<SendCall> Sends => Snapshot(_sends);

    public IReadOnlyList<ThreadId> Pauses => Snapshot(_pauses);

    public IReadOnlyList<ThreadId> Deletes => Snapshot(_deletes);

    /// <summary>The placement of every start that named one (feature 0004, section 8.1), in order.</summary>
    public IReadOnlyList<Placement> Placements => Snapshot(_placements);

    /// <summary>The agent named by each start that named one (feature 0007), in order.</summary>
    public IReadOnlyList<string?> AgentStarts => Snapshot(_agentStarts);

    /// <summary>The folder each start that named one chose its agent in (review 0001, 3a m-2), in order.</summary>
    public IReadOnlyList<AgentOrigin> AgentOrigins => Snapshot(_agentOrigins);

    /// <summary>What <see cref="ListAgentsAsync"/> returns: by default the built-in assistant only.</summary>
    public IReadOnlyList<AgentChoice> Agents { get; set; } = [new AgentChoice("assistant", "Saffron's own assistant", AgentOrigin.BuiltIn, null)];

    /// <summary>In place of <see cref="Agents"/>, what each place has.</summary>
    public Func<ThreadSource, IReadOnlyList<AgentChoice>>? AgentsOf { get; set; }

    /// <summary>When set, a start that names an agent is refused with this reason.</summary>
    public string? RefuseAgentsWith { get; set; }

    /// <summary>Every delete that named a removal choice, in order.</summary>
    public IReadOnlyList<(ThreadId Thread, WorkspaceRemoval Removal)> Removals => Snapshot(_removals);

    /// <summary>The prompt <see cref="DescribeDeletionAsync"/> gives for <paramref name="thread"/>; without one, a thread with no worktree.</summary>
    public void SetDeletionPrompt(ThreadId thread, DeletionPrompt prompt)
    {
        lock (_gate)
        {
            _deletionPrompts[thread] = prompt;
        }
    }

    /// <param name="waiting">Approval cards, oldest first: the first is shown, the rest wait behind it (feature 0003, D-23).</param>
    /// <param name="rounds">The rounds card shown (feature 0016, section 4).</param>
    /// <param name="gate">The sign-off card shown (feature 0016, section 5).</param>
    public void AddThread(
        ThreadHeader header, IEnumerable<ThreadItem> items, ComposerState composer, IEnumerable<EventLogRow>? events = null, FailureCard? failure = null,
        IReadOnlyList<ApprovalCard>? waiting = null, RoundsCard? rounds = null, GateCard? gate = null)
    {
        lock (_gate)
        {
            Record record = new(_gate, header, [.. items], composer, [.. events ?? []]) { Failure = failure, Rounds = rounds, Gate = gate };
            record.Waiting.AddRange(waiting ?? []);
            record.Approval = record.Waiting.Count == 0 ? null : record.Waiting[0] with { MoreWaiting = record.Waiting.Count - 1 };
            _threads[header.Id] = record;
        }
    }

    public ThreadHeader? HeaderOf(ThreadId thread)
    {
        lock (_gate)
        {
            return _threads.TryGetValue(thread, out Record? record) ? record.Header : null;
        }
    }

    public IReadOnlyList<ThreadItem> ItemsOf(ThreadId thread)
    {
        lock (_gate)
        {
            return _threads.TryGetValue(thread, out Record? record) ? [.. record.Items] : [];
        }
    }

    /// <summary>The next free sequence number of <paramref name="thread"/>.</summary>
    public long NextSeq(ThreadId thread)
    {
        lock (_gate)
        {
            return _threads.TryGetValue(thread, out Record? record) ? record.NextSeq() : 1;
        }
    }

    /// <summary>Applies <paramref name="deltas"/> to the thread and sends them as one batch.</summary>
    public void Publish(ThreadId thread, params ThreadDelta[] deltas)
    {
        ThreadHeader? header = null;
        bool headerChanged = false;
        lock (_gate)
        {
            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return;
            }

            foreach (ThreadDelta delta in deltas)
            {
                record.Apply(delta);
                headerChanged |= delta is HeaderChanged or ThreadReset or ThreadRemoved;
            }

            record.Deltas.Publish(new ThreadDeltaBatch(deltas));
            if (deltas.Any(delta => delta is ThreadRemoved))
            {
                _threads.Remove(thread);
                record.Deltas.Complete();
                record.EventFeed.Complete();
            }
            else
            {
                header = record.Header;
            }
        }

        if (headerChanged)
        {
            HeaderPublished?.Invoke(thread, header);
        }
    }

    /// <summary>Adds rows to the thread's event log and sends them to its observers.</summary>
    public void AppendEvents(ThreadId thread, params EventLogRow[] rows)
    {
        lock (_gate)
        {
            if (_threads.TryGetValue(thread, out Record? record))
            {
                record.Events.AddRange(rows);
                record.EventFeed.Publish(new EventLogBatch(false, rows, record.Events.Count > rows.Length));
            }
        }
    }

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, CancellationToken cancellationToken)
    {
        ThreadHeader header;
        lock (_gate)
        {
            _starts.Add(new StartCall(source, text));
            if (StartBlock != SendBlock.None)
            {
                return Task.FromResult<StartThreadResult>(new ThreadRefused(StartBlock) { Setting = StartSetting });
            }

            ThreadId id = new($"fake-{++_nextId:D4}");
            ThreadLocation location = source is ProjectSource project
                ? new ThreadLocation(ThreadLocationKind.Project, project.ProjectId)
                : new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad");
            header = new ThreadHeader(id, TitleOf(text), location, ThreadState.Working, ThreadStateReason.None, CanPause: true);
            _threads[id] = new Record(_gate, header, [new UserMessageItem(1, text)], StartedComposer with { Block = SendBlock.ThreadBusy }, StartEvents(text.Length));
        }

        HeaderPublished?.Invoke(header.Id, header);
        TurnStarted?.Invoke(header.Id);
        return Task.FromResult<StartThreadResult>(new ThreadStarted(header.Id));
    }

    /// <summary>
    /// While set, a start that names a placement waits for it before it answers: a worktree that takes a while to make
    /// (feature 0004, section 4.1, DQ-54).
    /// </summary>
    public Task? PlacedStartsWaitFor { get; set; }

    public async Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement placement, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _placements.Add(placement);
        }

        if (PlacedStartsWaitFor is { } wait)
        {
            try
            {
                await wait.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // As the engine (DQ-54): a start cancelled before its thread is written makes nothing.
                return new ThreadStartCancelled();
            }
        }

        return await StartAsync(source, text, cancellationToken).ConfigureAwait(false);
    }

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string? agent, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _agentStarts.Add(agent);
        }

        return agent is not null && RefuseAgentsWith is string reason
            ? Task.FromResult<StartThreadResult>(new AgentRefused(reason))
            : placement is null ? StartAsync(source, text, cancellationToken) : StartAsync(source, text, placement, cancellationToken);
    }

    public Task<StartThreadResult> StartAsync(ThreadSource source, string text, Placement? placement, string agent, AgentOrigin origin, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _agentOrigins.Add(origin);
        }

        return StartAsync(source, text, placement, (string?)agent, cancellationToken);
    }

    private readonly List<CheckerChoice> _checkerStarts = [];

    /// <summary>Every start with the checker on, in order (feature 0046).</summary>
    public IReadOnlyList<CheckerChoice> CheckerStarts => Snapshot(_checkerStarts);

    public Task<StartThreadResult> StartAsync(
        ThreadSource source, string text, Placement? placement, string? agent, AgentOrigin? origin, CheckerChoice checker, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _checkerStarts.Add(checker);
        }

        return agent is not null && origin is AgentOrigin from
            ? StartAsync(source, text, placement, agent, from, cancellationToken)
            : StartAsync(source, text, placement, agent, cancellationToken);
    }

    public Task<IReadOnlyList<AgentChoice>> ListAgentsAsync(ThreadSource source, CancellationToken cancellationToken) => Task.FromResult(AgentsOf?.Invoke(source) ?? Agents);

    /// <summary>What <see cref="PreviewImportAsync"/> returns: by default nothing to import.</summary>
    public ImportPreviewResult ImportPreview { get; set; } = new ImportRefused(ImportRefusal.NothingToImport);

    /// <summary>What <see cref="ImportAsync"/> returns.</summary>
    public ImportResult ImportResult { get; set; } = new ImportDone([], []);

    /// <summary>Every preview asked for (source, folder) and every import (id, rewrite), in order.</summary>
    public List<(ThreadSource Into, string Folder)> ImportPreviews { get; } = [];

    public List<(string Id, bool Rewrite)> Imports { get; } = [];

    public Task<ImportPreviewResult> PreviewImportAsync(ThreadSource into, string folder, CancellationToken cancellationToken)
    {
        ImportPreviews.Add((into, folder));
        return Task.FromResult(ImportPreview);
    }

    public Task<ImportResult> ImportAsync(string previewId, bool rewrite, CancellationToken cancellationToken)
    {
        Imports.Add((previewId, rewrite));
        return Task.FromResult(ImportResult);
    }

    /// <summary>Every preview let go without importing, in order.</summary>
    public List<string> DiscardedImports { get; } = [];

    public Task DiscardImportAsync(string previewId, CancellationToken cancellationToken)
    {
        DiscardedImports.Add(previewId);
        return Task.CompletedTask;
    }

    /// <summary>What <see cref="ListDefinitionsAsync"/> returns, for every place.</summary>
    public DefinitionCatalog Definitions { get; set; } = new(null, [], []);

    /// <summary>The files <see cref="ReadDefinitionAsync"/> serves, by definition; an absent one reads as null.</summary>
    public Dictionary<DefinitionRef, DefinitionDocument> DefinitionFiles { get; } = [];

    /// <summary>The places listed, in order.</summary>
    public List<ThreadSource> DefinitionLists { get; } = [];

    /// <summary>Each save asked for: the definition, the text and the version named.</summary>
    public List<(ThreadSource Place, DefinitionRef Ref, string Text, string Version)> DefinitionSaves { get; } = [];

    /// <summary>When set, what every save returns; otherwise a save is accepted, its version the text's length.</summary>
    public DefinitionSaveResult? SaveResult { get; set; }

    /// <summary>What <see cref="NewAgentAsync"/> returns.</summary>
    public DefinitionSaveResult NewAgentResult { get; set; } = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);

    /// <summary>Called as a list is read, on the reading thread, before it is handed back (feature 0014): where a test acts at that moment.</summary>
    public Action? OnListDefinitions { get; set; }

    public Task<DefinitionCatalog> ListDefinitionsAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        DefinitionLists.Add(place);
        OnListDefinitions?.Invoke();
        return Task.FromResult(Definitions);
    }

    public Task<DefinitionDocument?> ReadDefinitionAsync(ThreadSource place, DefinitionRef definition, CancellationToken cancellationToken) =>
        Task.FromResult(DefinitionFiles.GetValueOrDefault(definition));

    /// <summary>When set, a save of a definition waits for it once asked, as a save waits on the command lease while a command runs in the project.</summary>
    public TaskCompletionSource? SaveHold { get; set; }

    public async Task<DefinitionSaveResult> SaveDefinitionAsync(ThreadSource place, DefinitionRef definition, string text, string version, CancellationToken cancellationToken)
    {
        DefinitionSaves.Add((place, definition, text, version));
        if (SaveHold is { } hold)
        {
            await hold.Task.ConfigureAwait(false);
        }

        if (SaveResult is { } result)
        {
            return result;
        }

        string saved = text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (DefinitionFiles.TryGetValue(definition, out DefinitionDocument? document))
        {
            DefinitionFiles[definition] = document with { Text = text, Version = saved, Problem = null };
        }

        return new DefinitionSaved(definition, saved);
    }

    public Task<DefinitionSaveResult> NewAgentAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        NewDefinitions.Add("agent");
        NewDefinitionPlaces.Add(place);
        return Task.FromResult(NewAgentResult);
    }

    /// <summary>What <see cref="NewSkillAsync"/> returns.</summary>
    public DefinitionSaveResult NewSkillResult { get; set; } = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);

    /// <summary>How many times <see cref="NewAgentAsync"/> and <see cref="NewSkillAsync"/> were asked, in order ("agent", "skill").</summary>
    public List<string> NewDefinitions { get; } = [];

    /// <summary>The place each new agent or skill was made in, in the order of <see cref="NewDefinitions"/>.</summary>
    public List<ThreadSource> NewDefinitionPlaces { get; } = [];

    /// <summary>The skills' pages <see cref="ReadSkillAsync"/> serves; an absent one reads as null.</summary>
    public Dictionary<DefinitionRef, SkillFolder> SkillFolders { get; } = [];

    /// <summary>The files of skills other than <c>SKILL.md</c> <see cref="ReadSkillFileAsync"/> serves, by skill and path.</summary>
    public Dictionary<(DefinitionRef Skill, string File), DefinitionDocument> SkillFiles { get; } = [];

    /// <summary>Each skill-file save asked for.</summary>
    public List<(ThreadSource Place, DefinitionRef Skill, string File, string Text, string Version)> SkillFileSaves { get; } = [];

    /// <summary>Each file added to a skill.</summary>
    public List<(ThreadSource Place, DefinitionRef Skill, string File)> SkillFileAdds { get; } = [];

    /// <summary>When set, what adding a file returns; otherwise the file is added, empty, to the skill's page and its files.</summary>
    public DefinitionSaveResult? AddSkillFileResult { get; set; }

    public Task<DefinitionSaveResult> NewSkillAsync(ThreadSource place, CancellationToken cancellationToken)
    {
        NewDefinitions.Add("skill");
        NewDefinitionPlaces.Add(place);
        return Task.FromResult(NewSkillResult);
    }

    public Task<SkillFolder?> ReadSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken) =>
        Task.FromResult(SkillFolders.GetValueOrDefault(skill));

    public Task<DefinitionDocument?> ReadSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken) =>
        Task.FromResult(file == "SKILL.md" && DefinitionFiles.TryGetValue(skill, out DefinitionDocument? main) ? main : SkillFiles.GetValueOrDefault((skill, file)));

    public Task<DefinitionSaveResult> SaveSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, string text, string version, CancellationToken cancellationToken)
    {
        SkillFileSaves.Add((place, skill, file, text, version));
        if (SaveResult is { } result)
        {
            return Task.FromResult(result);
        }

        string saved = text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (SkillFiles.TryGetValue((skill, file), out DefinitionDocument? document))
        {
            SkillFiles[(skill, file)] = document with { Text = text, Version = saved };
        }

        return Task.FromResult<DefinitionSaveResult>(new DefinitionSaved(skill, saved));
    }

    public Task<DefinitionSaveResult> AddSkillFileAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        SkillFileAdds.Add((place, skill, file));
        if (AddSkillFileResult is { } result)
        {
            return Task.FromResult(result);
        }

        string shown = SkillFolders.TryGetValue(skill, out SkillFolder? folder) ? folder.ShownPath + file : file;
        SkillFiles[(skill, file)] = new DefinitionDocument(skill, shown, string.Empty, "0", null, file);
        if (folder is not null)
        {
            SkillFolders[skill] = folder with { Files = [.. folder.Files, new SkillFileRow(file, SkillFileKind.Text)] };
        }

        return Task.FromResult<DefinitionSaveResult>(new DefinitionSaved(skill, "0"));
    }

    /// <summary>Each package preview (place, file), Git preview (place, address, folder) and Import again (place, skill) asked for.</summary>
    public List<(ThreadSource Into, string File)> PackagePreviews { get; } = [];

    public List<(ThreadSource Into, string Address, string? Folder)> GitPreviews { get; } = [];

    public List<(ThreadSource Place, DefinitionRef Skill)> ImportAgainPreviews { get; } = [];

    public Task<ImportPreviewResult> PreviewSkillPackageImportAsync(ThreadSource into, string file, CancellationToken cancellationToken)
    {
        PackagePreviews.Add((into, file));
        return Task.FromResult(ImportPreview);
    }

    /// <summary>When set, a Git preview waits for it once asked, as a fetch takes its time; cancelling the preview stops the wait.</summary>
    public TaskCompletionSource? GitPreviewGate { get; set; }

    /// <summary>True once a Git preview was stopped by its cancellation token (DQ-116: Cancel stops the fetch).</summary>
    public bool GitPreviewCancelled { get; private set; }

    /// <summary>The Git preview finishes once <see cref="GitPreviewGate"/> opens, whatever its token says.</summary>
    public bool GitPreviewIgnoresCancel { get; set; }

    public async Task<ImportPreviewResult> PreviewSkillGitImportAsync(ThreadSource into, string address, string? folder, CancellationToken cancellationToken)
    {
        GitPreviews.Add((into, address, folder));
        if (GitPreviewGate is { } gate)
        {
            try
            {
                // A fetch that ignores its token lets a test cancel after the preview was made, before it is shown.
                await (GitPreviewIgnoresCancel ? gate.Task : gate.Task.WaitAsync(cancellationToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                GitPreviewCancelled = true;
                throw;
            }
        }

        return ImportPreview;
    }

    public Task<ImportPreviewResult> PreviewImportAgainAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        ImportAgainPreviews.Add((place, skill));
        return Task.FromResult(ImportPreview);
    }

    /// <summary>Each export asked for, and what it returns.</summary>
    public List<(ThreadSource Place, DefinitionRef Skill, string File)> Exports { get; } = [];

    public SkillExportResult ExportResult { get; set; } = new(true, "~/caveman.zip", null);

    public Task<SkillExportResult> ExportSkillAsync(ThreadSource place, DefinitionRef skill, string file, CancellationToken cancellationToken)
    {
        Exports.Add((place, skill, file));
        return Task.FromResult(ExportResult);
    }

    /// <summary>Each duplicate asked for, and what it returns.</summary>
    public List<DefinitionRef> Duplicates { get; } = [];

    public DefinitionSaveResult DuplicateResult { get; set; } = new DefinitionNotSaved(DefinitionSaveRefusal.Unwritable);

    /// <summary>When set, each duplicate waits for it before it returns.</summary>
    public Task? DuplicateGate { get; set; }

    public async Task<DefinitionSaveResult> DuplicateSkillAsync(ThreadSource place, DefinitionRef skill, CancellationToken cancellationToken)
    {
        lock (Duplicates)
        {
            Duplicates.Add(skill);
        }

        if (DuplicateGate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        return DuplicateResult;
    }

    /// <summary>Each agent a skill was added to; the skill's page then lists it as carrying it, unless <see cref="CarryResult"/> is set.</summary>
    public List<(DefinitionRef Skill, string Agent)> Carries { get; } = [];

    public DefinitionSaveResult? CarryResult { get; set; }

    public Task<DefinitionSaveResult> AddSkillToAgentAsync(ThreadSource place, DefinitionRef skill, string agent, CancellationToken cancellationToken)
    {
        Carries.Add((skill, agent));
        if (CarryResult is { } result)
        {
            return Task.FromResult(result);
        }

        if (SkillFolders.TryGetValue(skill, out SkillFolder? folder))
        {
            SkillFolders[skill] = folder with { CarriedBy = [.. folder.CarriedBy, agent], CanCarry = [.. (folder.CanCarry ?? []).Where(name => name != agent)] };
        }

        return Task.FromResult<DefinitionSaveResult>(new DefinitionSaved(new DefinitionRef(DefinitionKind.Agent, agent, skill.Origin), "1"));
    }

    /// <summary>Each Safety switch asked for; the page then reads the new value.</summary>
    public List<(DefinitionRef Skill, bool Ask)> ScriptsSettings { get; } = [];

    public Task<DefinitionSaveResult> SetSkillScriptsAskAsync(ThreadSource place, DefinitionRef skill, bool ask, CancellationToken cancellationToken)
    {
        ScriptsSettings.Add((skill, ask));
        if (SkillFolders.TryGetValue(skill, out SkillFolder? folder))
        {
            SkillFolders[skill] = folder with { AsksBeforeScripts = ask };
        }

        return Task.FromResult<DefinitionSaveResult>(new DefinitionSaved(skill, "2"));
    }

    public Task<SendBlock> SendAsync(ThreadId thread, string text, CancellationToken cancellationToken) => SendAsync(thread, text, [], cancellationToken);

    public Task<SendBlock> SendAsync(ThreadId thread, string text, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken)
    {
        Require(attachments);
        Refuses();
        ThreadHeader header;
        ComposerState composer;
        long seq;
        lock (_gate)
        {
            _sends.Add(new SendCall(thread, text) { Attachments = attachments });
            if (TakeAnswerBlock() is SendBlock refused and not SendBlock.None)
            {
                return Task.FromResult(refused);
            }

            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return Task.FromResult(SendBlock.None);
            }

            if (record.Composer.Block != SendBlock.None)
            {
                return Task.FromResult(record.Composer.Block);
            }

            header = record.Header with { State = ThreadState.Working, Reason = ThreadStateReason.None, CanPause = true };
            composer = record.Composer with { Block = SendBlock.ThreadBusy };
            seq = record.NextSeq();
            KeepAttachments(thread, seq, attachments);
        }

        Publish(thread, new ItemsAppended([new UserMessageItem(seq, text) { Attachments = SentOf(attachments) }]), new HeaderChanged(header), new ComposerChanged(composer));
        TurnStarted?.Invoke(thread);
        return Task.FromResult(SendBlock.None);
    }

    public Task PauseAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        ThreadHeader header;
        ComposerState composer;
        ThreadDelta[] closing;
        lock (_gate)
        {
            _pauses.Add(thread);
            if (!_threads.TryGetValue(thread, out Record? record) || record.Header.State != ThreadState.Working)
            {
                return Task.CompletedTask;
            }

            header = record.Header with { State = ThreadState.Stopped, Reason = ThreadStateReason.Paused, CanPause = false };
            composer = record.Composer with { Block = SendBlock.None };
            closing = [.. record.Items.OfType<AgentMessageItem>().Where(item => item.IsStreaming).Select(item => new MessageClosed(item.Seq, WasInterrupted: true))];
        }

        Publish(thread, [.. closing, new HeaderChanged(header), new ComposerChanged(composer)]);
        return Task.CompletedTask;
    }

    /// <summary>The text a Retry with no note sends (feature 0002, departure X-5). The engine owns the real one.</summary>
    public const string RetryText = "Continue from where you stopped. Your last tool call may already have run: check before repeating a change.";

    private readonly List<(ThreadId Thread, string? Note)> _retries = [];
    private readonly List<ThreadId> _stops = [];

    /// <summary>Every Retry asked for, with its note, in order.</summary>
    public IReadOnlyList<(ThreadId Thread, string? Note)> Retries => Snapshot(_retries);

    /// <summary>Every Stop the thread asked for, in order.</summary>
    public IReadOnlyList<ThreadId> Stops => Snapshot(_stops);

    /// <summary>What RetryAsync answers. With None, a Failed thread whose card can be retried resumes, as the engine would.</summary>
    public SendBlock RetryResult { get; set; } = SendBlock.None;

    /// <summary>What a message, a Retry and One more round throw, as the engine does for an argument it can't take, once <see cref="Refuses"/> says so.</summary>
    public Exception? Thrown { get; set; }

    private void Refuses()
    {
        if (Thrown is { } thrown)
        {
            throw thrown;
        }
    }

    private readonly List<IReadOnlyList<MessageAttachment>> _retryAttachments = [];

    /// <summary>What each of <see cref="Retries"/> had attached (feature 0044, AC-16); empty for none.</summary>
    public IReadOnlyList<IReadOnlyList<MessageAttachment>> RetryAttachments => Snapshot(_retryAttachments);

    public Task<SendBlock> RetryAsync(ThreadId thread, string? note, CancellationToken cancellationToken) => RetryAsync(thread, note, [], cancellationToken);

    public Task<SendBlock> RetryAsync(ThreadId thread, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken)
    {
        Require(attachments);
        Refuses();
        ThreadHeader header;
        ComposerState composer;
        long seq;
        lock (_gate)
        {
            _retries.Add((thread, note));
            _retryAttachments.Add(attachments);
            if (RetryResult != SendBlock.None)
            {
                return Task.FromResult(RetryResult);
            }

            if (_threads.TryGetValue(thread, out Record? queued) && queued.Header.State == ThreadState.Queued)
            {
                return Task.FromResult(SendBlock.Queued);
            }

            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return Task.FromResult(SendBlock.None);
            }

            if (record.Header.State != ThreadState.Failed || record.Failure is not { CanRetry: true })
            {
                return Task.FromResult(SendBlock.ThreadBusy);
            }

            header = record.Header with { State = ThreadState.Working, Reason = ThreadStateReason.None, CanPause = true };
            composer = record.Composer with { Block = SendBlock.ThreadBusy };
            seq = record.NextSeq();
            KeepAttachments(thread, seq, attachments);
        }

        Publish(thread, new ItemsAppended([new UserMessageItem(seq, note ?? string.Empty, IsRetry: true, DateTimeOffset.UtcNow) { Attachments = SentOf(attachments) }]), new FailureChanged(null), new HeaderChanged(header), new ComposerChanged(composer));
        TurnStarted?.Invoke(thread);
        return Task.FromResult(SendBlock.None);
    }

    private readonly List<ThreadId> _nowStarts = [];

    /// <summary>Every Start now asked for, in order (feature 0037, AC-5).</summary>
    public IReadOnlyList<ThreadId> NowStarts => Snapshot(_nowStarts);

    /// <summary>What StartNowAsync answers for a queued thread. With None it begins, as the engine would.</summary>
    public SendBlock StartNowResult { get; set; } = SendBlock.None;

    public Task<SendBlock> StartNowAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        ThreadHeader header;
        ComposerState composer;
        lock (_gate)
        {
            _nowStarts.Add(thread);
            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return Task.FromResult(SendBlock.None);
            }

            if (record.Header.State != ThreadState.Queued)
            {
                return Task.FromResult(SendBlock.ThreadBusy);
            }

            if (StartNowResult != SendBlock.None)
            {
                return Task.FromResult(StartNowResult);
            }

            header = record.Header with { State = ThreadState.Working, CanPause = true };
            composer = record.Composer with { Block = SendBlock.ThreadBusy, QueueBlock = SendBlock.None };
        }

        Publish(thread, new HeaderChanged(header), new ComposerChanged(composer));
        TurnStarted?.Invoke(thread);
        return Task.FromResult(SendBlock.None);
    }

    /// <summary>How many times the queue was resumed (feature 0037, AC-18).</summary>
    public int Resumes { get; private set; }

    /// <summary>The queue was resumed, and which threads were paused until then: what the engine tells All threads of.</summary>
    internal event Action<IReadOnlyList<ThreadId>>? QueueResumed;

    /// <summary>As the engine: every paused thread only waits for a slot. A fixture's queue begins none by itself.</summary>
    public Task ResumeQueueAsync(CancellationToken cancellationToken)
    {
        List<(ThreadId Id, ComposerState Composer)> resumed;
        lock (_gate)
        {
            Resumes++;
            resumed =
            [
                .. _threads.Where(thread => thread.Value is { Header.State: ThreadState.Queued, Composer.QueueBlock: SendBlock.PausedSinceReopened })
                    .Select(thread => (thread.Key, thread.Value.Composer with { QueueBlock = SendBlock.None })),
            ];
        }

        foreach ((ThreadId id, ComposerState composer) in resumed)
        {
            Publish(id, new ComposerChanged(composer));
        }

        QueueResumed?.Invoke([.. resumed.Select(thread => thread.Id)]);
        return Task.CompletedTask;
    }

    private readonly List<(ThreadId Thread, long RequestSeq, RoundsAnswer Answer)> _roundsAnswers = [];

    /// <summary>Every answer to a rounds-exhausted thread, in order (feature 0016, section 4).</summary>
    public IReadOnlyList<(ThreadId Thread, long RequestSeq, RoundsAnswer Answer)> RoundsAnswers => Snapshot(_roundsAnswers);

    private readonly List<string?> _roundsNotes = [];

    /// <summary>The note each of <see cref="RoundsAnswers"/> carried; null for none (issue #36).</summary>
    public IReadOnlyList<string?> RoundsNotes => Snapshot(_roundsNotes);

    /// <summary>
    /// What the next message or answer to a workflow's question returns (feature 0016, stream B), then None again: NotSaved
    /// stands for a write the store refused. Nothing changes when it is not None.
    /// </summary>
    public SendBlock NextAnswerBlock { get; set; }

    /// <summary>Records the answer and takes the rounds card away, unless <see cref="NextAnswerBlock"/> refuses it (feature 0016, section 4).</summary>
    public Task<SendBlock> AnswerRoundsAsync(ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, CancellationToken cancellationToken) =>
        AnswerRoundsAsync(thread, requestSeq, answer, note, [], cancellationToken);

    private readonly List<IReadOnlyList<MessageAttachment>> _roundsAttachments = [];

    /// <summary>What each of <see cref="RoundsAnswers"/> had attached (feature 0044); empty for none.</summary>
    public IReadOnlyList<IReadOnlyList<MessageAttachment>> RoundsAttachments => Snapshot(_roundsAttachments);

    public Task<SendBlock> AnswerRoundsAsync(
        ThreadId thread, long requestSeq, RoundsAnswer answer, string? note, IReadOnlyList<MessageAttachment> attachments, CancellationToken cancellationToken)
    {
        Require(attachments);
        Refuses();
        if (attachments.Count > 0 && answer != RoundsAnswer.OneMoreRound)
        {
            throw new ArgumentException("Only One more round takes attachments.", nameof(attachments));
        }

        lock (_gate)
        {
            _roundsAnswers.Add((thread, requestSeq, answer));
            _roundsNotes.Add(note);
            _roundsAttachments.Add(attachments);
            if (TakeAnswerBlock() is SendBlock refused and not SendBlock.None)
            {
                return Task.FromResult(refused);
            }
        }

        Publish(thread, new RoundsCardChanged(null));
        return Task.FromResult(SendBlock.None);
    }

    private readonly List<(ThreadId Thread, long RequestSeq, GateAnswer Answer)> _gateAnswers = [];

    /// <summary>Every answer to a gate, in order (feature 0016, section 5).</summary>
    public IReadOnlyList<(ThreadId Thread, long RequestSeq, GateAnswer Answer)> GateAnswers => Snapshot(_gateAnswers);

    /// <summary>Records the answer and takes the sign-off card away, unless <see cref="NextAnswerBlock"/> refuses it (feature 0016, section 5).</summary>
    public Task<SendBlock> AnswerGateAsync(ThreadId thread, long requestSeq, GateAnswer answer, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _gateAnswers.Add((thread, requestSeq, answer));
            if (TakeAnswerBlock() is SendBlock refused and not SendBlock.None)
            {
                return Task.FromResult(refused);
            }
        }

        Publish(thread, new GateCardChanged(null));
        return Task.FromResult(SendBlock.None);
    }

    private SendBlock TakeAnswerBlock()
    {
        SendBlock block = NextAnswerBlock;
        NextAnswerBlock = SendBlock.None;
        return block;
    }

    private readonly List<AnswerCall> _answers = [];

    /// <summary>Every answer to an approval card, in order, whether or not it was pending.</summary>
    public IReadOnlyList<AnswerCall> Answers => Snapshot(_answers);

    /// <summary>
    /// Answers the card shown, as the engine would (feature 0003, sections 6.1 and 6.4): its row runs, or is Denied with
    /// "Denied by you" or the note's first line; the card moves to the next waiting request, and when none is left the
    /// thread is working again.
    /// </summary>
    private readonly List<(ThreadId Thread, ThreadAllowance Allowance)> _withdrawn = [];

    /// <summary>Every thread allowance withdrawn, in order (feature 0031, AC-6).</summary>
    public IReadOnlyList<(ThreadId Thread, ThreadAllowance Allowance)> Withdrawn => Snapshot(_withdrawn);

    /// <summary>Records the withdrawal; true. The fake keeps no allowances of its own: a test sets them through the composer.</summary>
    public Task<bool> WithdrawAllowanceAsync(ThreadId thread, ThreadAllowance allowance, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _withdrawn.Add((thread, allowance));
        }

        return Task.FromResult(true);
    }

    private readonly List<(ThreadId Thread, CheckerChoice? Choice)> _checkerSwitches = [];

    /// <summary>Every turn of the checker's switch, in order; null for off (feature 0046).</summary>
    public IReadOnlyList<(ThreadId Thread, CheckerChoice? Choice)> CheckerSwitches => Snapshot(_checkerSwitches);

    /// <summary>What the switch answers. It changes no state by itself: the test pushes that.</summary>
    public CheckerSwitchResult CheckerSwitchAnswer { get; set; } = CheckerSwitchResult.Done;

    private readonly List<CheckerSwitchResult> _checkerSwitchResults = [];

    /// <summary>What was answered to each, in the order of the answers.</summary>
    public IReadOnlyList<CheckerSwitchResult> CheckerSwitchResults => Snapshot(_checkerSwitchResults);

    /// <summary>What a turn of the switch waits for, as a slow save does; null for none.</summary>
    public Func<CheckerChoice?, Task>? HoldCheckerSwitch { get; set; }

    public async Task<CheckerSwitchResult> SetCheckerAsync(ThreadId thread, CheckerChoice? choice, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _checkerSwitches.Add((thread, choice));
        }

        if (HoldCheckerSwitch?.Invoke(choice) is { } held)
        {
            await held.ConfigureAwait(false);
        }

        if (choice is not null && cancellationToken.IsCancellationRequested)
        {
            return Answered(CheckerSwitchResult.TurnedOff);
        }

        return Answered(CheckerSwitchAnswer);

        CheckerSwitchResult Answered(CheckerSwitchResult result)
        {
            lock (_gate)
            {
                _checkerSwitchResults.Add(result);
            }

            return result;
        }
    }

    private readonly List<(ThreadId Thread, ConnectionAllowance Allowance)> _withdrawnTools = [];

    /// <summary>Every connection's tool taken back, in order (feature 0039, AC-8).</summary>
    public IReadOnlyList<(ThreadId Thread, ConnectionAllowance Allowance)> WithdrawnTools => Snapshot(_withdrawnTools);

    /// <summary>As <see cref="WithdrawAllowanceAsync"/>.</summary>
    public Task<bool> WithdrawConnectionAllowanceAsync(ThreadId thread, ConnectionAllowance allowance, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _withdrawnTools.Add((thread, allowance));
        }

        return Task.FromResult(true);
    }

    public Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken)
    {
        List<ThreadDelta> deltas = [];
        lock (_gate)
        {
            _answers.Add(new AnswerCall(thread, requestSeq, answer, note));
            if (!_threads.TryGetValue(thread, out Record? record) || record.Approval?.RequestSeq != requestSeq)
            {
                return Task.FromResult(AnswerResult.NotPending);
            }

            long callSeq = record.Approval.CallSeq;
            record.Waiting.RemoveAll(card => card.RequestSeq == requestSeq);
            if (record.Items.FindLast(item => item.Seq == callSeq) is ToolCallItem row)
            {
                deltas.Add(new ItemReplaced(answer == ApprovalAnswer.Deny
                    ? row with { Status = ToolCallStatus.Denied, Tail = DeniedTail(note) }
                    : row with { Status = ToolCallStatus.Running, Tail = null }));
            }

            ApprovalCard? next = record.Waiting.Count == 0 ? null : record.Waiting[0] with { MoreWaiting = record.Waiting.Count - 1 };
            deltas.Add(new ApprovalChanged(next));
            if (next is null)
            {
                deltas.Add(new HeaderChanged(record.Header with { State = ThreadState.Working, Reason = ThreadStateReason.None, CanPause = true }));
                deltas.Add(new ComposerChanged(record.Composer with { Block = SendBlock.ThreadBusy }));
            }
        }

        Publish(thread, [.. deltas]);
        return Task.FromResult(AnswerResult.Accepted);
    }

    private static string DeniedTail(string? note) =>
        string.IsNullOrWhiteSpace(note) ? "Denied by you" : "Denied: " + note.Split('\n', 2)[0].Trim();

    public Task StopAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        ThreadHeader header;
        ComposerState composer;
        lock (_gate)
        {
            _stops.Add(thread);
            if (!_threads.TryGetValue(thread, out Record? record) || record.Header.State != ThreadState.Failed)
            {
                return Task.CompletedTask;
            }

            header = record.Header with { State = ThreadState.Stopped, Reason = ThreadStateReason.None, CanPause = false };
            composer = record.Composer with { Block = SendBlock.None };
        }

        Publish(thread, new FailureChanged(null), new HeaderChanged(header), new ComposerChanged(composer));
        return Task.CompletedTask;
    }

    /// <summary>What the next deletion says it left, once.</summary>
    public DeletionResult NextDeletion { get; set; } = DeletionResult.Done;

    public Task<DeletionResult> DeleteAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _deletes.Add(thread);
        }

        Publish(thread, new ThreadRemoved());
        DeletionResult left = NextDeletion;
        NextDeletion = DeletionResult.Done;
        return Task.FromResult(left);
    }

    public Task<DeletionPrompt> DescribeDeletionAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_deletionPrompts.TryGetValue(thread, out DeletionPrompt? prompt)
                ? prompt
                : new DeletionPrompt(HasWorktree: false, Branch: null, UncommittedChanges: 0, CommitsAhead: 0, RepositoryReachable: true, BaseBranch: null));
        }
    }

    public Task<DeletionResult> DeleteAsync(ThreadId thread, WorkspaceRemoval removal, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _removals.Add((thread, removal));
        }

        return DeleteAsync(thread, cancellationToken);
    }

    public IAsyncEnumerable<ThreadDeltaBatch> ObserveAsync(ThreadId thread, int newestItems, CancellationToken cancellationToken)
    {
        Record? record;
        lock (_gate)
        {
            _threads.TryGetValue(thread, out record);
        }

        return record is null
            ? Once(new ThreadDeltaBatch([new ThreadRemoved()]))
            : record.Deltas.ReadAsync(() => new ThreadDeltaBatch([new ThreadReset(record.Snapshot(newestItems))]), cancellationToken);
    }

    /// <summary>What <see cref="ReadToolOutputAsync"/> answers, by call seq (feature 0022, AC-3); a seq not here answers null.</summary>
    public Dictionary<long, ToolOutput> ToolOutputs { get; } = [];

    /// <summary>When set, <see cref="ReadToolOutputAsync"/> waits for it before it answers, so a test can see the row while it reads.</summary>
    public TaskCompletionSource? HoldToolOutput { get; set; }

    /// <summary>The call seqs whose output was read, in order.</summary>
    public List<long> ToolOutputReads { get; } = [];

    public async Task<ToolOutput?> ReadToolOutputAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken)
    {
        TaskCompletionSource? hold;
        lock (_gate)
        {
            ToolOutputReads.Add(callSeq);
            hold = HoldToolOutput;
        }

        if (hold is not null)
        {
            await hold.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            return ToolOutputs.GetValueOrDefault(callSeq);
        }
    }

    /// <summary>The texts <see cref="ReadAttachmentAsync"/> reads: those sent here, and any a test adds. One not here, or null, can't be read.</summary>
    public Dictionary<(ThreadId Thread, long MessageSeq, int Index), string?> AttachmentTexts { get; } = [];

    public Task<IReadOnlyList<string>?> ReadAttachmentAsync(ThreadId thread, long messageSeq, int index, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<string>?>(AttachmentTexts.GetValueOrDefault((thread, messageSeq, index))?.Split('\n'));
        }
    }

    /// <summary>What <see cref="ReadAnswersAsync"/> reads, by thread; none for one that isn't here.</summary>
    public Dictionary<ThreadId, IReadOnlyList<AnsweredRequest>> Answered { get; } = [];

    public Task<IReadOnlyList<AnsweredRequest>> ReadAnswersAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(Answered.GetValueOrDefault(thread) ?? []);
        }
    }

    /// <summary>As the contract: the caller asks <see cref="MessageAttachments.Check"/> first.</summary>
    private static void Require(IReadOnlyList<MessageAttachment> attachments)
    {
        if (MessageAttachments.Check(attachments) != AttachmentRefusal.None)
        {
            throw new ArgumentException("More attachments than a message takes.", nameof(attachments));
        }
    }

    private static IReadOnlyList<SentAttachment> SentOf(IReadOnlyList<MessageAttachment> attachments) =>
        [.. attachments.Select(attachment => new SentAttachment(attachment.Command, attachment.LineCount) { Source = attachment.Source })];

    private void KeepAttachments(ThreadId thread, long seq, IReadOnlyList<MessageAttachment> attachments)
    {
        for (int index = 0; index < attachments.Count; index++)
        {
            AttachmentTexts[(thread, seq, index)] = attachments[index].Text;
        }
    }

    /// <summary>The app is closing: a page of older rows is cancelled, as the engine's store does to every read then.</summary>
    public bool IsClosing { get; set; }

    /// <summary>Done before a page of older rows is read, given the row it ends before: a test holds the read here, or has it fail.</summary>
    public Func<long, Task>? ReadingOlder { get; set; }

    public async Task<ThreadPage> ReadOlderAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken)
    {
        if (ReadingOlder is { } reading)
        {
            await reading(beforeSeq).ConfigureAwait(false);
        }

        return await OlderPageAsync(thread, beforeSeq, count).ConfigureAwait(false);
    }

    private Task<ThreadPage> OlderPageAsync(ThreadId thread, long beforeSeq, int count)
    {
        lock (_gate)
        {
            if (IsClosing)
            {
                return Task.FromCanceled<ThreadPage>(new CancellationToken(canceled: true));
            }

            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return Task.FromResult(new ThreadPage([], false));
            }

            ThreadItem[] older = [.. record.Items.Where(item => item.Seq < beforeSeq)];
            return Task.FromResult(new ThreadPage([.. older.TakeLast(count)], older.Length > count));
        }
    }

    public IAsyncEnumerable<EventLogBatch> ObserveEventLogAsync(ThreadId thread, int newestRows, CancellationToken cancellationToken)
    {
        Record? record;
        lock (_gate)
        {
            _threads.TryGetValue(thread, out record);
        }

        return record is null
            ? Once(new EventLogBatch(true, [], false))
            : record.EventFeed.ReadAsync(
                () => new EventLogBatch(true, [.. record.Events.TakeLast(newestRows)], record.Events.Count > newestRows),
                cancellationToken);
    }

    public Task<EventLogPage> ReadOlderEventsAsync(ThreadId thread, long beforeSeq, int count, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (IsClosing)
            {
                return Task.FromCanceled<EventLogPage>(new CancellationToken(canceled: true));
            }

            if (!_threads.TryGetValue(thread, out Record? record))
            {
                return Task.FromResult(new EventLogPage([], false));
            }

            EventLogRow[] older = [.. record.Events.Where(row => row.Seq < beforeSeq)];
            return Task.FromResult(new EventLogPage([.. older.TakeLast(count)], older.Length > count));
        }
    }

    // What the engine stores as a thread starts: sizes and names, never the text.
    private static List<EventLogRow> StartEvents(int characters) =>
    [
        new EventLogRow(1, DateTimeOffset.UnixEpoch, "message", null, [new EventLogField("role", "user"), new EventLogField("chars", characters.ToString(System.Globalization.CultureInfo.InvariantCulture))]),
        new EventLogRow(2, DateTimeOffset.UnixEpoch, "state_changed", null, [new EventLogField("from", "draft"), new EventLogField("to", "working")]),
        new EventLogRow(3, DateTimeOffset.UnixEpoch, "step_started", "s1", [new EventLogField("step", "1")]),
    ];

    /// <summary>The first line of the first message, cut at 60 characters (feature brief 0001, A-9).</summary>
    public static string TitleOf(string text)
    {
        string line = text.Split('\n', 2)[0].Trim();
        return line.Length <= TitleLength ? line : line[..TitleLength];
    }

#pragma warning disable CS1998 // An iterator with no await is what a stream of one value is.
    private static async IAsyncEnumerable<T> Once<T>(T value)
#pragma warning restore CS1998
    {
        yield return value;
    }

    private T[] Snapshot<T>(List<T> list)
    {
        lock (_gate)
        {
            return [.. list];
        }
    }

    /// <summary>One thread as the engine would hold it.</summary>
    private sealed class Record(Lock gate, ThreadHeader header, List<ThreadItem> items, ComposerState composer, List<EventLogRow> events)
    {
        public ThreadHeader Header { get; private set; } = header;

        public List<ThreadItem> Items { get; } = items;

        public ComposerState Composer { get; private set; } = composer;

        public List<EventLogRow> Events { get; } = events;

        public FailureCard? Failure { get; set; }

        /// <summary>The card shown, which <see cref="ApprovalChanged"/> sets.</summary>
        public ApprovalCard? Approval { get; set; }

        /// <summary>The rounds card shown (feature 0016, section 4).</summary>
        public RoundsCard? Rounds { get; set; }

        /// <summary>The sign-off card shown (feature 0016, section 5).</summary>
        public GateCard? Gate { get; set; }

        /// <summary>Every request still waiting, oldest first; the head is the card shown.</summary>
        public List<ApprovalCard> Waiting { get; } = [];

        /// <summary>Set by a <see cref="ChangesRecordingChanged"/> (feature 0005).</summary>
        public bool ChangesNotRecorded { get; private set; }

        public Feed<ThreadDeltaBatch> Deltas { get; } = new(gate);

        public Feed<EventLogBatch> EventFeed { get; } = new(gate);

        public long NextSeq() => (Items.Count == 0 ? 0 : Items[^1].Seq) + 1;

        public ThreadSnapshot Snapshot(int newestItems)
        {
            ThreadItem[] newest = [.. Items.TakeLast(newestItems)];
            return new ThreadSnapshot(Header, newest, newest.Length == 0 ? 0 : newest[0].Seq, Items.Count > newest.Length, Composer, Failure, Approval, ChangesNotRecorded, Rounds, Gate);
        }

        public void Apply(ThreadDelta delta)
        {
            switch (delta)
            {
                case ThreadReset reset:
                    Header = reset.Snapshot.Header;
                    Composer = reset.Snapshot.Composer;
                    Items.Clear();
                    Items.AddRange(reset.Snapshot.Items);
                    Failure = reset.Snapshot.Failure;
                    Approval = reset.Snapshot.Approval;
                    ChangesNotRecorded = reset.Snapshot.ChangesNotRecorded;
                    Rounds = reset.Snapshot.Rounds;
                    Gate = reset.Snapshot.Gate;
                    break;
                case RoundsCardChanged changed:
                    Rounds = changed.Card;
                    break;
                case GateCardChanged changed:
                    Gate = changed.Card;
                    break;
                case ChangesRecordingChanged changed:
                    ChangesNotRecorded = changed.NotRecorded;
                    break;
                case FailureChanged changed:
                    Failure = changed.Card;
                    break;
                case ApprovalChanged changed:
                    Approval = changed.Card;
                    break;
                case HeaderChanged changed:
                    Header = changed.Header;
                    break;
                case ComposerChanged changed:
                    Composer = changed.Composer;
                    break;
                case ItemsAppended appended:
                    Items.AddRange(appended.Items);
                    break;
                case ItemReplaced replaced:
                    Replace(replaced.Item.Seq, _ => replaced.Item);
                    break;
                case BlockOpened opened:
                    ReplaceAgent(opened.Seq, item => item with { Blocks = [.. item.Blocks, new TextBlock(opened.Kind, [new TextSpan(string.Empty)], IsClosed: false)] });
                    break;
                case TailTextAppended tail:
                    ReplaceBlock(tail.Seq, tail.BlockIndex, block => block with { Spans = [new TextSpan(block.Spans[0].Text + tail.Text)] });
                    break;
                case BlockClosed closed:
                    ReplaceBlock(closed.Seq, closed.BlockIndex, _ => closed.Block);
                    break;
                case MessageClosed closed:
                    ReplaceAgent(closed.Seq, item => item with { IsStreaming = false, WasInterrupted = closed.WasInterrupted });
                    break;
                default:
                    break;
            }
        }

        private void ReplaceBlock(long seq, int blockIndex, Func<TextBlock, TextBlock> change) =>
            ReplaceAgent(seq, item => blockIndex < item.Blocks.Count
                ? item with { Blocks = [.. item.Blocks.Select((block, index) => index == blockIndex ? change(block) : block)] }
                : item);

        private void ReplaceAgent(long seq, Func<AgentMessageItem, AgentMessageItem> change) =>
            Replace(seq, item => item is AgentMessageItem agent ? change(agent) : item);

        private void Replace(long seq, Func<ThreadItem, ThreadItem> change)
        {
            int index = Items.FindLastIndex(item => item.Seq == seq);
            if (index >= 0)
            {
                Items[index] = change(Items[index]);
            }
        }
    }
}
