using Microsoft.Extensions.Logging;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>
/// An agent's check of one of Saffron's own files (feature 0038, ADR 0082): decided as a read in the working folder is, one at a time
/// in a thread, at most <see cref="LongestCheck"/>, ended by Stop. It writes nothing but the call's own events.
/// </summary>
internal sealed partial class ThreadEngine
{
    /// <summary>AC-11: past it the agent is told that Saffron could not check.</summary>
    internal static readonly TimeSpan LongestCheck = TimeSpan.FromSeconds(10);

    private async ValueTask<CommandReply> CheckFileAsync(
        ThreadEntry entry, ActiveTurn turn, IReadOnlyList<string> granted, string stepExecutionId, PermissionRequest request, string path, CancellationToken cancellationToken)
    {
        if (await DecideAsync(entry, turn, granted, stepExecutionId, request, cancellationToken).ConfigureAwait(false) is PermissionDenied denied)
        {
            return new CommandReply(denied.Message, IsError: true, Allowed: false);
        }

        long started = time.GetTimestamp();
        SaffronFileAnswer answer = await AnswerAsync(entry, turn, path, cancellationToken).ConfigureAwait(false);
        long took = (long)time.GetElapsedTime(started).TotalMilliseconds;
        FileChecked(logger, answer.Kind, answer.Code, took);
        FileCheckResult result = answer.Code switch
        {
            SaffronFileCode.Loads => FileCheckResult.Loads,
            SaffronFileCode.DoesNotLoad => FileCheckResult.DoesNotLoad,
            _ => FileCheckResult.None,
        };
        lock (entry.Gate)
        {
            if (result != FileCheckResult.None && entry.OpenCalls.ContainsKey(request.CallId))
            {
                entry.FileChecks[request.CallId] = result;
            }
        }

        return new CommandReply(answer.Text, IsError: result == FileCheckResult.None, Allowed: true);
    }

    private async Task<SaffronFileAnswer> AnswerAsync(ThreadEntry entry, ActiveTurn turn, string path, CancellationToken cancellationToken)
    {
        if (turn.WorkingFolder is not (string folder, FolderKind kind))
        {
            return new SaffronFileAnswer(SaffronFileKind.None, SaffronFileCode.Failed, SaffronFileCheck.Failed);
        }

        lock (entry.Gate)
        {
            if (entry.CheckingFile)
            {
                return new SaffronFileAnswer(SaffronFileKind.None, SaffronFileCode.Busy, SaffronFileCheck.Busy);
            }

            entry.CheckingFile = true;
        }

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Token);
        CancellationToken stopped = stop.Token;

        // On a task of its own, which gives the thread's turn at checking back only when it has really ended: a read that hangs is
        // not waited for past the limit, and no second one is started beside it.
        Task<SaffronFileAnswer> check = Task.Run(
            async () =>
            {
                try
                {
                    return await CheckInAsync(entry.ProjectId, folder, kind, path, stopped).ConfigureAwait(false);
                }
                finally
                {
                    lock (entry.Gate)
                    {
                        entry.CheckingFile = false;
                    }
                }
            },
            CancellationToken.None);
        try
        {
            return await check.WaitAsync(LongestCheck, time, stopped).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            return new SaffronFileAnswer(SaffronFileKind.None, SaffronFileCode.TimedOut, SaffronFileCheck.TimedOut);
        }
        catch (OperationCanceledException) when (stopped.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Whatever a loader did not expect: the agent is told only that there is no answer, and the log its type.
        catch (Exception failure)
#pragma warning restore CA1031
        {
            FileCheckFailed(logger, failure.GetType().Name);
            return new SaffronFileAnswer(SaffronFileKind.None, SaffronFileCode.Failed, SaffronFileCheck.Failed);
        }
    }

    private async Task<SaffronFileAnswer> CheckInAsync(string? projectId, string folder, FolderKind kind, string path, CancellationToken cancellationToken)
    {
        // The roots a thread started from this folder has: its own .saffron, which in a worktree is not the project folder's.
        DefinitionRoot own = new(DefinitionRootKind.Project, Path.Combine(folder, AppIdentity.ProjectFolderName))
        {
            StoredCommands = projectId is null ? null : await projects.ReadCommandsAsync(projectId, cancellationToken).ConfigureAwait(false),
        };
        return await new SaffronFileCheck(Definitions, projects.RegularFileCheck, NotStartedForAnyTask)
            .CheckAsync(folder, [own, .. OutsideRoots()], path, scratchpad: kind == FolderKind.Scratchpad, cancellationToken).ConfigureAwait(false);
    }

    // AC-12: which kind of file, how it ended and how long it took. Never the path, a name or the problem.
    [LoggerMessage(EventId = 1305, Level = LogLevel.Information, Message = "Saffron file checked: {Kind}, {Code}, {Milliseconds} ms")]
    private static partial void FileChecked(ILogger logger, SaffronFileKind kind, SaffronFileCode code, long milliseconds);

    [LoggerMessage(EventId = 1306, Level = LogLevel.Warning, Message = "Saffron file check failed: {ExceptionType}")]
    private static partial void FileCheckFailed(ILogger logger, string exceptionType);
}
