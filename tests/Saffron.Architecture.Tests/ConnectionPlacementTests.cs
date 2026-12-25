using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Mcp</c> is the only place the MCP client library appears (feature 0039, stream A; ADR 0083, point 8), as
/// <c>Saffron.Sandbox</c> is for bwrap's arguments: its namespaces and its client types. The bridge speaks the same
/// protocol by hand, with no library, so the protocol's own words are not
/// searched.
/// </summary>
public sealed partial class ConnectionPlacementTests
{
    private const string McpProject = "Saffron.Mcp";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj"];

    [GeneratedRegex(@"ModelContextProtocol|\bMcpClient\b|\bStreamClientTransport\b|\bStdioClientTransport\b|\bHttpClientTransport\b")]
    private static partial Regex LibraryWord();

    [Fact]
    public void The_mcp_client_library_is_used_nowhere_but_in_Saffron_Mcp()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != McpProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (LibraryWord().IsMatch(lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary>The library can open a listening page, start a process and follow a redirect; Saffron gives it a transport of its own, which bounds what is read, and no logger.</summary>
    [Fact]
    public void Saffron_Mcp_gives_the_library_its_own_transport_and_no_logger()
    {
        string mcp = Sources();

        mcp.ShouldNotContain("StdioClientTransport", Case.Sensitive);
        mcp.ShouldNotContain("HttpClientTransport", Case.Sensitive);
        mcp.ShouldNotContain("StreamClientTransport", Case.Sensitive);
        mcp.ShouldContain("loggerFactory: null", Case.Sensitive);
    }

    /// <summary>
    /// Feature 0042, AC-4: there is one way out to the web, <c>WebGate</c>, which looks at each request and adds the keys. Its handler is made there and wrapped
    /// there, and nothing in the project makes another client or handler, opens a socket or looks a name up but it and what it is given.
    /// </summary>
    [Fact]
    public void Only_the_gate_reaches_the_web()
    {
        string[] files = [.. SourceFiles(RepositoryRoot.Combine("src", McpProject)).Where(file => file.EndsWith(".cs", StringComparison.Ordinal))];

        FilesWith(@"new\s+HttpClient\b|HttpClientHandler|HttpClient\s+\w+\s*=|WebRequest|WebClient|TcpClient|ClientWebSocket").ShouldBeEmpty();
        FilesWith(@"\bSocketsHttpHandler\b").ShouldBe(["WebGate.cs"]);
        FilesWith(@"\bWebGate\s+\w+\s*=\s*new\(|\bnew\s+WebGate\b").Order(StringComparer.Ordinal).ShouldBe(["SignInWeb.cs", "WebSide.cs"]);
        FilesWith(@"\bHttpMessageInvoker\b").Order(StringComparer.Ordinal).ShouldBe(["SignInWeb.cs", "WebTransport.cs"]);
        FilesWith(@"\bnew\s*Socket\b|\bnew\(place\.AddressFamily|\bDns\.").ShouldBe(["WebPlumbing.cs"]);
        FilesWith(@"RemoteCertificateValidationCallback|DangerousAccept").ShouldBeEmpty();
        FilesWith(@"\bRoots\s*:|\bRoots\s*=(?!=)").ShouldBe(["WebPlumbing.cs"]);

        string?[] FilesWith(string pattern) => [.. files.Where(file => Regex.IsMatch(File.ReadAllText(file), pattern)).Select(Path.GetFileName)];
    }

    /// <summary>
    /// Feature 0043, AC-12 and AC-26: one socket of Saffron's is ever listened on from the network's side, a sign-in's, and on this computer alone. The
    /// registries' forwarder has a port too, in a command's own network and never in this computer's.
    /// </summary>
    [Fact]
    public void Only_a_sign_in_listens_on_a_port()
    {
        string[] files = [.. SourceFiles(RepositoryRoot.Combine("src")).Where(file => file.EndsWith(".cs", StringComparison.Ordinal))];

        string port = files.Where(file => Regex.IsMatch(File.ReadAllText(file), @"\bTcpListener\b|\bHttpListener\b|\bIPAddress\.(IPv6)?Any\b.*\b(Bind|Listen)|WebApplication")).ShouldHaveSingleItem();

        Path.GetFileName(port).ShouldBe("SignInPort.cs");
        Regex.Matches(File.ReadAllText(port), @"new\s+TcpListener\(([^)]*)\)").Select(match => match.Groups[1].Value).ShouldBe(["IPAddress.Loopback, 0"]);
        files.Where(file => Regex.IsMatch(File.ReadAllText(file), @"\.Bind\((?!new UnixDomainSocketEndPoint)")).Select(Path.GetFileName).ShouldBe(["RegistryForward.cs"]);
    }

    /// <summary>The guard on the guard: the same search finds them where they are allowed to be.</summary>
    [Fact]
    public void The_search_finds_them_in_Saffron_Mcp_itself()
    {
        string mcp = Sources();

        foreach (string written in (string[])["ModelContextProtocol", "McpClient"])
        {
            LibraryWord().IsMatch(written).ShouldBeTrue(written);
            mcp.ShouldContain(written, Case.Sensitive);
        }
    }

    private static string Sources() => string.Concat(SourceFiles(RepositoryRoot.Combine("src", McpProject)).Select(File.ReadAllText));

    private static IEnumerable<string> SourceFiles(string project) =>
        SourcePatterns.SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
}
