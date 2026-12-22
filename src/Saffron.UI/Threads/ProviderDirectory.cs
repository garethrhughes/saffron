using Saffron.Contracts.Providers;
using Saffron.UI.Infrastructure;

namespace Saffron.UI.Threads;

/// <summary>
/// The provider cards as the engine last sent them, read once for the whole window. The Providers page draws
/// them; sentences elsewhere take the default provider's names from here.
/// </summary>
public sealed class ProviderDirectory(IProviderSettings settings, IUiDispatcher ui) : IDisposable
{
    private Subscription? _subscription;

    /// <summary>Raised on the UI thread after <see cref="Cards"/> changed.</summary>
    public event Action? Changed;

    public IProviderSettings Settings { get; } = settings;

    public IReadOnlyList<ProviderCard> Cards { get; private set; } = [];

    /// <summary>The default provider's card, whose <see cref="Words"/> these are; null before the first read.</summary>
    public ProviderCard? Default { get; private set; }

    public ProviderWords Words { get; private set; } = ProviderWords.Unknown;

    public void Activate() => _subscription ??= Subscription.Start(Settings.ObserveAsync, ui, Apply);

    public void Apply(IReadOnlyList<ProviderCard> cards)
    {
        Cards = cards;
        ProviderCard? card = cards.FirstOrDefault(candidate => candidate.IsDefault) ?? (cards.Count > 0 ? cards[0] : null);
        Default = card;
        Words = card is null
            ? ProviderWords.Unknown
            : new ProviderWords(
                card.Name, card.Credential.Label, card.Runtime?.Name ?? ProviderWords.Unknown.Runtime, card.Runtime?.Version, card.ModelFamily,
                card.AccountName ?? card.Name);
        Changed?.Invoke();
    }

    public void Dispose() => _subscription?.Dispose();
}
