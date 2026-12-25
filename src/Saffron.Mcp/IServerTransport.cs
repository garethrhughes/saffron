using ModelContextProtocol.Client;

namespace Saffron.Mcp;

/// <summary>What the library is given in place of a transport of its own, for either kind of server.</summary>
internal interface IServerTransport : IClientTransport
{
    RequestLedger Requests { get; }

    /// <summary>Why this ended the connection; null when it did not.</summary>
    string? Code { get; }
}
