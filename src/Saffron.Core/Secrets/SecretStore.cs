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

/// <summary>The system keychain (ADR 0007). There is no other place a secret is kept, and no fallback.</summary>
public interface ISecretStore
{
    Task<SecretReadResult> GetAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);

    /// <summary>Returns <see cref="SecretStoreProblem.None"/> when stored. There is no other place it can be stored.</summary>
    Task<SecretStoreProblem> SetAsync(SecretKey key, SecretText value, string label, SecretPrompt prompt, CancellationToken cancellationToken);

    /// <summary>Deleting an item that does not exist is a success.</summary>
    Task<SecretStoreProblem> DeleteAsync(SecretKey key, SecretPrompt prompt, CancellationToken cancellationToken);
}
