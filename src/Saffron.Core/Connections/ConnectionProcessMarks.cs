using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>
/// A server's row in <c>live_process</c>. It belongs to no thread, so its thread id is empty: no thread's deletion takes it, and the
/// start-up sweep reads every row whatever its thread. No id or name of the connection is in it.
/// </summary>
internal sealed class ConnectionProcessMarks(IThreadStore store, TimeProvider time) : IConnectionProcessMarks
{
    private const string NoThread = "";

    public ValueTask NoteAsync(ProcessMark mark, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mark);
        LiveProcessRecord record = new(mark.Run.Value, NoThread, mark.Pid, mark.SessionId, mark.StartTicks, mark.BootId, time.GetUtcNow());
        return store.WriteAsync(new WriteCommand([new NoteLiveProcess(record)], Flush: true), cancellationToken);
    }

    public ValueTask ForgetAsync(RunId run) => store.WriteAsync(new WriteCommand([new ForgetLiveProcess(run.Value)], Flush: true), CancellationToken.None);
}
