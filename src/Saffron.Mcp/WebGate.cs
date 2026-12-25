using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;

namespace Saffron.Mcp;

/// <summary>
/// The one way out to a web server, made for one connection and never shared (feature 0042, AC-4 to AC-7). It lets through a POST or a DELETE of the connection's
/// exact address and nothing else, and only then adds the headers' values, to a request of its own that nobody else has. Behind it no redirect is followed, no
/// cookie kept, nothing of the user's or the system's sent, and each address the name leads to is looked at before one of them is connected to.
/// </summary>
internal sealed class WebGate : DelegatingHandler
{
    private readonly WebAddress _address;
    private readonly bool _isUsersOwn;
    private readonly IReadOnlyDictionary<string, SecretText> _keys;
    private readonly WebPlumbing _plumbing;
    private readonly TimeProvider _time;
    private readonly Uri? _proxy;

    /// <param name="isUsersOwn">The connection is in the user's own file, and may lead into their private network.</param>
    /// <param name="keys">The headers' values, by name.</param>
    public WebGate(WebAddress address, bool isUsersOwn, IReadOnlyDictionary<string, SecretText> keys, WebPlumbing plumbing, TimeProvider time)
    {
        _address = address;
        _isUsersOwn = isUsersOwn;
        _keys = keys;
        _plumbing = plumbing;
        _time = time;

        // The very text, with nothing made of its path once more: what was shown is what is asked for.
        Address = new Uri(address.Text, new UriCreationOptions { DangerousDisablePathAndQueryCanonicalization = true });
        (Uri Proxy, ICredentials? Credentials)? proxy = address.IsThisComputer ? null : plumbing.ProxyFor(Address);
        _proxy = proxy?.Proxy;
        SocketsHttpHandler way = new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null,
            PreAuthenticate = false,
            ActivityHeadersPropagator = null,
            AutomaticDecompression = DecompressionMethods.None,
            UseProxy = proxy is not null,
            Proxy = proxy is (Uri at, var credentials) ? new OneProxy(at, credentials) : null,
            ConnectTimeout = ConnectionLimits.Connect,
            PooledConnectionIdleTimeout = ConnectionLimits.Idle,
            MaxResponseHeadersLength = ConnectionLimits.HeaderKilobytes,
            MaxResponseDrainSize = 64 * 1024,
            ResponseDrainTimeout = ConnectionLimits.Close,
            ConnectCallback = async (asked, cancellationToken) => await ConnectAsync(asked.DnsEndPoint, cancellationToken).ConfigureAwait(false),
        };
        way.SslOptions.CertificateChainPolicy = ChainPolicy(plumbing.Roots);
        InnerHandler = way;
    }

    /// <summary>
    /// How a site's certificate is checked: by the system's own roots. Nothing is fetched for it: a certificate can name any place for an issuer it lacks, and
    /// .NET would ask there itself, past this one way out.
    /// </summary>
    private static X509ChainPolicy ChainPolicy(X509Certificate2Collection? roots)
    {
        X509ChainPolicy policy = new() { DisableCertificateDownloads = true, RevocationMode = X509RevocationMode.NoCheck };
        if (roots is not null)
        {
            policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            policy.CustomTrustStore.AddRange(roots);
        }

        return policy;
    }

    /// <summary>What a request is to be made for: another object of the same text is refused no less than another text.</summary>
    public Uri Address { get; }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => throw new NotSupportedException();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!ReferenceEquals(request.RequestUri, Address) || (request.Method != HttpMethod.Post && request.Method != HttpMethod.Delete)
            || (_address.Number is IPAddress number && !_address.IsThisComputer && !WebPlaces.MayBeContacted(number, _isUsersOwn)))
        {
            throw new WebFailure(ConnectionCodes.PlaceRefused);
        }

        if (_proxy is not null && !IsUsable(_proxy))
        {
            throw new WebFailure(ConnectionCodes.NotReached);
        }

        HttpRequestMessage sent = new(request.Method, Address) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact, Content = request.Content };
        foreach ((string name, HeaderStringValues values) in request.Headers.NonValidated)
        {
            sent.Headers.TryAddWithoutValidation(name, values);
        }

        foreach ((string name, SecretText value) in _keys)
        {
            if (!_address.IsEncrypted || !ConnectionHeaderNames.HasForm(name) || ConnectionHeaderNames.IsRefused(name) || HeaderValue.WhyNot(value) is not null
                || !sent.Headers.TryAddWithoutValidation(name, value.Reveal()))
            {
                throw new WebFailure(ConnectionCodes.NeedsValues);
            }
        }

        HttpResponseMessage response = await base.SendAsync(sent, cancellationToken).ConfigureAwait(false);
        response.RequestMessage = request;
        return response;
    }

    /// <summary>With socks4 the name is looked up here and not by the proxy, past the check of what it leads to.</summary>
    private static bool IsUsable(Uri proxy) => proxy.Scheme is "http" or "https" or "socks4a" or "socks5";

    private async Task<Stream> ConnectAsync(DnsEndPoint asked, CancellationToken cancellationToken)
    {
        IPAddress[] places = _proxy is not null ? await LookedUpAsync(asked.Host, cancellationToken).ConfigureAwait(false) : await PlacesAsync(cancellationToken).ConfigureAwait(false);
        return await FirstAsync([.. places.Select(place => new IPEndPoint(place, asked.Port))], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A connection to the first of <paramref name="places"/> that gives one, all of which have been looked at. Each has a short time by itself; one that says nothing
    /// is then no longer waited for alone, and one that refuses makes way at once.
    /// </summary>
    private async Task<Stream> FirstAsync(IPEndPoint[] places, CancellationToken cancellationToken)
    {
        using CancellationTokenSource over = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        List<Task<Stream>> dialling = [];
        try
        {
            for (int next = 0; next < places.Length || dialling.Count > 0;)
            {
                if (next < places.Length)
                {
                    dialling.Add(_plumbing.Dial(places[next++], over.Token));
                }

                Task alone = next < places.Length ? Task.Delay(ConnectionLimits.NextPlace, _time, over.Token) : Task.Delay(Timeout.Infinite, over.Token);
                Task done = await Task.WhenAny([.. dialling, alone]).ConfigureAwait(false);
                if (done == alone)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    continue;
                }

                Task<Stream> dialled = dialling.Single(each => each == done);
                dialling.Remove(dialled);
                try
                {
                    return await dialled.ConfigureAwait(false);
                }
                catch (Exception failure) when (failure is SocketException or IOException)
                {
                    // Another one, if there is one.
                }
            }
        }
        finally
        {
            await over.CancelAsync().ConfigureAwait(false);
            foreach (Task<Stream> late in dialling)
            {
                LooseEnds.Forget(late.ContinueWith(static made => made.IsCompletedSuccessfully ? made.Result.DisposeAsync().AsTask() : made, TaskScheduler.Default).Unwrap());
            }
        }

        throw new WebFailure(ConnectionCodes.NotReached);
    }

    /// <summary>Where the site itself is, each place looked at. The one connected to is one of these, so a name that says another thing a moment later changes nothing.</summary>
    private async Task<IPAddress[]> PlacesAsync(CancellationToken cancellationToken)
    {
        if (_address.IsThisComputer)
        {
            return _address.Number is IPAddress here ? [here] : [IPAddress.Loopback, IPAddress.IPv6Loopback];
        }

        IPAddress[] places = _address.Number is IPAddress number ? [number] : await LookedUpAsync(_address.Host, cancellationToken).ConfigureAwait(false);
        return places.All(place => WebPlaces.MayBeContacted(place, _isUsersOwn)) ? places : throw new WebFailure(ConnectionCodes.PlaceRefused);
    }

    private async Task<IPAddress[]> LookedUpAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out IPAddress? number))
        {
            return [number];
        }

        try
        {
            return await _plumbing.LookUp(host, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            throw new WebFailure(ConnectionCodes.NotReached);
        }
    }

    /// <summary>The proxy that was decided on, for whatever it is asked.</summary>
    private sealed class OneProxy(Uri proxy, ICredentials? credentials) : IWebProxy
    {
        public ICredentials? Credentials { get => credentials; set => throw new NotSupportedException(); }

        public Uri GetProxy(Uri destination) => proxy;

        public bool IsBypassed(Uri host) => false;
    }
}
