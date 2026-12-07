using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Common;
using Saffron.Contracts.Providers;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Providers;

/// <summary>
/// Whether the stored credential was accepted or rejected (feature brief 0001, section 4.4): the order of changes,
/// which credential a turn's result is about, a save or disconnect that is cancelled, what reaches the disk at once,
/// and a setting this build cannot read. The service runs against a real SQLite file (AGENTS.md), through
/// <see cref="InterceptingStore"/> so a test can hold a write on its way in. The store's batch window runs on a clock
/// that never moves, so a write that is not flushed is committed only by a later flush: what <see cref="CommittedStatusAsync"/>
/// reads is what a crash would leave.
/// </summary>
public sealed class CredentialResultTests : IAsyncLifetime
{
    private const string AuthKey = "provider.fake.auth";
    private const string GitConsentKey = "git.consent";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-credential-").FullName;
    private readonly InMemorySecretStore _secrets = new();
    private readonly FakeProvider _provider = new();
    private readonly RecordingLogger _log = new();
    private readonly SqliteThreadStore _sqlite;
    private readonly InterceptingStore _store;
    private readonly ProviderSettingsService _settings;

    public CredentialResultTests()
    {
        _secrets.Put(_provider.CredentialKind.Key, "token-a");
        _sqlite = new SqliteThreadStore(
            new SqliteStoreOptions { DatabaseFile = Path.Combine(_root, "saffron.db") }, new ManualTimeProvider(), NullLogger<SqliteThreadStore>.Instance);
        _store = new InterceptingStore(_sqlite);
        EngineLifecycle lifecycle = new();
        lifecycle.MarkReady();
        _settings = new ProviderSettingsService(_provider, _secrets, _store, lifecycle, TimeProvider.System, FakeProvider.HomeDirectory, new FakeGitTool(), _log);
    }

    public async ValueTask InitializeAsync() => (await _sqlite.OpenAsync(CancellationToken.None)).ShouldBe(StoreOpenOutcome.Ready);

    public async ValueTask DisposeAsync()
    {
        await _sqlite.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    /// <summary>
    /// Review of 6265a92: the store is told before anything shows a change, so a second change must wait for the first.
    /// Without the gate the acceptance read "not rejected" while the rejection was still on its way, did nothing, and the
    /// rejection then landed: the card and the stored setting ended on the older change.
    /// </summary>
    [Fact]
    public async Task A_change_made_while_another_is_on_its_way_to_the_store_is_the_one_that_holds()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long credential = await ApprovedCredentialAsync();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.HoldWrite = command => IsAuth(command, "rejected") ? release.Task : null;

        // Each call runs on this thread up to its first wait: the rejection to the held write, the acceptance to the gate.
        ValueTask rejecting = _settings.MarkRejectedAsync(credential, TestContext.Current.CancellationToken);
        ValueTask accepting = _settings.MarkAcceptedAsync(credential, TestContext.Current.CancellationToken);
        (rejecting.IsCompleted, accepting.IsCompleted).ShouldBe((false, false), "the rejection is held in the store and the acceptance waits behind it");
        release.SetResult();
        await rejecting;
        await accepting;

        (await ConnectionAsync(), await StoredStatusAsync()).ShouldBe((ProviderConnection.Connected, "ok"));
    }

    /// <summary>Turn 1 starts with token A; B is saved and a turn with it is rejected; turn 1 then completes. B is still rejected.</summary>
    [Fact]
    public async Task A_turn_that_completes_after_another_token_was_saved_does_not_clear_that_tokens_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = await ApprovedCredentialAsync();
        await SaveAsync("token-b");
        long withB = await ApprovedCredentialAsync();
        await _settings.MarkRejectedAsync(withB, TestContext.Current.CancellationToken);

        await _settings.MarkAcceptedAsync(withA, TestContext.Current.CancellationToken);

