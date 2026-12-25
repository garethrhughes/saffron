using Saffron.Contracts.Common;
using Saffron.Core.Secrets;

namespace Saffron.Engine.Testing;

/// <summary>
/// A keychain that lives in the test's memory, with the three outcomes of the real one: found, not found, and
/// unavailable with a reason. Set <see cref="Problem"/> to take it away.
/// </summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<SecretKey, string> _items = [];
    private readonly List<SecretPrompt> _prompts = [];

    /// <summary>Anything but <see cref="SecretStoreProblem.None"/> makes every call fail with it.</summary>
    public SecretStoreProblem Problem { get; set; }

    /// <summary>When set, a call that may prompt unlocks a locked store, as a user answering the prompt would.</summary>
    public bool UnlocksWhenPrompted { get; set; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>Whether each call so far was allowed to prompt, in order.</summary>
    public IReadOnlyList<SecretPrompt> Prompts
    {
        get
        {
            lock (_gate)
            {
                return [.. _prompts];
            }
        }
    }

    /// <summary>What each value that was stored is called in the keychain's own list, in order.</summary>
    public List<string> Labels { get; } = [];

    /// <summary>Called once a value is stored, before the call returns: a test can act at the moment the keychain has taken it.</summary>
    public Action? AfterSet { get; set; }

    /// <summary>What a value that is stored is answered with, in place of success, and whether the keychain has it all the same; null to take it.</summary>
    public Func<SecretKey, (SecretStoreProblem Problem, bool HasIt)?>? AnswerSet { get; set; }

    /// <summary>Called once a value is removed, before the call returns: a test can act at the moment the keychain has let it go.</summary>
    public Action? AfterDelete { get; set; }

    public void Put(SecretKey key, string value)
    {
        lock (_gate)
        {
            _items[key] = value;
        }
    }

    public string? Peek(SecretKey key)
    {
        lock (_gate)
        {
            return _items.GetValueOrDefault(key);
        }
    }

    /// <summary>
    /// Called as each look (<see cref="ExistsAsync"/>) is answered. A task returned holds that answer, as it was worked out
    /// then, until the task completes: a test can let looks finish in another order than they were asked in.
    /// </summary>
    public Func<Task?>? HoldExists { get; set; }

    public Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        SecretPresence answer;
        Task? hold;
        lock (_gate)
        {
            answer = Unavailable(prompt) is SecretStoreProblem problem
                ? new SecretPresenceUnknown(problem)
                : _items.ContainsKey(key) ? new SecretPresent() : new SecretAbsent();
            hold = HoldExists?.Invoke();
        }

        return hold is null ? Task.FromResult(answer) : AnswerOnceReleasedAsync(hold, answer);
    }

    private static async Task<SecretPresence> AnswerOnceReleasedAsync(Task hold, SecretPresence answer)
    {
        await hold.ConfigureAwait(false);
        return answer;
    }

    /// <summary>Called as a value is given, before the call returns: a test can act while it is on its way.</summary>
    public Func<Task>? AfterRead { get; set; }

    /// <summary>How many times a value was asked for. Asking whether an item exists does not count.</summary>
    public int Reads { get; private set; }

    public async Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        SecretReadResult read;
        lock (_gate)
        {
            Reads++;
            read = Unavailable(prompt) is SecretStoreProblem problem ? new SecretUnavailable(problem)
                : _items.TryGetValue(key, out string? value) ? new SecretFound(new SecretText(value)) : new SecretNotFound();
        }

        if (AfterRead is Func<Task> after)
        {
            await after().ConfigureAwait(false);
        }

        return read;
    }

    /// <summary>
    /// Waited for before a value is stored and again once it is, as with a prompt that stays open; told which, and the call's own token. What it throws, the call throws: a
    /// cancelled one can have stored the value or not, as with the real keychain.
    /// </summary>
    public Func<bool, CancellationToken, Task>? Setting { get; set; }

    public async Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        Func<bool, CancellationToken, Task>? setting = Setting;
        if (setting is not null)
        {
            await setting(false, cancellationToken).ConfigureAwait(false);
        }

        SecretStoreProblem problem = Store(key, value, label, prompt);
        if (setting is not null)
        {
            await setting(true, cancellationToken).ConfigureAwait(false);
        }

        return problem;
    }

    private SecretStoreProblem Store(SecretKey key, SecretText value, string label, SecretPrompt prompt)
    {
        lock (_gate)
        {
            if (Unavailable(prompt) is SecretStoreProblem problem)
            {
                return problem;
            }

            (SecretStoreProblem Problem, bool HasIt)? answer = AnswerSet?.Invoke(key);
            if (answer is { HasIt: false })
            {
                return answer.Value.Problem;
            }

            Labels.Add(label);
            _items[key] = value.Reveal();
            AfterSet?.Invoke();
            return answer?.Problem ?? SecretStoreProblem.None;
        }
    }

    /// <summary>As the Linux keychain does, a locked one that has no such item says that it is gone: it knows what it has, and not what is in it.</summary>
    public Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (Unavailable(prompt) is SecretStoreProblem problem)
            {
                return Task.FromResult(problem == SecretStoreProblem.Locked && !_items.ContainsKey(key) ? SecretStoreProblem.None : problem);
            }

            _items.Remove(key);
            AfterDelete?.Invoke();
            return Task.FromResult(SecretStoreProblem.None);
        }
    }

    private SecretStoreProblem? Unavailable(SecretPrompt prompt)
    {
        _prompts.Add(prompt);
        if (Problem == SecretStoreProblem.Locked && prompt == SecretPrompt.Allowed && UnlocksWhenPrompted)
        {
            Problem = SecretStoreProblem.None;
        }

        return Problem == SecretStoreProblem.None ? null : Problem;
    }
}
