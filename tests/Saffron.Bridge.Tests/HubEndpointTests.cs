using System.Net.Sockets;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Bridge;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests;

/// <summary>Feature 0003, section 2.4, "Endpoint": where the socket goes, and what the hub does with what it finds there.</summary>
public sealed class HubEndpointTests : IDisposable
{
    private static readonly StatxFileIdentityReader Files = new();

    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void A_private_runtime_folder_holds_the_socket_under_saffron()
    {
        HubEndpoint endpoint = HubEndpoint.Choose(_folder.Path, "/data", Files);

        endpoint.Kind.ShouldBe(HubEndpointKind.XdgRuntime);
        endpoint.SocketPath.ShouldBe(Path.Combine(_folder.Path, "saffron", "hub.sock"));
    }

    [Fact]
    public void A_runtime_folder_open_to_the_group_is_not_used()
    {
        File.SetUnixFileMode(_folder.Path, PrivateFiles.DirectoryMode | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);

        HubEndpoint endpoint = HubEndpoint.Choose(_folder.Path, "/data", Files);

        endpoint.Kind.ShouldBe(HubEndpointKind.DataFolder);
        endpoint.SocketPath.ShouldBe("/data/run/hub.sock");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/run")]
    [InlineData("/no/such/folder")]
    public void Without_a_usable_runtime_folder_the_data_folder_is_used(string? runtime)
    {
        HubEndpoint.Choose(runtime, "/data", Files).Kind.ShouldBe(HubEndpointKind.DataFolder);
    }

    [Fact]
    public void A_runtime_folder_that_is_a_link_is_not_used()
    {
        string link = Path.Combine(_folder.Path, "link");
        Directory.CreateSymbolicLink(link, _folder.Path);

        HubEndpoint.Choose(link, "/data", Files).Kind.ShouldBe(HubEndpointKind.DataFolder);
    }

    [Fact]
    public async Task A_socket_path_too_long_for_sun_path_fails_every_run_closed()
    {
        string deep = Path.Combine(_folder.Path, new string('d', 120));
        await using BridgeHub hub = NewHub(HubEndpoint.InFolder(deep, HubEndpointKind.DataFolder));

        hub.Start().ShouldBe(HubRefusals.PathTooLong);
        using BridgeRun run = hub.Open(new RunId("run-1"), new RecordingHandler());

        (await Should.ThrowAsync<BridgeUnavailableException>(() => run.Claimed)).Code.ShouldBe(HubRefusals.PathTooLong);
    }

    [Fact]
    public async Task A_socket_left_by_a_dead_hub_is_replaced()
    {
        HubEndpoint endpoint = HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder);
        using (Socket dead = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
        {
            dead.Bind(new UnixDomainSocketEndPoint(endpoint.SocketPath));
        }

        await using BridgeHub hub = NewHub(endpoint);

        hub.Start().ShouldBeNull();
    }

    [Fact]
    public async Task A_socket_another_hub_still_answers_on_is_left_alone()
    {
        HubEndpoint endpoint = HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder);
        using Socket live = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        live.Bind(new UnixDomainSocketEndPoint(endpoint.SocketPath));
        live.Listen();

        await using BridgeHub hub = NewHub(endpoint);

        hub.Start().ShouldBe(HubRefusals.InUse);
        File.Exists(endpoint.SocketPath).ShouldBeTrue();
    }

    [Fact]
    public async Task A_file_where_the_socket_goes_is_not_touched()
    {
        HubEndpoint endpoint = HubEndpoint.InFolder(_folder.Path, HubEndpointKind.DataFolder);
        await File.WriteAllTextAsync(endpoint.SocketPath, "mine", TestContext.Current.CancellationToken);

        await using BridgeHub hub = NewHub(endpoint);

        hub.Start().ShouldBe(HubRefusals.EndpointTaken);
        (await File.ReadAllTextAsync(endpoint.SocketPath, TestContext.Current.CancellationToken)).ShouldBe("mine");
    }

    [Fact]
    public async Task Disposing_the_hub_removes_its_socket()
    {
        HubEndpoint endpoint = HubEndpoint.InFolder(Path.Combine(_folder.Path, "run"), HubEndpointKind.DataFolder);
        BridgeHub hub = NewHub(endpoint);
        hub.Start().ShouldBeNull();

        await hub.DisposeAsync();

        File.Exists(endpoint.SocketPath).ShouldBeFalse();
    }

    [Fact]
    public async Task The_unavailable_hub_fails_every_run_closed()
    {
        using BridgeRun run = new UnavailableBridgeHub().Open(new RunId("run-1"), new RecordingHandler());

        (await Should.ThrowAsync<BridgeUnavailableException>(() => run.Claimed)).Code.ShouldBe(HubRefusals.Unavailable);
    }

    private static BridgeHub NewHub(HubEndpoint endpoint) =>
        new(endpoint, new BridgeOptions("/opt/saffron/saffron-bridge", new string('0', 64)), new FakePeerCredentialReader(), new FakeProcessInspector(), Files, new CapturingLogger<BridgeHub>());
}
