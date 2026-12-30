namespace Saffron.Platform.Linux.Tests.Notifications;

/// <summary>The main loop's turns in a test that has no loop of its own.</summary>
internal static class GLibTurns
{
    /// <summary>
    /// Runs what is waiting in the main loop, down to the lowest priority. It waits for a callback of its own, queued last: <c>Pending</c> says that nothing waits while another
    /// thread holds the loop for a moment. Should that thread run the callback, it wakes this one.
    /// </summary>
    public static void RunWaiting()
    {
        GLib.MainContext context = GLib.MainContext.Default();
        bool ran = false;
        GLib.Functions.IdleAdd(GLib.Constants.PRIORITY_LOW, () =>
        {
            Volatile.Write(ref ran, true);
            context.Wakeup();
            return false;
        });
        while (!Volatile.Read(ref ran))
        {
            context.Iteration(mayBlock: true);
        }
    }
}
