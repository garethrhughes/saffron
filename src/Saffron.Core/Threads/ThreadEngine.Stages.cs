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

    public IAsyncEnumerable<StageDetail?> ObserveStageDetailAsync(ThreadId thread, string key, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        ArgumentNullException.ThrowIfNull(key);
        return ObserveStageDetailCoreAsync(catalog.Find(thread), key, cancellationToken);
    }

    /// <summary>
    /// The file view's read (AC-7). Every file look runs on the thread pool, never on the caller's thread, so a slow disk does
    /// not hold the UI.
    /// </summary>
    /// <summary>Stream B of slice 5a builds it (ADR 0063, point 10): it will write through <see cref="ReportFile.WriteAsync"/>'s folder policy.</summary>
    public Task<ReportSaveResult> SaveReportToProjectAsync(ThreadId thread, string report, string folder, CancellationToken cancellationToken)
    {
        lifecycle.EnsureReady();
        return Task.FromResult<ReportSaveResult>(new ReportNotSaved(ReportSaveRefusal.NotBuilt));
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

        // The thread's own reports, in Saffron's store (ADR 0063, point 10): the reports root is Saffron's and its links trusted;
        // the thread's folder below it is not.
        List<FileViewRoot> roots =
        [
            new(entry.Workspace?.WorkingDirectory ?? paths.ScratchDirectory(entry.Id)),
            new(paths.ReportRoot, Path.GetFileName(paths.ReportDirectory(entry.Id))),
        ];

        // Off the caller's thread before any file is touched: the UI awaits this (review of stream A, Minor 6).
        Func<string, string, Diagnostics.FileOpening>? openRegular = projects.RegularFileOpener;
        FileViewResult result = await Task.Run(() => ThreadFileView.ReadAsync(path, roots, openRegular, cancellationToken), cancellationToken).ConfigureAwait(false);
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

    /// <summary>
    /// A report's event names only its file (infosec re-review of stream A, L-3); the view, for the file view alone, is given its
    /// path in the thread's reports folder. A path from an older event is kept as it was.
    /// </summary>
    private StagesView WithReportPath(ThreadEntry entry, StagesView view) =>
        view.ReportPath is { } name && Path.GetFileName(name) == name
            ? view with { ReportPath = Path.Combine(paths.ReportDirectory(entry.Id), name) }
            : view;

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

            yield return WithReportPath(entry, fold.View());
            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bool changed = false;
                while (channel.Reader.TryRead(out StoredEvent? stored))
                {
                    if (StagesProjection.Kinds.Contains(stored.Kind))
                    {
                        fold.Apply(stored);
                        changed = true;
                    }
                }

                if (changed)
                {
                    yield return WithReportPath(entry, fold.View());
                }
            }
        }
        finally
        {
            entry.StageEvents.Remove(channel);
        }
    }

    /// <summary>
    /// As Stages is observed: the row from the store up to the newest seq when it subscribed, then again after each batch of
    /// events numbered since that is the row's own (its step executions') or one Stages reads, so nothing is missed or taken
    /// twice. The events are kept in memory while the row is open; each value is built from them, never read again.
    /// </summary>
    private async IAsyncEnumerable<StageDetail?> ObserveStageDetailCoreAsync(ThreadEntry? entry, string key, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        WorkflowDefinition? definition = entry is null ? null : DefinitionOf(entry);
        if (entry is null || definition is null)
        {
            yield return null;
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
            List<StoredEvent> events = await ReadAllEventsAsync(entry.Id, [], watermark, cancellationToken).ConfigureAwait(false);
            StageDetail? detail = StageDetails.Build(events, definition, key, out IReadOnlySet<string> ids);
            yield return detail;
            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bool touched = false;
                while (channel.Reader.TryRead(out StoredEvent? stored))
                {
                    events.Add(stored);
                    touched |= StagesProjection.Kinds.Contains(stored.Kind) || (stored.StepExecutionId is string id && ids.Contains(id));
                }

                if (touched)
                {
                    detail = StageDetails.Build(events, definition, key, out ids);
                    yield return detail;
                }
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
