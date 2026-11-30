using Saffron.Contracts.Common;
using Saffron.Core.Secrets;
using Saffron.Platform.Linux.Secrets;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Secrets;

/// <summary>
/// The store's own rules, with the library's calls behind an interface (feature brief 0001, section 5.2 and
/// AC-16). What the real library does on a real bus is checked by scripts/secrets/check-libsecret.sh.
/// </summary>
public sealed class LibsecretSecretStoreTests : IDisposable
{
    private static readonly SecretKey Key = new("some-kind", "default");
    private static readonly SessionBusEnvironment WithBus = new("unix:path=/tmp/a-private-bus", null);

    private readonly FakeSecretService _service = new();
    private readonly LibsecretSecretStore _store;

    public LibsecretSecretStoreTests() => _store = new LibsecretSecretStore(_service, WithBus, _ => false);

    public void Dispose() => _store.Dispose();

    [Fact]
    public async Task An_item_in_a_locked_collection_is_locked_and_not_missing_and_nothing_prompts()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;

        (await _store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.Locked));

        _service.Calls.ShouldBe(["search"]);
        _service.Prompts.ShouldBe(0);
    }

    [Fact]
    public async Task With_leave_to_prompt_a_dismissed_unlock_is_still_locked_and_not_missing()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;
        _service.PromptIsDismissed = true;

        (await _store.GetAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.Locked));

        _service.Calls.ShouldBe(["lookup", "search"]);
        _service.Prompts.ShouldBe(1);
    }

    [Fact]
    public async Task With_leave_to_prompt_an_answered_unlock_gives_the_value()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;

        SecretFound found = (await _store.GetAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBeOfType<SecretFound>();

        found.Value.Reveal().ShouldBe("a-value");
        _service.Prompts.ShouldBe(1);
    }

    [Theory]
    [InlineData(SecretPrompt.Never)]
    [InlineData(SecretPrompt.Allowed)]
    public async Task An_item_that_is_there_and_unlocked_is_found(SecretPrompt prompt)
    {
        _service.Items[Key] = "a-value";

        (await _store.GetAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBeOfType<SecretFound>().Value.Reveal().ShouldBe("a-value");
        _service.Prompts.ShouldBe(0);
    }

    [Theory]
    [InlineData(SecretPrompt.Never, false)]
    [InlineData(SecretPrompt.Allowed, false)]
    [InlineData(SecretPrompt.Never, true)]
    public async Task No_item_is_not_found_whether_or_not_the_collection_is_locked(SecretPrompt prompt, bool locked)
    {
        _service.Locked = locked;

        (await _store.GetAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBe(new SecretNotFound());
    }

    [Fact]
    public async Task Asking_whether_an_item_is_there_counts_matches_and_never_reads_the_value()
    {
        _service.Items[Key] = "a-value";

        (await _store.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresent());
        (await _store.ExistsAsync(new SecretKey("some-kind", "other"), SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretAbsent());

        _service.Calls.ShouldBe(["search", "search"]);
    }

    [Fact]
    public async Task Asking_whether_a_locked_item_is_there_says_locked_and_prompts_only_with_leave()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;

        (await _store.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresenceUnknown(SecretStoreProblem.Locked));
        _service.Prompts.ShouldBe(0);
        (await _store.ExistsAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresent());

        _service.Prompts.ShouldBe(1);
        _service.Calls.ShouldBe(["search", "unlock", "search"]);
    }

    [Fact]
    public async Task Asking_whether_an_item_is_there_reports_the_keychains_problems_like_any_other_call()
    {
        _service.Error = new NativeError("g-dbus-error-quark", 2);
        (await _store.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresenceUnknown(SecretStoreProblem.NoProvider));
        (await _store.ExistsAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresenceUnknown(SecretStoreProblem.NoProvider));

        using LibsecretSecretStore noBus = new(_service, new SessionBusEnvironment(null, null), _ => false);
        (await noBus.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresenceUnknown(SecretStoreProblem.NoSessionBus));
    }

    /// <summary>Nothing a call throws may leave the store's thread: an unhandled exception there would end the process.</summary>
    [Fact]
    public async Task A_surprise_from_the_library_is_a_failed_keychain_and_the_store_goes_on_working()
    {
        _service.Surprise = new InvalidOperationException("something nobody planned for");

        (await _store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.Failed));
        (await _store.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresenceUnknown(SecretStoreProblem.Failed));
        (await _store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Failed);
        (await _store.DeleteAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Failed);

        _service.Surprise = null;
        _service.Items[Key] = "a-value";
        (await _store.ExistsAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretPresent());
    }

    [Fact]
    public async Task With_no_session_bus_the_library_is_never_called()
    {
        using LibsecretSecretStore store = new(_service, new SessionBusEnvironment(null, "/run/user/4242"), _ => false);

        (await store.GetAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.NoSessionBus));
        (await store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.NoSessionBus);
        (await store.DeleteAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.NoSessionBus);

        _service.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("", "", false, false)]
    [InlineData(null, "/run/user/4242", false, false)]
    [InlineData(null, "/run/user/4242", true, true)]
    [InlineData("unix:path=/somewhere", null, false, true)]
    public async Task A_session_bus_is_an_address_or_the_socket_in_the_runtime_folder(string? address, string? runtime, bool socketExists, bool hasBus)
    {
        List<string> asked = [];
        using LibsecretSecretStore store = new(_service, new SessionBusEnvironment(address, runtime), path =>
        {
            asked.Add(path);
            return socketExists;
        });

        SecretReadResult result = await store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken);

        (result is not SecretUnavailable { Problem: SecretStoreProblem.NoSessionBus }).ShouldBe(hasBus);
        asked.ShouldBe(string.IsNullOrEmpty(address) && !string.IsNullOrEmpty(runtime) ? ["/run/user/4242/bus"] : []);
    }

    [Theory]
    [InlineData("g-dbus-error-quark", 2, SecretStoreProblem.NoProvider)]
    [InlineData("g-dbus-error-quark", 3, SecretStoreProblem.NoProvider)]
    [InlineData("secret-error", 2, SecretStoreProblem.Locked)]
    [InlineData("g-io-error-quark", 19, SecretStoreProblem.Locked)]
    [InlineData("g-io-error-quark", 0, SecretStoreProblem.Failed)]
    [InlineData("g-dbus-error-quark", 24, SecretStoreProblem.Failed)]
    [InlineData("something-new", 1, SecretStoreProblem.Failed)]
    public async Task An_error_of_the_library_maps_to_its_problem_for_every_operation(string domain, int code, SecretStoreProblem problem)
    {
        _service.Error = new NativeError(domain, code);

        (await _store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(problem));
        (await _store.GetAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(problem));
        (await _store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(problem);
        (await _store.DeleteAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(problem);
        _service.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_missing_library_is_reported_as_such()
    {
        _service.LibraryIsMissing = true;

        (await _store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.LibraryMissing));
        (await _store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.LibraryMissing);
        (await _store.DeleteAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.LibraryMissing);
    }

    [Fact]
    public async Task Storing_without_leave_to_prompt_in_a_locked_collection_says_locked_and_stores_nothing()
    {
        _service.Locked = true;

        (await _store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Locked);

        _service.Calls.ShouldBe(["is-locked"]);
        _service.Items.ShouldBeEmpty();
        _service.Prompts.ShouldBe(0);
    }

    [Fact]
    public async Task Storing_with_leave_to_prompt_unlocks_first_and_then_stores()
    {
        _service.Locked = true;

        (await _store.SetAsync(Key, new SecretText("a-value"), "Some label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);

        _service.Calls.ShouldBe(["unlock", "store"]);
        _service.Items[Key].ShouldBe("a-value");
        _service.Labels[Key].ShouldBe("Some label");
    }

    [Fact]
    public async Task Storing_when_the_unlock_prompt_is_dismissed_says_locked_and_stores_nothing()
    {
        _service.Locked = true;
        _service.PromptIsDismissed = true;

        (await _store.SetAsync(Key, new SecretText("a-value"), "label", SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Locked);

        _service.Items.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SecretPrompt.Never)]
    [InlineData(SecretPrompt.Allowed)]
    public async Task Deleting_removes_the_item_and_deleting_what_is_not_there_is_a_success(SecretPrompt prompt)
    {
        _service.Items[Key] = "a-value";

        (await _store.DeleteAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);
        _service.Items.ShouldBeEmpty();
        (await _store.DeleteAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.None);
    }

    [Fact]
    public async Task Deleting_a_locked_item_without_leave_to_prompt_says_locked_and_removes_nothing()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;

        (await _store.DeleteAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Locked);

        _service.Calls.ShouldBe(["search"]);
        _service.Items.ShouldContainKey(Key);
    }

    [Fact]
    public async Task Deleting_a_locked_item_whose_prompt_is_dismissed_says_locked_and_not_done()
    {
        _service.Items[Key] = "a-value";
        _service.Locked = true;
        _service.PromptIsDismissed = true;

        (await _store.DeleteAsync(Key, SecretPrompt.Allowed, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.Locked);

        _service.Items.ShouldContainKey(Key);
    }

    [Fact]
    public async Task A_call_that_is_cancelled_while_the_library_waits_is_cancelled_and_not_a_locked_keychain()
    {
        using CancellationTokenSource cancel = new();
        _service.Items[Key] = "a-value";
        _service.BlocksUntilCancelled = true;

        Task<SecretReadResult> waiting = _store.GetAsync(Key, SecretPrompt.Allowed, cancel.Token);
        await _service.Blocked.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        await cancel.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => waiting);
    }

    [Fact]
    public async Task Calls_run_on_the_stores_own_thread_and_never_on_the_callers()
    {
        _service.Items[Key] = "a-value";

        await _store.GetAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken);
        await _store.DeleteAsync(Key, SecretPrompt.Never, TestContext.Current.CancellationToken);

        _service.Threads.Distinct().ShouldHaveSingleItem().ShouldBe("Saffron secret store");
    }

    /// <summary>A Secret Service in memory with one collection that can be locked, and a prompt that unlocks it unless dismissed.</summary>
    private sealed class FakeSecretService : ISecretServiceClient
    {
        private readonly TaskCompletionSource _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Dictionary<SecretKey, string> Items { get; } = [];

        public Dictionary<SecretKey, string> Labels { get; } = [];

        public List<string> Calls { get; } = [];

        public List<string?> Threads { get; } = [];

        public bool Locked { get; set; }

        public bool PromptIsDismissed { get; set; }

        public int Prompts { get; private set; }

        public NativeError? Error { get; set; }

        public bool LibraryIsMissing { get; set; }

        public Exception? Surprise { get; set; }

        public bool BlocksUntilCancelled { get; set; }

        public Task Blocked => _blocked.Task;

        public NativeResult<string?> Lookup(SecretKey key, CancellationToken cancellationToken)
        {
            if (Enter<string?>("lookup", cancellationToken) is NativeResult<string?> failed)
            {
                return failed;
            }

            if (Locked && Items.ContainsKey(key) && !Prompt())
            {
                return NativeResult.Ok<string?>(null);
            }

            return NativeResult.Ok<string?>(Items.GetValueOrDefault(key));
        }

        public NativeResult<bool> Store(SecretKey key, string value, string label, CancellationToken cancellationToken)
        {
            if (Enter<bool>("store", cancellationToken) is NativeResult<bool> failed)
            {
                return failed;
            }

            if (Locked)
            {
                return NativeResult.Failed<bool>(new NativeError("secret-error", 2));
            }

            Items[key] = value;
            Labels[key] = label;
            return NativeResult.Ok<bool>(true);
        }

        public NativeResult<bool> Clear(SecretKey key, CancellationToken cancellationToken)
        {
            if (Enter<bool>("clear", cancellationToken) is NativeResult<bool> failed)
            {
                return failed;
            }

            if (Locked && Items.ContainsKey(key) && !Prompt())
            {
                return NativeResult.Ok<bool>(false);
            }

            return NativeResult.Ok<bool>(Items.Remove(key));
        }

        public NativeResult<MatchCounts> Search(SecretKey key, CancellationToken cancellationToken)
        {
            if (Enter<MatchCounts>("search", cancellationToken) is NativeResult<MatchCounts> failed)
            {
                return failed;
            }

            int matches = Items.ContainsKey(key) ? 1 : 0;
            return NativeResult.Ok<MatchCounts>(Locked ? new MatchCounts(0, matches) : new MatchCounts(matches, 0));
        }

        public NativeResult<bool> IsDefaultCollectionLocked(CancellationToken cancellationToken) =>
            Enter<bool>("is-locked", cancellationToken) ?? NativeResult.Ok<bool>(Locked);

        public NativeResult<bool> UnlockDefaultCollection(CancellationToken cancellationToken) =>
            Enter<bool>("unlock", cancellationToken) ?? NativeResult.Ok<bool>(!Locked || Prompt());

        /// <summary>The keychain's own prompt: it unlocks the collection unless the user dismisses it.</summary>
        private bool Prompt()
        {
            Prompts++;
            if (!PromptIsDismissed)
            {
                Locked = false;
            }

            return !Locked;
        }

        private NativeResult<T>? Enter<T>(string call, CancellationToken cancellationToken)
        {
            Calls.Add(call);
            Threads.Add(Thread.CurrentThread.Name);
            if (LibraryIsMissing)
            {
                throw new DllNotFoundException("libsecret-1.so.0");
            }

            if (Surprise is Exception surprise)
            {
                throw surprise;
            }

            if (BlocksUntilCancelled)
            {
                _blocked.TrySetResult();
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                return NativeResult.Failed<T>(new NativeError("g-io-error-quark", 19));
            }

            return Error is NativeError error ? NativeResult.Failed<T>(error) : null;
        }
    }
}
