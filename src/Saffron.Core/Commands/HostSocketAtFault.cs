namespace Saffron.Core.Commands;

/// <summary>What is known of the program holding a host socket, for what the user can do about it (issue #31).</summary>
public enum SocketHolderKind
{
    /// <summary>Nothing more than its name.</summary>
    Program,

    /// <summary>A server a .NET build leaves running for the next one (MSBuild's, the compiler's, Razor's): <c>dotnet build-server shutdown</c> ends it.</summary>
    DotnetBuildServer,

    /// <summary>Part of a .NET test run: no command of .NET's ends it but the run's own end.</summary>
    DotnetTestRun,
}

/// <summary>A program holding the socket: its name (<c>comm</c>), its process id, and what is known of it.</summary>
public sealed record SocketHolder(string Program, uint Process, SocketHolderKind Kind);

/// <summary>
/// The host socket a command was refused for (<see cref="SandboxReasons.HostSocketUnsafe"/>; issue #31): shown to the user, on
/// the command's row, by <see cref="SandboxMessages.For(string, RefusalDetail?)"/>, which cleans and cuts both names. Never
/// logged, and never in what the agent is told.
/// </summary>
/// <param name="Name">The name the socket was made with, or, found by the walk of the project's folders, its path. Raw: whoever made it chose it.</param>
public sealed record HostSocketAtFault(string Name)
{
    /// <summary>The program holding it, one in Saffron's own mount namespace first; null when this user can see none.</summary>
    public SocketHolder? Holder { get; init; }

    /// <summary>How many other processes hold it too.</summary>
    public int OtherHolders { get; init; }

    /// <summary>The walk found a socket file whose name Saffron cannot use, whoever holds it.</summary>
    public bool NameUnusable { get; init; }

    /// <summary>When there were more sockets than one command can have covered: how many; <see cref="Name"/> is one of them.</summary>
    public int? TooMany { get; init; }

    /// <summary>The most that can be covered, with <see cref="TooMany"/>.</summary>
    public int Most { get; init; }
}

/// <summary>What only the user is told of a refusal: the place of a git folder (<see cref="SandboxStartException.HeldBy"/>), or the host socket.</summary>
public sealed record RefusalDetail(string? HeldBy, HostSocketAtFault? Socket);
