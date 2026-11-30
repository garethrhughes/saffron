using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Infosec F9: the pin a turn is given is the one the send check approved, not whatever the setting holds by the
/// time the turn is built. A resolution that lands between the two must not hand the turn a pin nobody approved.
/// </summary>
public sealed class RuntimeApprovalTests : IAsyncDisposable
{
    private static readonly ProviderId Fake = new("fake");

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public RuntimeApprovalTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact(Timeout = 60_000)]
    public async Task The_turn_runs_the_pin_the_send_check_approved()
    {
        RuntimePin approved = FakeProvider.Pin();
        await _fixture.StartAsync();
        RuntimePin later = FakeProvider.Pin(version: "9.9.9", inode: 777);
        _fixture.Provider.Resolution = FakeProvider.Resolved(later);
        bool resolved = false;
        _store!.BeforeWrite = command =>
        {
            // The new thread's first write, made after the send check: a re-resolve lands here.
            if (!resolved && command.Ops.OfType<InsertThread>().Any())
            {
                resolved = true;
                _store.BeforeWrite = null;
                _fixture.Engine.Providers.ResolveRuntimeAsync(Fake, TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            }
        };

        await _fixture.RunThreadAsync();

        resolved.ShouldBeTrue();
        _fixture.Provider.Requests.ShouldHaveSingleItem().Runtime.ShouldBe(approved);
        _fixture.Provider.Requests[0].RuntimeUntestedAllowed.ShouldBeFalse();
    }
}
