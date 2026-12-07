using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Providers;

/// <summary>
/// Whether the stored credential was accepted or rejected (feature brief 0001, section 4.4): the order of changes,
/// which credential a turn's result is about, a save that is cancelled, and a setting this build cannot read.
/// </summary>
public sealed class CredentialResultTests : IAsyncDisposable
{
    private const string AuthKey = "provider.fake.auth";

    private readonly SettingsOnlyStore _store = new();
    private readonly InMemorySecretStore _secrets = new();
    private readonly FakeProvider _provider = new();
    private readonly ProviderSettingsService _settings;

    public CredentialResultTests()
    {
        _secrets.Put(_provider.CredentialKind.Key, "token-a");
        EngineLifecycle lifecycle = new();
        lifecycle.MarkReady();
        _settings = new ProviderSettingsService(
            _provider, _secrets, _store, lifecycle, TimeProvider.System, FakeProvider.HomeDirectory, new FakeGitTool(), NullLogger<ProviderSettingsService>.Instance);
    }

    public ValueTask DisposeAsync() => _store.DisposeAsync();

    /// <summary>
    /// Review of 6265a92: the store is told before anything shows a change, so a second change must wait for the first.
    /// Without the gate the acceptance read "not rejected" while the rejection was still on its way, did nothing, and the
    /// rejection then landed: the card and the stored setting ended on the older change.
    /// </summary>
    [Fact]
    public async Task A_change_made_while_another_is_on_its_way_to_the_store_is_the_one_that_holds()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long credential = (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.HoldWrite = command => IsAuth(command, "rejected") ? release.Task : null;

        // Each call runs on this thread up to its first wait: the rejection to the held write, the acceptance to the gate.
        ValueTask rejecting = _settings.MarkRejectedAsync(credential, TestContext.Current.CancellationToken);
        ValueTask accepting = _settings.MarkAcceptedAsync(credential, TestContext.Current.CancellationToken);
        release.SetResult();
        await rejecting;
        await accepting;

        (await ConnectionAsync(), StoredStatus()).ShouldBe((ProviderConnection.Connected, "ok"));
    }

    /// <summary>Turn 1 starts with token A; B is saved and a turn with it is rejected; turn 1 then completes. B is still rejected.</summary>
    [Fact]
    public async Task A_turn_that_completes_after_another_token_was_saved_does_not_clear_that_tokens_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;
        await SaveAsync("token-b");
        long withB = (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;
        await _settings.MarkRejectedAsync(withB, TestContext.Current.CancellationToken);

        await _settings.MarkAcceptedAsync(withA, TestContext.Current.CancellationToken);

        (await ConnectionAsync(), StoredStatus()).ShouldBe((ProviderConnection.CredentialRejected, "rejected"));
    }

    /// <summary>Turn 1 starts with token A; B is saved; turn 1 is then rejected. That was about A, which is gone: B is not marked.</summary>
    [Fact]
    public async Task A_turn_rejected_after_another_token_was_saved_does_not_mark_the_new_token()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;
        await SaveAsync("token-b");

        await _settings.MarkRejectedAsync(withA, TestContext.Current.CancellationToken);

        // Nothing was ever rejected before, so nothing about the credential is stored at all.
        (await ConnectionAsync(), StoredStatus()).ShouldBe((ProviderConnection.Connected, (string?)null));
    }

    /// <summary>A turn after a disconnect and a new save is about the new token too: removing the credential is a new generation.</summary>
    [Fact]
    public async Task A_turn_rejected_after_the_token_was_removed_does_not_mark_the_next_one()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;
        await _settings.DisconnectAsync(_provider.Id, TestContext.Current.CancellationToken);
        _secrets.Put(_provider.CredentialKind.Key, "token-b");
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);

        await _settings.MarkRejectedAsync(withA, TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    /// <summary>Once the keychain has the new token, a cancel must not leave the card saying the old one was rejected.</summary>
    [Fact]
    public async Task A_save_cancelled_after_the_keychain_took_the_token_still_clears_the_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync((await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential, TestContext.Current.CancellationToken);
        using CancellationTokenSource cancel = new();
        _secrets.AfterSet = cancel.Cancel;

        try
        {
            await _settings.SaveCredentialAsync(_provider.Id, _provider.CredentialKind.Id, new SecretText("token-b"), cancel.Token);
        }
        catch (OperationCanceledException)
        {
            // The caller cancelled; whether the save reports that is not what is tested. The token is in the keychain.
        }

        (await ConnectionAsync(), StoredStatus()).ShouldBe((ProviderConnection.Connected, "ok"));
    }

    [Theory]
    [InlineData("{\"status\": 7}")]
    [InlineData("not json")]
    [InlineData("[]")]
    public async Task An_auth_setting_this_build_cannot_read_is_treated_as_none(string stored)
    {
        _store.Put(AuthKey, stored);

        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    private async Task SaveAsync(string token) =>
        (await _settings.SaveCredentialAsync(_provider.Id, _provider.CredentialKind.Id, new SecretText(token), TestContext.Current.CancellationToken))
            .ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));

    private async Task<ProviderConnection> ConnectionAsync()
    {
        await using IAsyncEnumerator<IReadOnlyList<ProviderCard>> cards = _settings.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await cards.MoveNextAsync()).ShouldBeTrue();
        return cards.Current.ShouldHaveSingleItem().Connection;
    }

    private string? StoredStatus() =>
        _store.Setting(AuthKey) is string json ? System.Text.Json.JsonElement.Parse(json).GetProperty("status").GetString() : null;

    private static bool IsAuth(WriteCommand command, string status) =>
        command.Ops.OfType<SetSetting>().Any(setting => setting.Key == AuthKey && setting.ValueJson?.Contains(status, StringComparison.Ordinal) == true);
}
