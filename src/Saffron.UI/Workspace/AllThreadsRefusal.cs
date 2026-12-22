using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;

namespace Saffron.UI.Workspace;

/// <summary>
/// Why a row's Retry or Start now did nothing (feature 0037, AC-12). One the provider's card can show goes once the card has shown it
/// and shows it no longer. The card may arrive after the refusal, so a card that has not shown the cause yet says nothing about it.
/// </summary>
internal sealed class AllThreadsRefusal(string sentence, SendBlock block)
{
    private readonly ProviderConnection? _cause = block switch
    {
        SendBlock.SecretStoreUnavailable => ProviderConnection.SecretStoreUnavailable,
        SendBlock.SecretStoreLocked => ProviderConnection.SecretStoreLocked,
        SendBlock.CredentialMissing => ProviderConnection.NotConnected,
        SendBlock.CredentialRejected => ProviderConnection.CredentialRejected,
        SendBlock.RuntimeMissing => ProviderConnection.RuntimeMissing,
        SendBlock.RuntimeNotTrusted => ProviderConnection.RuntimeNotTrusted,
        _ => null,
    };

    private bool _shown;

    public string Sentence { get; } = sentence;

    /// <summary>Reads the provider's card as it now is: true once it shows the cause gone.</summary>
    public bool IsGoneIn(ProviderCard? card)
    {
        if (_cause is not { } cause || card is null)
        {
            return false;
        }

        _shown |= card.Connection == cause;
        return _shown && card.Connection != cause && CheckedAt(card.Connection) >= CheckedAt(cause);
    }

    // A card shows only the first thing that is wrong, in this order: a locked keychain says nothing of the program behind it.
    private static int CheckedAt(ProviderConnection connection) => connection switch
    {
        ProviderConnection.SecretStoreUnavailable or ProviderConnection.SecretStoreLocked => 0,
        ProviderConnection.NotConnected or ProviderConnection.CredentialRejected => 1,
        ProviderConnection.RuntimeMissing or ProviderConnection.RuntimeNotTrusted => 2,
        _ => 3,
    };
}
