using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Tests that make sockets on the host (in folders a command is shown, or by a relative name, as the self-test script run on
/// the host does) run on their own, after the rest: each command covers
/// the host sockets it could see when it starts, and one that is removed before bwrap lays its cover stops that command
/// from starting (fail closed, ADR 0067). Ordered, not timed (ADR 0056).
/// </summary>
[CollectionDefinition(nameof(HostSocketMaking), DisableParallelization = true)]
public sealed class HostSocketMaking;
