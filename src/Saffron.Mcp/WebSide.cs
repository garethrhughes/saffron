using ModelContextProtocol.Client;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>A server on the web, or one that listens on this computer (feature 0042). Nothing of it is Saffron's: it is contacted, and told when that is over.</summary>
/// <param name="host">For the times only.</param>
internal sealed class WebSide(ConnectionDefinition definition, ConnectionWeb web, WebPlumbing plumbing, ConnectionHost host) : IServerSide
{
    private WebTransport? _transport;
    private WebAccess? _access;

    /// <summary>The protocol asks for a word here. Which Saffron the user has is nothing to the server (AC-11).</summary>
    public string ClientVersion => "unstated";

    public IReadOnlyList<string> NotAllowed => [];

    public int Left => 0;

    /// <summary>That a site has gone shows only in what is asked of it.</summary>
    public bool HasGone => false;

    public Task Gone { get; } = new TaskCompletionSource().Task;

    public bool Serves(ConnectionDefinition now) => now.RunsAs(definition);

    public async Task<(IServerTransport? Transport, string? Problem)> OpenAsync(IStart start, Action<string> end, CancellationToken stopping)
    {
        try
        {
            ConnectionValuesRead read = await start.ValuesAsync().ConfigureAwait(false);
            if ((read.Problem ?? await start.LastLookAsync(stopping).ConfigureAwait(false)) is string notNow)
            {
                return (null, notNow);
            }

            WebGate gate = new(web.Address, new WebReach(MayBePrivate: definition.Ref.IsUsers, MayBeHere: true), read.Values, plumbing, host.Time);
            _access = new WebAccess(host.Tokens, definition, start.Prompt);
            _transport = new WebTransport(gate, hasKey: read.Values.Count > 0, _access, host.Time, end, WhyNotNowAsync);
            return (_transport, null);
        }
        catch (Exception)
        {
            // It is being ended, which has its own code; or the file or the system's settings for a proxy can't be read.
            return (null, ConnectionCodes.NotReached);
        }

        // The user's own file says where they want a session closed too: at the address it was. A project's has to be the accepted one still (AC-20).
        async Task<string?> WhyNotNowAsync(CancellationToken cancellationToken) =>
            definition.Ref.IsUsers ? null : await start.LastLookAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>An access that ran out is renewed before the caller is asked a last time, as that can take long.</summary>
    public async Task<string?> PrepareAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _access!.TakeAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (WebFailure not)
        {
            return not.Code;
        }
    }

    public void Remember()
    {
    }

    public void Dispose()
    {
    }

    /// <summary>Whatever is on its way is given up first. The session is closed when it is the user's doing or Saffron's own end, and not when nobody has said that this address is right.</summary>
    public async Task EndAsync(string code, McpClient? client)
    {
        if (_transport is null)
        {
            return;
        }

        await _transport.StopAsync().ConfigureAwait(false);
        if (code is ConnectionCodes.Changed or ConnectionCodes.Ended or ConnectionCodes.Unavailable)
        {
            await LooseEnds.WithinAsync(_transport.CloseAsync(), ConnectionLimits.Close, host.Time).ConfigureAwait(false);
        }

        if (client is not null)
        {
            await LooseEnds.WithinAsync(client.DisposeAsync().AsTask(), ConnectionLimits.End, host.Time).ConfigureAwait(false);
        }

        await _transport.DisposeAsync().ConfigureAwait(false);
    }
}
