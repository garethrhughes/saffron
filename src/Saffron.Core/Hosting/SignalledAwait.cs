using System.Runtime.CompilerServices;

namespace Saffron.Core.Hosting;

/// <summary>
/// Awaits <paramref name="task"/> and, only when the await really suspends (the task is not yet complete and the caller
/// awaits it), calls <paramref name="awaited"/> first (feature 0014). A caller that drops the task instead of awaiting it
/// never calls it, so a test told "the engine waits here" is told the truth. Continues without the captured context, as
/// <c>ConfigureAwait(false)</c> does.
/// </summary>
internal readonly struct SignalledAwait(Task task, Action? awaited) : ICriticalNotifyCompletion
{
    public SignalledAwait GetAwaiter() => this;

    public bool IsCompleted => task.IsCompleted;

    // Called by the compiler only once the task is complete: it rethrows the task's exception, it never blocks.
    public void GetResult() => task.ConfigureAwait(false).GetAwaiter().GetResult();

    public void OnCompleted(Action continuation)
    {
        awaited?.Invoke();
        task.ConfigureAwait(false).GetAwaiter().OnCompleted(continuation);
    }

    public void UnsafeOnCompleted(Action continuation)
    {
        awaited?.Invoke();
        task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(continuation);
    }
}
