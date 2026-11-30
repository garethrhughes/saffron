using Saffron.Contracts.Common;

namespace Saffron.Core.Secrets;

/// <summary>Maps to the keychain attributes service=saffron, kind, id (ADR 0007).</summary>
public readonly record struct SecretKey(string Kind, string Id);

/// <summary>Whether an operation may make the keychain show its own unlock prompt. Only something the user just did may.</summary>
public enum SecretPrompt { Never, Allowed }

public abstract record SecretReadResult;

public sealed record SecretFound(SecretText Value) : SecretReadResult;

/// <summary>The keychain answered, and it has no such item. Never returned for a locked keychain.</summary>
public sealed record SecretNotFound : SecretReadResult;

public sealed record SecretUnavailable(SecretStoreProblem Problem) : SecretReadResult;

/// <summary>Whether an item is in the keychain, learnt without its value being read.</summary>
public abstract record SecretPresence;

public sealed record SecretPresent : SecretPresence;

/// <summary>The keychain answered, and it has no such item. Never returned for a locked keychain.</summary>
public sealed record SecretAbsent : SecretPresence;

public sealed record SecretPresenceUnknown(SecretStoreProblem Problem) : SecretPresence;

/// <summary>The system keychain (ADR 0007). There is no other place a secret is kept, and no fallback.</summary>
public interface ISecretStore
{
    /// <summary>
    /// Whether the item is there. The value is not asked for and does not enter this process: everything that
    /// only needs to know that a credential is stored (a card, a composer's block) asks this, and only the
    /// spawn of a turn reads the value.
    /// </summary>
    Task<SecretPresence> ExistsAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);

    Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);

    /// <summary>Returns <see cref="SecretStoreProblem.None"/> when stored. There is no other place it can be stored.</summary>
    Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken);

    /// <summary>Deleting an item that does not exist is a success.</summary>
    Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);
}
