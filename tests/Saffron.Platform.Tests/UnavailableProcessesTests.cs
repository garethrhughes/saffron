using System.Net.Sockets;
using Saffron.Contracts.Threads;
using Saffron.Platform.Notifications;
using Saffron.Platform.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

/// <summary>Feature 0003, D-22: where processes cannot be inspected, every check that needs them fails closed.</summary>
public sealed class UnavailableProcessesTests
{
    [Fact]
    public void The_unavailable_inspector_reads_nothing_and_says_so()
    {
        UnavailableProcessInspector inspector = new();

        inspector.IsSupported.ShouldBeFalse();
        inspector.BootId.ShouldBeNull();
        inspector.Read(Environment.ProcessId).ShouldBeNull();
        inspector.OpenImage(Environment.ProcessId).ShouldBeNull();
        inspector.MappedFiles(Environment.ProcessId).ShouldBeNull();
        inspector.InSession(1, 0).ShouldBeEmpty();
        inspector.Descendants(Environment.ProcessId).ShouldBeEmpty();
    }

    // Needs the host: a Unix socket, which Saffron's command sandbox refuses. The sandboxed check in .saffron/commands.yml
    // leaves it out (-trait- Category=Host); CI runs it.
    [Fact]
    [Trait("Category", "Host")]
    public void The_unavailable_peer_reader_reads_no_peer()
    {
        using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);

        new UnavailablePeerCredentialReader().Read(socket).ShouldBeNull();
    }

    [Fact]
    public void No_notifier_does_nothing()
    {
        NoUserNotifier notifier = new();

        Should.NotThrow(() =>
        {
            notifier.NeedsYou(new ThreadId("t"), "n");
            notifier.Withdraw("n");
        });
    }
}
