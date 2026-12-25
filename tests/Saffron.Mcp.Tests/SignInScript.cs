using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;

namespace Saffron.Mcp.Tests;

/// <summary>
/// A web server that wants a sign-in and the service it names, in the test's process behind names of the test's own (feature 0043, AC-26). Both do it right; each
/// answer can be another one. Every connection is made to this computer, whatever address the name leads to.
/// </summary>
internal sealed class SignInScript : IAsyncDisposable
{
    public const string Server = "mcp.test";
    public const string Service = "accounts.test";

    private static readonly X509Certificate2 Certificate = WebServerStub.Certificate(Server, Service, "other.test", "localhost");
    private static readonly IPAddress Public = IPAddress.Parse("9.9.9.9");

    private readonly WebServerStub _stub;

    public SignInScript()
    {
        _stub = new WebServerStub(AnswerAsync, Certificate);
        Plumbing = new WebPlumbing(
            (name, _) =>
            {
                LookedUp.Enqueue(name);
                return Task.FromResult(Places.GetValueOrDefault(name) ?? [Public]);
            },
            (place, cancellationToken) =>
            {
                Dialled.Enqueue(place.Address);
                return WebPlumbing.OfSystem.Dial(new IPEndPoint(IPAddress.Loopback, place.Port), cancellationToken);
            },
            _ => null,
            [Certificate]);
        Answers = new ConcurrentDictionary<string, Func<WebAsked, Task>>(StringComparer.Ordinal)
        {
            ["POST " + Server + "/mcp"] = asked => asked.AnswerAsync(401, headers: ("WWW-Authenticate", $"Bearer resource_metadata=\"{At(Server, Details)}\", scope=\"read write\"")),
            ["GET " + Server + Details] = asked => asked.JsonAsync(DetailsOf(At(Server, "/mcp"), At(Service, "/t"))),
            ["GET " + Service + ServiceDetails] = asked => asked.JsonAsync(ServiceOf()),
            ["POST " + Service + "/register"] = asked => asked.JsonAsync($$"""{"client_id":"client-1","redirect_uris":{{asked.Message!.Value.GetProperty("redirect_uris").GetRawText()}},"registration_access_token":"management"}""", 201),
            ["POST " + Service + "/token"] = asked => asked.JsonAsync("""{"access_token":"access-1","token_type":"Bearer","expires_in":3600,"refresh_token":"refresh-1","scope":"read write"}"""),
            ["POST " + Service + "/revoke"] = asked => asked.AnswerAsync(200),
        };
    }

    public const string Details = "/.well-known/oauth-protected-resource/mcp";
    public const string RootDetails = "/.well-known/oauth-protected-resource";
    public const string ServiceDetails = "/.well-known/oauth-authorization-server/t";

    public WebPlumbing Plumbing { get; set; }

    /// <summary>Where each name leads; a public address for one that isn't here.</summary>
    public Dictionary<string, IPAddress[]> Places { get; } = [];

    /// <summary>By method, host and path; 404 for any other.</summary>
    public ConcurrentDictionary<string, Func<WebAsked, Task>> Answers { get; }

    public ConcurrentQueue<IPAddress> Dialled { get; } = new();

    public ConcurrentQueue<string> LookedUp { get; } = new();

    public IEnumerable<WebAsked> Asked => _stub.Asked;

    /// <summary>What was asked, in order: the method, the host and the address there.</summary>
    public IReadOnlyList<string> Lines => [.. _stub.Asked.Select(Line)];

    public WebAsked Only(string line) => _stub.Asked.Single(asked => Line(asked) == line);

    public string At(string host, string path) => string.Create(CultureInfo.InvariantCulture, $"https://{host}:{_stub.Port}{path}");

    public static string DetailsOf(string resource, string issuer) => $$"""{"resource":"{{resource}}","authorization_servers":["{{issuer}}"],"scopes_supported":["all"]}""";

    public string ServiceOf(string more = "", string? issuer = null, string host = Service) =>
        $$"""{"issuer":"{{issuer ?? At(Service, "/t")}}","authorization_endpoint":"{{At(Service, "/authorize")}}","token_endpoint":"{{At(host, "/token")}}","registration_endpoint":"{{At(host, "/register")}}","revocation_endpoint":"{{At(host, "/revoke")}}","code_challenge_methods_supported":["S256"]{{more}}}""";

    public ConnectionDefinition Connection(string host = Server, string path = "/mcp", string? projectId = null, params string[] headers)
    {
        WebAddress.TryRead(At(host, path), out WebAddress? address, out _);
        return ConnectionDefinition.OfWeb("notes", new ConnectionWeb(address!, headers), new Dictionary<string, Contracts.Connections.ConnectionSwitch>(), []) with { ProjectId = projectId };
    }

    private Task AnswerAsync(WebAsked asked) => Answers.TryGetValue(Line(asked), out Func<WebAsked, Task>? answer) ? answer(asked) : asked.AnswerAsync(404);

    private static string Line(WebAsked asked) => $"{asked.Method} {asked.Header("Host")!.Split(':')[0]}{asked.Target}";

    public ValueTask DisposeAsync() => _stub.DisposeAsync();
}
