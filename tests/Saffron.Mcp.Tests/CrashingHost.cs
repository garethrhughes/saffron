using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Yaml;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// Not a test: what <c>McpConnectionServersTests.A_server_ends_when_Saffron_is_killed</c> runs in a second process, in Saffron's place.
/// It starts the server and stays until it is killed. Explicit, so an ordinary run passes it over.
/// </summary>
public sealed class CrashingHost
{
    public const string HomeVariable = "SAFFRON_TEST_HOME";
    public const string DataVariable = "SAFFRON_TEST_DATA";

    [Fact(Explicit = true)]
    public async Task Hold()
    {
        if (Environment.GetEnvironmentVariable(HomeVariable) is not string home || Environment.GetEnvironmentVariable(DataVariable) is not string data)
        {
            return;
        }

        AgentFolders agents = new(() => []);
        await using McpConnectionServers servers = new(
            new ConnectionHost(new ConnectionFiles(new ConnectionsStore(new YamlDotNetReader(), home, agents)), new FakeValues(), agents, new StatxFileIdentityReader().OpenRegularFile, new FakeMarks(), new ProcFsProcessInspector(), new TestAppPaths(data), TimeProvider.System, NullLoggerFactory.Instance),
            new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" });
        await servers.OfferAsync([ConnectionRef.User(ServersFixture.Id)], CancellationToken.None);
        await Task.Delay(Timeout.Infinite, TestContext.Current.CancellationToken);
    }
}
