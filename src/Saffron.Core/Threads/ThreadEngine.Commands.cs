using Microsoft.Extensions.Logging;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>
/// Saffron's command tool (feature 0006, section 3.3; proposal 0002, section 2; ADR 0038). The agent's runtime calls the
/// bridge's <c>run</c>; the adapter hands the call here. It is decided exactly as any call is (the fixed rules, the git
/// guard, the thread's rules, the user), with one more fixed rule before the thread's: no command where Saffron's sandbox
/// cannot run. An allowed command runs in the sandbox, in the thread's folder, starting where the last one ended. Nothing
/// of the command, its folder or its output is logged.
/// </summary>
internal sealed partial class ThreadEngine
{
    private async ValueTask<CommandReply> RunCommandAsync(
        ThreadEntry entry, ActiveTurn turn, IReadOnlyList<string> granted, string stepExecutionId, PermissionRequest request, double? timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        SandboxPolicy? policy = turn.CommandPolicy;
        string? unavailable = policy is null
            ? SandboxReasons.StartFailed
            : await commands.CheckAsync(policy, paths.DatabaseFile).WaitAsync(cancellationToken).ConfigureAwait(false);
        string? refusal = unavailable is null ? null : SandboxMessages.For(unavailable);
        PermissionDecision decision = await DecideAsync(entry, turn, granted, stepExecutionId, request, cancellationToken, refusal).ConfigureAwait(false);
        if (decision is PermissionDenied denied)
        {
            return new CommandReply(denied.Message, IsError: true, Allowed: false);
        }

        string start;
        lock (entry.Gate)
        {
            start = entry.CommandDirectory ?? policy!.WorkingDirectory;
        }

        using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Token);
        CommandResult result = await commands.RunAsync(policy!, request.Command!, start, CommandRunner.TimeoutFrom(timeout), live: null, either.Token).ConfigureAwait(false);
        if (result.SandboxFailure is string reason)
        {
            CommandSandboxFailed(logger, reason);
            return new CommandReply(SandboxMessages.For(reason), IsError: true, Allowed: true);
        }

        lock (entry.Gate)
        {
            // Only a folder inside the working folder carries over: anywhere else the next command starts afresh.
            entry.CommandDirectory = result.Directory is string ended && FolderPaths.IsInside(ended, policy!.WorkingDirectory) ? ended : null;
            entry.CommandResults[request.CallId] = result;
        }

        return new CommandReply(result.ForModel, result.IsError, Allowed: true);
    }

    /// <summary>
    /// The sandbox policy of a turn's commands: the thread's folder, its git folders read-only, the home and data folders
    /// hidden. In a project the work tree's own <c>.git</c> is read-only too: a worktree's is the link file that names its
    /// git dir, which a command could otherwise rewrite for the user's own git to follow (feature 0006, live test).
    /// </summary>
    private SandboxPolicy CommandPolicyFor(string workingDirectory, FolderKind kind, IReadOnlyList<string> writeProtected, string? gitDirectory, string? gitWorkTree)
    {
        List<string> readOnly = [.. writeProtected];
        if (kind != FolderKind.Scratchpad && gitWorkTree is not null)
        {
            readOnly.Add(Path.Combine(gitWorkTree, ".git"));
        }

        return Commands.CommandPolicy.For(workingDirectory, readOnly, homeDirectory ?? paths.DataDirectory, paths.DataDirectory, gitDirectory, gitWorkTree);
    }

    [LoggerMessage(EventId = 1094, Level = LogLevel.Warning, Message = "Command sandbox failed to start a command: {Reason}")]
    private static partial void CommandSandboxFailed(ILogger logger, string reason);
}
