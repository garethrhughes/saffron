using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Workflows;

namespace Saffron.Core.Threads;

/// <summary>
/// Feature 0018, sections 1 and 4: a workflow thread's Stages, read from its events and its copy and never stored, and the
/// file view's read of a path a step returned. Neither writes anything. Logged: whether a file was shown, and a refusal's kind;
/// never a path, a field value or a file's text (AC-12).
/// </summary>
internal sealed partial class ThreadEngine : IThreadStages, IThreadFiles
{
    /// <summary>The most events read in one page while Stages or a row is built.</summary>
    private const int StagesEventPage = 500;

    public IAsyncEnumerable<StagesView> ObserveStagesAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return ObserveStagesCoreAsync(catalog.Find(thread), cancellationToken);
    }

    public async Task<StageDetail?> ReadStageDetailAsync(ThreadId thread, string key, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(key);
        if (catalog.Find(thread) is not ThreadEntry entry || DefinitionOf(entry) is not WorkflowDefinition definition)
        {
            return null;
        }

        await store.FlushAsync(cancellationToken).ConfigureAwait(false);
        List<StoredEvent> events = await ReadAllEventsAsync(entry.Id, [], long.MaxValue, cancellationToken).ConfigureAwait(false);
        return StageDetails.Build(events, definition, key);
    }

    public async Task<FileViewResult> ReadForViewAsync(ThreadId thread, string path, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(path);
        if (catalog.Find(thread) is not ThreadEntry entry)
        {
            FileViewRefusedLog(logger, FileViewRefusal.Missing);
            return new FileViewRefused(FileViewRefusal.Missing);
        }

        List<string> roots = [entry.Workspace?.WorkingDirectory ?? paths.ScratchDirectory(entry.Id)];
        if (entry.ProjectId is not null && projects.Find(entry.ProjectId) is ProjectRecord project)
        {
            roots.Add(Path.Combine(project.Path, AppIdentity.ProjectFolderName, ReportsFolder));
        }

        FileViewResult result = await ThreadFileView.ReadAsync(path, roots, projects.RegularFileCheck, cancellationToken).ConfigureAwait(false);
        if (result is FileViewRefused refused)
        {
            FileViewRefusedLog(logger, refused.Reason);
        }
        else
        {
            FileViewShown(logger);
        }

        return result;
    }

    /// <summary>The project's reports folder, which the file view also opens (AC-7).</summary>
    private const string ReportsFolder = "reports";

    private static WorkflowDefinition? DefinitionOf(ThreadEntry entry)
    {
        lock (entry.Gate)
        {
            return entry.Workflow?.Definition;
        }
    }

    /// <summary>
    /// As the event log is observed: the view from the store up to the newest seq when it subscribed, then again from each
    /// batch of events numbered since, so nothing is missed or taken twice.
    /// </summary>
    private async IAsyncEnumerable<StagesView> ObserveStagesCoreAsync(ThreadEntry? entry, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        WorkflowDefinition? definition = entry is null ? null : DefinitionOf(entry);
        if (entry is null || definition is null)
        {
            yield return StagesView.None;
            yield break;
        }

        long watermark;
        Channel<StoredEvent> channel;
        lock (entry.Gate)
        {
            watermark = entry.LastEventSeq;
            channel = entry.StageEvents.Add();
            if (entry.Deleted)
            {
                channel.Writer.TryComplete();
            }
        }

        try
        {
            await store.FlushAsync(cancellationToken).ConfigureAwait(false);
            StagesFold fold = new(definition);
            foreach (StoredEvent stored in await ReadAllEventsAsync(entry.Id, StagesProjection.Kinds, watermark, cancellationToken).ConfigureAwait(false))
            {
                fold.Apply(stored);
            }

            yield return fold.View();
            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out StoredEvent? stored))
                {
                    fold.Apply(stored);
                }

                yield return fold.View();
            }
        }
        finally
        {
            entry.StageEvents.Remove(channel);
        }
    }

    /// <summary>The thread's events of <paramref name="kinds"/> (none: every kind) up to <paramref name="through"/>, in seq order.</summary>
    private async Task<List<StoredEvent>> ReadAllEventsAsync(string threadId, IReadOnlyList<string> kinds, long through, CancellationToken cancellationToken)
    {
        List<StoredEvent> events = [];
        long after = 0;
        while (true)
        {
            IReadOnlyList<StoredEvent> page = await store.ReadEventsAfterAsync(threadId, after, StagesEventPage, kinds, cancellationToken).ConfigureAwait(false);
            events.AddRange(page.Where(stored => stored.Seq <= through));
            if (page.Count < StagesEventPage || page[^1].Seq >= through)
            {
                return events;
            }

            after = page[^1].Seq;
        }
    }

    [LoggerMessage(EventId = 1126, Level = LogLevel.Information, Message = "File view: a file a step named was shown")]
    private static partial void FileViewShown(ILogger logger);

    [LoggerMessage(EventId = 1127, Level = LogLevel.Information, Message = "File view: refused, {Reason}")]
    private static partial void FileViewRefusedLog(ILogger logger, FileViewRefusal reason);
}
