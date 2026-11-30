using System.Collections.Concurrent;
using Saffron.Contracts.Common;
using Saffron.Core.Secrets;

namespace Saffron.Platform.Linux.Secrets;

/// <summary>The two variables that say where the session bus is, captured by the head at start-up.</summary>
/// <param name="SessionBusAddress"><c>DBUS_SESSION_BUS_ADDRESS</c>, or null when it is not set.</param>
/// <param name="RuntimeDirectory"><c>XDG_RUNTIME_DIR</c>, or null when it is not set.</param>
public sealed record SessionBusEnvironment(string? SessionBusAddress, string? RuntimeDirectory)
{
    public const string AddressVariable = "DBUS_SESSION_BUS_ADDRESS";
    public const string RuntimeDirectoryVariable = "XDG_RUNTIME_DIR";

    private const string BusSocketName = "bus";

    /// <summary>The socket a systemd user session listens on when the address variable is not set.</summary>
    public string? DefaultBusSocket => string.IsNullOrEmpty(RuntimeDirectory) ? null : Path.Combine(RuntimeDirectory, BusSocketName);
}

/// <summary>
/// The Linux keychain: the Secret Service through libsecret (ADR 0007 as amended after spike S5; feature brief
/// 0001, section 5.2). No file is written in any case, and there is no fallback store.
///
/// Two things the library does not do for the caller are done here. It checks for a session bus before any
/// call, because with a display and no bus GDBus would try to start one. And it never takes "nothing found"
/// at face value: a lookup in a locked collection returns nothing, so the store asks for locked matches and
/// answers Locked, not NotFound. Without leave to prompt it looks before it reads, so the keychain's unlock
/// prompt is never shown by something the user did not just do.
///
/// Calls run one at a time on a thread of the store's own: they block while a prompt is open.
/// Tested against gnome-keyring only; KWallet as the provider is untested.
/// </summary>
public sealed class LibsecretSecretStore : ISecretStore, IDisposable
{
    private const string DBusErrorDomain = "g-dbus-error-quark";
    private const string IoErrorDomain = "g-io-error-quark";
    private const string SecretErrorDomain = "secret-error";
    private const int DBusServiceUnknown = 2;
    private const int DBusNameHasNoOwner = 3;
    private const int IoCancelled = 19;
    private const int SecretIsLocked = 2;

    private readonly ISecretServiceClient _client;
    private readonly SessionBusEnvironment _bus;
    private readonly Func<string, bool> _socketExists;
    private readonly BlockingCollection<Action> _work = [];
    private readonly Thread _worker;

    public LibsecretSecretStore(SessionBusEnvironment bus)
        : this(new LibsecretClient(), bus, File.Exists)
    {
    }

