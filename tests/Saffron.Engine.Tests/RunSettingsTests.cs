using Saffron.Contracts.Workspace;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0037, AC-8 (ADR 0077 point 16): how many threads work at once, and the notifications switch, in the user's own
/// Saffron settings. Against a real SQLite file. What a changed cap does to the queue is in <c>QueueTests</c>.
/// </summary>
public sealed class RunSettingsTests : IAsyncDisposable
{
    private const string CapKey = "threads.running_cap";

    private const string NotificationsKey = "notifications.enabled";

    private readonly EngineFixture _fixture;
    private InterceptingStore? _store;

    public RunSettingsTests() => _fixture = new EngineFixture { WrapStore = store => _store = new InterceptingStore(store) };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IRunSettings Settings => _fixture.Engine.RunSettings;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task Unset_the_cap_is_two_and_notifications_are_on()
    {
        await _fixture.StartAsync();

        (await Settings.ReadAsync(Token)).ShouldBe(new RunSettings(2, Notifications: true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public async Task A_cap_in_range_is_kept_across_a_restart(int cap)
    {
        await _fixture.StartAsync();

        RunSettings after = await Settings.SetRunningCapAsync(cap, Token);
        await _fixture.RestartAsync();

        after.RunningCap.ShouldBe(cap);
        (await Settings.ReadAsync(Token)).RunningCap.ShouldBe(cap);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public async Task A_cap_out_of_range_is_refused_and_nothing_changes(int cap)
    {
        await _fixture.StartAsync();
        await Settings.SetRunningCapAsync(3, Token);

        RunSettings after = await Settings.SetRunningCapAsync(cap, Token);

        after.RunningCap.ShouldBe(3);
        (await Settings.ReadAsync(Token)).RunningCap.ShouldBe(3);
        Stored(CapKey).ShouldBe(["3"]);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("2.5")]
    [InlineData("\"4\"")]
    [InlineData("null")]
    [InlineData("99999999999999")]
    [InlineData("four")]
    [InlineData("")]
    public async Task A_stored_cap_that_is_not_one_to_ten_reads_as_two(string stored)
    {
        await StoredBeforeStartAsync(CapKey, stored);

        (await Settings.ReadAsync(Token)).RunningCap.ShouldBe(2);
    }

    [Fact]
    public async Task Notifications_turned_off_stay_off_across_a_restart_and_leave_the_cap_alone()
    {
        await _fixture.StartAsync();
        await Settings.SetRunningCapAsync(4, Token);

        RunSettings off = await Settings.SetNotificationsAsync(false, Token);
        await _fixture.RestartAsync();

        off.ShouldBe(new RunSettings(4, Notifications: false));
        (await Settings.ReadAsync(Token)).ShouldBe(off);
        (await Settings.SetNotificationsAsync(true, Token)).Notifications.ShouldBeTrue();
    }

    [Fact]
    public async Task A_stored_switch_that_cannot_be_read_sends_nothing()
    {
        await StoredBeforeStartAsync(NotificationsKey, "maybe");

        (await Settings.ReadAsync(Token)).Notifications.ShouldBeFalse();
    }

    [Fact]
    public async Task A_write_the_store_refuses_changes_nothing()
    {
        await _fixture.StartAsync();
        _store!.FailWrite = command => command.Ops.Any(op => op is SetSetting { Key: CapKey });

        await Should.ThrowAsync<StoreWriteException>(() => Settings.SetRunningCapAsync(5, Token));

        (await Settings.ReadAsync(Token)).RunningCap.ShouldBe(2);
        (await Settings.SetRunningCapAsync(6, Token)).RunningCap.ShouldBe(6);
    }

    private async Task StoredBeforeStartAsync(string key, string json)
    {
        await _fixture.StartAsync();
        await _fixture.Store.WriteAsync(new WriteCommand([new SetSetting(key, json, _fixture.Time.GetUtcNow())], Flush: true), Token);
        await _fixture.RestartAsync();
    }

    private List<string> Stored(string key) => _fixture.Column($"SELECT value_json FROM setting WHERE key = '{key}'");
}
