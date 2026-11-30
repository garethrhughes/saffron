using Saffron.Contracts.Threads;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;

namespace Saffron.Core.Threads;

/// <summary>
/// Slice 2b's members of the thread service and the turn host (feature 0003, sections 4 to 7), frozen at step 0 and
/// built by stream B. Until then nothing asks: the spawn contract is still 2a's, which offers no prompt tool, so no
/// adapter calls these. Each fails closed if one did.
/// </summary>
internal sealed partial class ThreadEngine
{
    private const string NotBuilt = "Slice 2b's permission path is not built yet (feature 0003, stream B).";

    /// <summary>Nothing waits for the user until stream B builds the approval path, so there is never a request to answer.</summary>
    public Task<AnswerResult> AnswerAsync(ThreadId thread, long requestSeq, ApprovalAnswer answer, string? note, CancellationToken cancellationToken) =>
        Task.FromResult(AnswerResult.NotPending);

    /// <summary>Denies every call until the permission engine is built: nothing runs on a decision that was not made.</summary>
    public ValueTask<PermissionDecision> RequestPermissionAsync(PermissionRequest request, CancellationToken cancellationToken) =>
        ValueTask.FromResult<PermissionDecision>(new PermissionDenied("This tool is not available in this thread."));

    public BridgeRun OpenBridge(RunId run, IBridgeHandler handler) => throw new NotSupportedException(NotBuilt);

    public ValueTask NoteProcessAsync(ProcessMark mark, CancellationToken cancellationToken) => throw new NotSupportedException(NotBuilt);

    public ValueTask ForgetProcessAsync(RunId run, CancellationToken cancellationToken) => throw new NotSupportedException(NotBuilt);
}