    public LibsecretSecretStore(ISecretServiceClient client, SessionBusEnvironment bus, Func<string, bool> socketExists)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(socketExists);
        _client = client;
        _bus = bus;
        _socketExists = socketExists;
        _worker = new Thread(Work) { IsBackground = true, Name = "Saffron secret store" };
        _worker.Start();
    }

    public Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) => Run<SecretPresence>(
        () =>
        {
            if (prompt == SecretPrompt.Allowed)
            {
                // The user asked for the keychain to be unlocked: the service is asked, and may show its prompt.
                NativeResult<bool> unlocked = _client.UnlockDefaultCollection(cancellationToken);
                if (unlocked.Error is NativeError unlockError)
                {
                    return new SecretPresenceUnknown(Problem(unlockError, cancellationToken));
                }
            }

            // A search counts the matches and reads no value.
            NativeResult<MatchCounts> matches = _client.Search(key, cancellationToken);
            if (matches.Error is NativeError error)
            {
                return new SecretPresenceUnknown(Problem(error, cancellationToken));
            }

            if (matches.Value.Unlocked > 0)
            {
                return new SecretPresent();
            }

            return matches.Value.Locked > 0 ? new SecretPresenceUnknown(SecretStoreProblem.Locked) : new SecretAbsent();
        },
        problem => new SecretPresenceUnknown(problem),
        cancellationToken);

    public Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) => Run<SecretReadResult>(
        () =>
        {
            if (prompt == SecretPrompt.Never)
            {
                // Look first: a lookup would unlock a locked match, and that shows a prompt.
                NativeResult<MatchCounts> matches = _client.Search(key, cancellationToken);
                if (matches.Error is NativeError searchError)
                {
                    return new SecretUnavailable(Problem(searchError, cancellationToken));
                }

                if (matches.Value.Unlocked == 0)
                {
                    return matches.Value.Locked > 0 ? new SecretUnavailable(SecretStoreProblem.Locked) : new SecretNotFound();
                }
            }

            NativeResult<string?> found = _client.Lookup(key, cancellationToken);
            if (found.Error is NativeError lookupError)
            {
                return new SecretUnavailable(Problem(lookupError, cancellationToken));
            }

            if (found.Value is string value)
            {
                return new SecretFound(new SecretText(value));
            }

            // Nothing came back. That is also what a locked collection gives when its prompt was dismissed.
            NativeResult<MatchCounts> left = _client.Search(key, cancellationToken);
            if (left.Error is NativeError error)
            {
                return new SecretUnavailable(Problem(error, cancellationToken));
            }

            return left.Value.Locked > 0 ? new SecretUnavailable(SecretStoreProblem.Locked) : new SecretNotFound();
        },
        problem => new SecretUnavailable(problem),
        cancellationToken);

    public Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(label);
        return Run(
            () =>
            {
                // Storing does not unlock: in a locked collection it fails. With leave to prompt the service is
                // asked to unlock first; without it the store says Locked and shows nothing.
                NativeResult<bool> usable = prompt == SecretPrompt.Allowed ? _client.UnlockDefaultCollection(cancellationToken) : Inverted(_client.IsDefaultCollectionLocked(cancellationToken));
                if (usable.Error is NativeError unlockError)
                {
                    return Problem(unlockError, cancellationToken);
                }

                if (!usable.Value)
                {
                    return SecretStoreProblem.Locked;
                }

                NativeResult<bool> stored = _client.Store(key, value.Reveal(), label, cancellationToken);
                if (stored.Error is NativeError storeError)
                {
                    return Problem(storeError, cancellationToken);
                }

                return stored.Value ? SecretStoreProblem.None : SecretStoreProblem.Failed;
            },
            problem => problem,
            cancellationToken);
    }

    public Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken) => Run(
        () =>
        {
            if (prompt == SecretPrompt.Never)
            {
                NativeResult<MatchCounts> matches = _client.Search(key, cancellationToken);
                if (matches.Error is NativeError searchError)
                {
                    return Problem(searchError, cancellationToken);
                }

                if (matches.Value.Locked > 0)
                {
                    return SecretStoreProblem.Locked;
                }

                if (matches.Value.Unlocked == 0)
                {
                    // Deleting an item that does not exist is a success.
                    return SecretStoreProblem.None;
                }
            }

            NativeResult<bool> cleared = _client.Clear(key, cancellationToken);
            if (cleared.Error is NativeError clearError)
            {
                return Problem(clearError, cancellationToken);
            }

            // "Nothing removed" is also what a locked match gives when its prompt was dismissed.
            NativeResult<MatchCounts> left = _client.Search(key, cancellationToken);
            if (left.Error is NativeError error)
            {
                return Problem(error, cancellationToken);
            }

            if (left.Value.Locked > 0)
            {
                return SecretStoreProblem.Locked;
            }

            return left.Value.Unlocked > 0 ? SecretStoreProblem.Failed : SecretStoreProblem.None;
        },
        problem => problem,
        cancellationToken);

    public void Dispose()
    {
        _work.CompleteAdding();
        _worker.Join();
        _work.Dispose();
    }

    /// <summary>Which problem an error of the library is. A cancelled call is the caller's cancellation, or else a prompt the user dismissed.</summary>
    private static SecretStoreProblem Problem(NativeError error, CancellationToken cancellationToken)
    {
        if (error is { Domain: IoErrorDomain, Code: IoCancelled })
        {
            cancellationToken.ThrowIfCancellationRequested();
            return SecretStoreProblem.Locked;
        }

        return error switch
        {
            { Domain: DBusErrorDomain, Code: DBusServiceUnknown or DBusNameHasNoOwner } => SecretStoreProblem.NoProvider,
            { Domain: SecretErrorDomain, Code: SecretIsLocked } => SecretStoreProblem.Locked,
            _ => SecretStoreProblem.Failed,
        };
    }

    private static NativeResult<bool> Inverted(NativeResult<bool> result) => result.Error is null ? NativeResult.Ok<bool>(!result.Value) : result;

    /// <summary>Is there a session bus to talk to? Checked before every call, and libsecret is not called without one.</summary>
    private bool HasSessionBus() =>
        !string.IsNullOrEmpty(_bus.SessionBusAddress) || (_bus.DefaultBusSocket is string socket && _socketExists(socket));

    private Task<T> Run<T>(Func<T> call, Func<SecretStoreProblem, T> unavailable, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        if (!HasSessionBus())
        {
            return Task.FromResult(unavailable(SecretStoreProblem.NoSessionBus));
        }

        TaskCompletionSource<T> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try
            {
                done.TrySetResult(call());
            }
            catch (DllNotFoundException)
            {
                done.TrySetResult(unavailable(SecretStoreProblem.LibraryMissing));
            }
            catch (EntryPointNotFoundException)
            {
                done.TrySetResult(unavailable(SecretStoreProblem.LibraryMissing));
            }
            catch (OperationCanceledException cancelled)
            {
                done.TrySetCanceled(cancelled.CancellationToken);
            }
#pragma warning disable CA1031 // Nothing thrown by a call may leave this thread: an unhandled exception here would end the process, at a moment when a token may be in its memory. Whatever it was, the keychain could not be used.
            catch (Exception)
#pragma warning restore CA1031
            {
                done.TrySetResult(unavailable(SecretStoreProblem.Failed));
            }
        }, CancellationToken.None);
        return done.Task;
    }

    private void Work()
    {
        foreach (Action call in _work.GetConsumingEnumerable())
        {
            call();
        }
    }
}
