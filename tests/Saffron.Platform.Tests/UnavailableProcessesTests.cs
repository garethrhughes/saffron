using System.Net.Sockets;
using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;
using Saffron.Platform.Notifications;
using Saffron.Platform.Processes;
using Saffron.Testing;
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

    [Fact]
    [HostOnly(HostNeed.UnixSocket)]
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
            notifier.Send(new ThreadId("t"), "n", NotificationKind.Finished, "A title");
            notifier.Withdraw(new ThreadId("t"), "n");
        });
    }
}
