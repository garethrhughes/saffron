using Saffron.Contracts.Threads;

namespace Saffron.Core.Shells;

/// <summary>What the user's shells ask of the threads (feature 0045). Nothing here is called with a lock of the shells' held but <see cref="Exists"/>.</summary>
internal interface IShellThreads
{
    bool Exists(ThreadId thread);

    /// <summary>Where a shell of the thread would start (AC-2, AC-2a).</summary>
    /// <param name="below">A folder below the thread's, from <see cref="RanCommand.Below"/>; null for the thread's own.</param>
    ShellPlace FindPlace(ThreadId thread, string? below);

    /// <summary>The command of a call that ran, from the thread's own record; null when there is none, or it never ran (AC-15a).</summary>
    Task<RanCommand?> ReadRanCommandAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken);

    /// <summary>A folder as Saffron shows folders.</summary>
    string Shown(string folder);

    /// <summary>The thread's last shell is closed.</summary>
    void ShellsClosed(ThreadId thread);
}

/// <param name="Command">As the agent gave it; null when the record holds only a part of it.</param>
/// <param name="Below">The folder it started in, below the thread's; empty for that one itself.</param>
internal sealed record RanCommand(string? Command, string Below)
{
    /// <summary>Its name alone: a log or an exception must never hold the command.</summary>
    public override string ToString() => nameof(RanCommand);
}