        (await ConnectionAsync(), await StoredStatusAsync()).ShouldBe((ProviderConnection.CredentialRejected, "rejected"));
    }

    /// <summary>Turn 1 starts with token A; B is saved; turn 1 is then rejected. That was about A, which is gone: B is not marked.</summary>
    [Fact]
    public async Task A_turn_rejected_after_another_token_was_saved_does_not_mark_the_new_token()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = await ApprovedCredentialAsync();
        await SaveAsync("token-b");

        await _settings.MarkRejectedAsync(withA, TestContext.Current.CancellationToken);

        // Nothing was ever rejected before, so nothing about the credential is stored at all.
        (await ConnectionAsync(), await StoredStatusAsync()).ShouldBe((ProviderConnection.Connected, (string?)null));
    }

    /// <summary>A turn rejected after a disconnect was about the token that has gone: removing the credential is a new generation.</summary>
    [Fact]
    public async Task A_turn_rejected_after_the_token_was_removed_stores_nothing()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = await ApprovedCredentialAsync();
        await _settings.DisconnectAsync(_provider.Id, TestContext.Current.CancellationToken);

        await _settings.MarkRejectedAsync(withA, TestContext.Current.CancellationToken);

        (await StoredStatusAsync()).ShouldBeNull();
    }

    /// <summary>
    /// Review of 4a16e1f, suggestion 7: a token removed and put back outside Saffron (Saffron saw it gone, then there) may be
    /// another token, so a turn approved before it came back is about the old one.
    /// </summary>
    [Fact]
    public async Task A_token_put_back_outside_Saffron_after_it_was_seen_gone_is_a_new_credential()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long withA = await ApprovedCredentialAsync();
        await PutBackOutsideSaffronAsync("token-b");

        await _settings.MarkRejectedAsync(withA, TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    /// <summary>
    /// Review of 4a16e1f, suggestion 6: a rejection on its way to the store when its credential is replaced is about the old
    /// one, so it is not shown. The replacement here is a token put back outside Saffron, seen by a recheck: the recheck runs
    /// on this thread up to the auth gate, so the new generation is taken before the rejection is let go. The
    /// replacement's own "ok" is then held in the store, so the card read in between is the rejection's doing alone.
    /// </summary>
    [Fact]
    public async Task A_rejection_whose_credential_was_replaced_while_it_was_being_stored_is_not_shown()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        _secrets.DeleteAsync(_provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        long gone = await ApprovedCredentialAsync();
        TaskCompletionSource releaseRejection = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource releaseOk = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.HoldWrite = command => IsAuth(command, "rejected") ? releaseRejection.Task : IsAuth(command, "ok") ? releaseOk.Task : null;
        ValueTask rejecting = _settings.MarkRejectedAsync(gone, TestContext.Current.CancellationToken);
        _secrets.Put(_provider.CredentialKind.Key, "token-b");
        Task<RuntimeApproval> recheck = _settings.RecheckAsync(TestContext.Current.CancellationToken);
        (rejecting.IsCompleted, recheck.IsCompleted).ShouldBe((false, false), "the rejection is held in the store and the recheck's \"ok\" waits behind it");
        releaseRejection.SetResult();
        await rejecting;

        ProviderConnection shown = await ConnectionAsync();

        releaseOk.SetResult();
        await recheck;
        shown.ShouldBe(ProviderConnection.Connected);

        // Re-review of 1b0a3ac, item 1: the rejection reached the store, so the replacement's "ok" must write over it.
        (await StoredStatusAsync()).ShouldBe("ok");
    }

    /// <summary>
    /// Re-review of 1b0a3ac, item 2: a look that could not see into a locked keychain says nothing about the token, so the
    /// token found after it is the one that was there before, and its rejection still holds.
    /// </summary>
    [Fact]
    public async Task A_token_found_again_after_a_locked_keychain_keeps_its_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        _secrets.Problem = SecretStoreProblem.Locked;
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        _secrets.Problem = SecretStoreProblem.None;

        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);

        (await ConnectionAsync(), await StoredStatusAsync()).ShouldBe((ProviderConnection.CredentialRejected, "rejected"));
    }

    /// <summary>
    /// The other half of item 2: a look past a locked keychain does not undo a look that found the token gone either, so a
    /// token put back after both is a new one and its predecessor's rejection is cleared.
    /// </summary>
    [Fact]
    public async Task A_token_put_back_after_it_was_seen_gone_is_new_even_with_a_locked_look_between()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        _secrets.DeleteAsync(_provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        _secrets.Problem = SecretStoreProblem.Locked;
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        _secrets.Problem = SecretStoreProblem.None;
        _secrets.Put(_provider.CredentialKind.Key, "token-b");

        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    /// <summary>
    /// Re-review of 1b0a3ac, item 4: looks at the keychain can finish out of order. An answer asked for before a disconnect
    /// that arrives after the disconnect's own look is out of date, and must not bring back a token that is gone.
    /// </summary>
    [Fact]
    public async Task A_keychain_answer_older_than_the_one_shown_is_ignored()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _secrets.HoldExists = () =>
        {
            _secrets.HoldExists = null;
            asked.SetResult();
            return release.Task;
        };
        Task stale = _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        await asked.Task.WaitAsync(TestContext.Current.CancellationToken);
        (await _settings.DisconnectAsync(_provider.Id, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);

        release.SetResult();
        await stale;

        (await ConnectionAsync()).ShouldBe(ProviderConnection.NotConnected);
    }

    /// <summary>
    /// Re-review of 1b0a3ac, item 5 (infosec C-6): a token saved after the keychain was seen empty is one new credential. The
    /// save counts it; the look that follows the save must not count it again as one put back outside Saffron.
    /// </summary>
    [Fact]
    public async Task A_token_saved_after_the_keychain_was_seen_empty_is_counted_once()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        _secrets.DeleteAsync(_provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        long before = await ApprovedCredentialAsync();

        await SaveAsync("token-b");

        (await ApprovedCredentialAsync()).ShouldBe(before + 1);
    }

    /// <summary>
    /// Infosec L-1: a look asked before a save is about the keychain before the save. Its "absent", let go after the save
    /// and before the save's own look answers, must not stand: the save's "present" would then count the saved token a
    /// second time, as one put back outside Saffron.
    /// </summary>
    [Fact]
    public async Task A_look_asked_before_a_save_does_not_count_the_saved_token_again()
    {
        _secrets.DeleteAsync(_provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        long before = await ApprovedCredentialAsync();
        HeldLook[] looks = HoldLooks(2);
        Task stale = _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        await looks[0].Asked.Task.WaitAsync(TestContext.Current.CancellationToken);
        Task<CredentialSaveResult> saving = _settings.SaveCredentialAsync(_provider.Id, _provider.CredentialKind.Id, new SecretText("token-b"), TestContext.Current.CancellationToken);
        await looks[1].Asked.Task.WaitAsync(TestContext.Current.CancellationToken);

        looks[0].Release.SetResult();
        await stale;
        looks[1].Release.SetResult();
        (await saving).ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));

        (await ApprovedCredentialAsync(), _log.Lines.Any(line => line.Id == 1026)).ShouldBe((before + 1, false));
    }

    /// <summary>
    /// Review of d126f50, Minor: Unlock's look waits for the user's password, and a recheck made meanwhile answers "locked"
    /// first. Unlock's "present" comes after it; it is a known answer and the "locked" one knew nothing, so it stands and the
    /// card leaves Locked.
    /// </summary>
    [Fact]
    public async Task An_unlocks_answer_that_comes_after_a_locked_recheck_is_shown()
    {
        _secrets.Problem = SecretStoreProblem.Locked;
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        HeldLook[] looks = HoldLooks(1);
        _secrets.Problem = SecretStoreProblem.None;
        Task unlocking = _settings.RefreshAsync(_provider.Id, mayPrompt: true, TestContext.Current.CancellationToken);
        await looks[0].Asked.Task.WaitAsync(TestContext.Current.CancellationToken);
        _secrets.Problem = SecretStoreProblem.Locked;
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);

        looks[0].Release.SetResult();
        await unlocking;

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    /// <summary>
    /// The disconnect twin of infosec L-1, with the exception to the Unlock rule above: the disconnect's own look answers
    /// "locked", then a "present" asked before the disconnect comes. It is about the token that has gone, so it may not
    /// replace even an answer that knew nothing.
    /// </summary>
    [Fact]
    public async Task A_look_asked_before_a_disconnect_does_not_show_the_token_as_stored()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        HeldLook[] looks = HoldLooks(1);
        Task stale = _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        await looks[0].Asked.Task.WaitAsync(TestContext.Current.CancellationToken);
        _secrets.AfterDelete = () => _secrets.Problem = SecretStoreProblem.Locked;
        (await _settings.DisconnectAsync(_provider.Id, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);

        looks[0].Release.SetResult();
        await stale;

        (await CardAsync()).Credential.IsStored.ShouldBeFalse();
    }

    /// <summary>Infosec C-7: a token seen back in the keychain and counted as new is logged once, by its event id alone.</summary>
    [Fact]
    public async Task A_token_seen_back_in_the_keychain_is_logged_once()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        await PutBackOutsideSaffronAsync("token-b");

        _log.Lines.Where(line => line.Id == 1026).ShouldHaveSingleItem();
    }

    /// <summary>A start that finds the token stored is not a new credential: a rejection stored by the last run still holds.</summary>
    [Fact]
    public async Task A_rejection_stored_by_the_last_run_still_holds_at_the_next_start()
    {
        await PutAsync(AuthKey, "{\"status\":\"rejected\",\"at\":1}");

        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.CredentialRejected);
    }

    /// <summary>Once the keychain has the new token, a cancel must not leave the card saying the old one was rejected.</summary>
    [Fact]
    public async Task A_save_cancelled_after_the_keychain_took_the_token_still_clears_the_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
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

        (await ConnectionAsync(), await StoredStatusAsync()).ShouldBe((ProviderConnection.Connected, "ok"));
    }

    /// <summary>Review of 4a16e1f, item 4: once the keychain has let the token go, a cancel must not leave its rejection stored.</summary>
    [Fact]
    public async Task A_disconnect_cancelled_after_the_keychain_deleted_the_token_still_clears_the_rejection()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        using CancellationTokenSource cancel = new();
        _secrets.AfterDelete = cancel.Cancel;

        try
        {
            await _settings.DisconnectAsync(_provider.Id, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            // As for the save: the keychain no longer has the token, which is what the stored status must follow.
        }

        (await StoredStatusAsync()).ShouldBe("ok");
    }

    /// <summary>Infosec C-2: a saved token's "ok" is on disk when the save returns, so a crash cannot leave it marked rejected.</summary>
    [Fact]
    public async Task A_saved_tokens_ok_is_committed_before_the_save_returns()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        await _sqlite.FlushAsync(TestContext.Current.CancellationToken);

        await SaveAsync("token-b");

        (await CommittedStatusAsync()).ShouldBe("ok");
    }

    /// <summary>Re-review of 1b0a3ac, item 3: the "ok" of a token put back outside Saffron is on disk when the look that saw it returns.</summary>
    [Fact]
    public async Task A_put_back_tokens_ok_is_committed_before_the_look_returns()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        await _sqlite.FlushAsync(TestContext.Current.CancellationToken);

        await PutBackOutsideSaffronAsync("token-b");

        (await CommittedStatusAsync()).ShouldBe("ok");
    }

    /// <summary>Infosec C-2, the disconnect path.</summary>
    [Fact]
    public async Task A_disconnects_ok_is_committed_before_the_disconnect_returns()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);
        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);
        await _sqlite.FlushAsync(TestContext.Current.CancellationToken);

        (await _settings.DisconnectAsync(_provider.Id, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);

        (await CommittedStatusAsync()).ShouldBe("ok");
    }

    /// <summary>Infosec C-2 keeps a turn's own result unflushed: it rides the next commit (SetRejectedAsync's summary says why).</summary>
    [Fact]
    public async Task A_turns_result_is_not_flushed_on_its_own()
    {
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        await _settings.MarkRejectedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);

        (await CommittedStatusAsync()).ShouldBeNull();
    }

    [Theory]
    [InlineData("{\"status\": 7}")]
    [InlineData("not json")]
    [InlineData("[]")]
    public async Task An_auth_setting_this_build_cannot_read_is_treated_as_none(string stored)
    {
        await PutAsync(AuthKey, stored);

        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        (await ConnectionAsync()).ShouldBe(ProviderConnection.Connected);
    }

    /// <summary>Infosec C-5: the next turn's result replaces a setting this build cannot read, even when it is an "ok".</summary>
    [Theory]
    [InlineData("{\"status\": 7}")]
    [InlineData("not json")]
    [InlineData("null")]
    public async Task The_next_result_overwrites_an_auth_setting_this_build_cannot_read(string stored)
    {
        await PutAsync(AuthKey, stored);
        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        await _settings.MarkAcceptedAsync(await ApprovedCredentialAsync(), TestContext.Current.CancellationToken);

        (await StoredStatusAsync()).ShouldBe("ok");
    }

    /// <summary>Infosec C-3: an unreadable auth setting is logged by its event id, and the stored text is not.</summary>
    [Fact]
    public async Task An_auth_setting_this_build_cannot_read_is_logged_without_its_value()
    {
        await PutAsync(AuthKey, "not json c3a9");

        await _settings.InitializeAsync(TestContext.Current.CancellationToken);

        _log.Lines.Where(line => line.Id == 1024).ShouldHaveSingleItem().Text.ShouldNotContain("c3a9");
    }

    /// <summary>Infosec C-3: the same for the git say-so.</summary>
    [Fact]
    public async Task A_git_say_so_this_build_cannot_read_is_logged_without_its_value()
    {
        await PutAsync(GitConsentKey, "not json 5b1d");

        await _settings.ResolveGitAsync(TestContext.Current.CancellationToken);

        _log.Lines.Where(line => line.Id == 1025).ShouldHaveSingleItem().Text.ShouldNotContain("5b1d");
    }

    private async Task<long> ApprovedCredentialAsync() => (await _settings.RecheckAsync(TestContext.Current.CancellationToken)).Credential;

    private async Task SaveAsync(string token) =>
        (await _settings.SaveCredentialAsync(_provider.Id, _provider.CredentialKind.Id, new SecretText(token), TestContext.Current.CancellationToken))
            .ShouldBe(new CredentialSaveResult(CredentialSaveOutcome.Saved));

    /// <summary>The token is removed and another put in its place outside Saffron, with a look at the keychain after each.</summary>
    private async Task PutBackOutsideSaffronAsync(string token)
    {
        _secrets.DeleteAsync(_provider.CredentialKind.Key, SecretPrompt.Never, CancellationToken.None).IsCompleted.ShouldBeTrue();
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
        _secrets.Put(_provider.CredentialKind.Key, token);
        await _settings.RefreshAsync(_provider.Id, mayPrompt: false, TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Holds the next <paramref name="count"/> looks at the keychain, each answer worked out when it is asked: a test waits
    /// on <see cref="HeldLook.Asked"/> and lets each go with <see cref="HeldLook.Release"/>, in the order it chooses.
    /// Looks after those are answered at once.
    /// </summary>
    private HeldLook[] HoldLooks(int count)
    {
        HeldLook[] looks = [.. Enumerable.Range(0, count).Select(_ => new HeldLook())];
        int next = 0;
        _secrets.HoldExists = () =>
        {
            // Called under the store's lock, so looks are numbered in the order the store answered them.
            if (next == count)
            {
                return null;
            }

            HeldLook look = looks[next++];
            look.Asked.SetResult();
            return look.Release.Task;
        };
        return looks;
    }

    private Task PutAsync(string key, string json) =>
        _sqlite.WriteAsync(new WriteCommand([new SetSetting(key, json, DateTimeOffset.UnixEpoch)], Flush: true), TestContext.Current.CancellationToken).AsTask();

    private async Task<ProviderConnection> ConnectionAsync() => (await CardAsync()).Connection;

    private async Task<ProviderCard> CardAsync()
    {
        await using IAsyncEnumerator<IReadOnlyList<ProviderCard>> cards = _settings.ObserveAsync(TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        (await cards.MoveNextAsync()).ShouldBeTrue();
        return cards.Current.ShouldHaveSingleItem();
    }

    /// <summary>What the next start would read: everything queued so far, committed.</summary>
    private async Task<string?> StoredStatusAsync()
    {
        await _sqlite.FlushAsync(TestContext.Current.CancellationToken);
        return await CommittedStatusAsync();
    }

    /// <summary>What is on disk now, with nothing flushed first: what a crash at this moment would leave.</summary>
    private async Task<string?> CommittedStatusAsync() =>
        await _sqlite.ReadSettingAsync(AuthKey, TestContext.Current.CancellationToken) is string json
            ? System.Text.Json.JsonElement.Parse(json).GetProperty("status").GetString()
            : null;

    private static bool IsAuth(WriteCommand command, string status) =>
        command.Ops.OfType<SetSetting>().Any(setting => setting.Key == AuthKey && setting.ValueJson?.Contains(status, StringComparison.Ordinal) == true);

    private sealed class HeldLook
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RecordingLogger : ILogger<ProviderSettingsService>
    {
        private readonly ConcurrentQueue<(int Id, string Text)> _lines = new();

        public IReadOnlyList<(int Id, string Text)> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue((eventId.Id, formatter(state, exception) + exception));
    }
}
