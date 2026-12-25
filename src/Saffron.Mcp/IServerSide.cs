using ModelContextProtocol.Client;
using Saffron.Core.Connections;
using Saffron.Core.Secrets;

namespace Saffron.Mcp;

/// <summary>
/// The far side of one <see cref="ServerRun"/>: a process of Saffron's, or a web server that was there already. It opens once and ends once. The run has what is
/// the same for both: the calls, the listings and their limits.
/// </summary>
internal interface IServerSide : IDisposable
{
    /// <summary>What Saffron says its version is.</summary>
    string ClientVersion { get; }

    /// <summary>The folders of a project's the user would have to allow for it, by their real paths.</summary>
    IReadOnlyList<string> NotAllowed { get; }

    /// <summary>How many processes were still there after the server's own was gone.</summary>
    int Left { get; }

    /// <summary>It can't answer any more.</summary>
    bool HasGone { get; }

    /// <summary>Completes when it has gone by itself. Only once it was opened.</summary>
    Task Gone { get; }

    /// <summary>Whether it is the server <paramref name="now"/> asks for.</summary>
    bool Serves(ConnectionDefinition now);

    /// <summary>Makes it ready to be connected to. Never throws, and ends nothing.</summary>
    /// <param name="end">Told the code, once, of a limit past which the server is not to go on.</param>
    /// <returns>The way to it, or why there is none.</returns>
    Task<(IServerTransport? Transport, string? Problem)> OpenAsync(IStart start, Action<string> end, CancellationToken stopping);

    /// <summary>Done before a call, and before it is asked a last time whether that may be sent: what can take long and sends nothing of the call.</summary>
    /// <returns>Null, or the code why the call can't be sent.</returns>
    Task<string?> PrepareAsync(CancellationToken cancellationToken);

    /// <summary>Something was done with it: what it has started since is taken note of.</summary>
    void Remember();

    /// <summary>Ends it and all that belongs to it, <paramref name="client"/> included.</summary>
    /// <param name="code">Why, as one of <see cref="ConnectionCodes"/>.</param>
    Task EndAsync(string code, McpClient? client);
}

/// <summary>What an opening asks of the run it is for.</summary>
internal interface IStart
{
    /// <summary>Whether the user just pressed for it.</summary>
    SecretPrompt Prompt { get; }

    /// <summary>The connection's values, or why there are none. It can wait for the user.</summary>
    Task<ConnectionValuesRead> ValuesAsync();

    /// <summary>Asked last of all, before anything is started or contacted: null, or the code why it is not to be after all.</summary>
    Task<string?> LastLookAsync(CancellationToken cancellationToken);
}
