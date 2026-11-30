using Saffron.Core.Secrets;

namespace Saffron.Platform.Linux.Secrets;

/// <summary>A <c>GError</c> as the library reported it: its domain's name and its code. Never its message, which may name an item.</summary>
public readonly record struct NativeError(string Domain, int Code);

/// <summary>What a call to the Secret Service gave: a value, or the error it ended with.</summary>
public readonly record struct NativeResult<T>(T Value, NativeError? Error);

public static class NativeResult
{
    public static NativeResult<T> Ok<T>(T value) => new(value, null);

    public static NativeResult<T> Failed<T>(NativeError error) => new(default!, error);
}

/// <summary>How many items matched a key, and how many of them the service would not hand over without an unlock.</summary>
public readonly record struct MatchCounts(int Unlocked, int Locked);

/// <summary>
/// The calls <see cref="LibsecretSecretStore"/> makes to the Secret Service, one for one with libsecret's.
/// The store's own rules (when a call may prompt, what a locked match means) are tested against a fake of
/// this; the real one is exercised by <c>scripts/secrets/check-libsecret.sh</c> on a private bus.
/// Each call blocks, and may throw <see cref="DllNotFoundException"/> when the library is not installed.
/// </summary>
public interface ISecretServiceClient
{
    /// <summary>The stored value, or null when the service handed nothing over. Unlocks a locked match first, showing the keychain's prompt.</summary>
    NativeResult<string?> Lookup(SecretKey key, CancellationToken cancellationToken);

    /// <summary>Stores the value in the default collection. Does not unlock it.</summary>
    NativeResult<bool> Store(SecretKey key, string value, string label, CancellationToken cancellationToken);

    /// <summary>Removes the matching items; false when none was removed. May show the keychain's prompt for a locked match.</summary>
    NativeResult<bool> Clear(SecretKey key, CancellationToken cancellationToken);

    /// <summary>Counts the matches without unlocking anything and without reading a value. Never prompts.</summary>
    NativeResult<MatchCounts> Search(SecretKey key, CancellationToken cancellationToken);

    /// <summary>Whether the default collection is locked. Never prompts.</summary>
    NativeResult<bool> IsDefaultCollectionLocked(CancellationToken cancellationToken);

    /// <summary>Asks the service to unlock the default collection, showing the keychain's prompt if it is locked. True when it is unlocked afterwards.</summary>
    NativeResult<bool> UnlockDefaultCollection(CancellationToken cancellationToken);
}
