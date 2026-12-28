namespace Saffron.Contracts.Providers;

/// <summary>What Saffron's test says of a model that is to answer approvals (feature 0046; ADR 0086, point 11).</summary>
public enum CheckerStanding
{
    /// <summary>It can be used after a warning, and is never a default.</summary>
    Untested,

    Passed,

    /// <summary>It can't be chosen, and no answer of its counts.</summary>
    Failed,
}

/// <summary>A model that could answer approvals, with what is known of it.</summary>
/// <param name="Alias">As the provider lists it.</param>
/// <param name="Model">The exact model; null when it isn't known.</param>
/// <param name="TestedOn">When it passed or failed; null for one that wasn't tested.</param>
/// <param name="Note">What is known of a model without a full test, as the end of "It …"; null when nothing is. It comes from the adapter.</param>
public sealed record CheckerModelCard(string Alias, string? Model, CheckerStanding Standing, DateOnly? TestedOn = null, string? Note = null)
{
    /// <summary>The exact name, or the provider's own for it.</summary>
    public string Name => Model ?? Alias;
}

/// <summary>Which model answers approvals at a provider.</summary>
/// <param name="Chosen">The alias of the one that answers now; null when there is none, so that no thread can turn it on.</param>
public sealed record CheckerCard(IReadOnlyList<CheckerModelCard> Models, string? Chosen)
{
    public CheckerModelCard? Current => Models.FirstOrDefault(model => model.Alias == Chosen);
}

/// <summary>What became of a choice of the model that answers approvals.</summary>
public enum CheckerModelChange
{
    Set,

    /// <summary>The provider doesn't list it, or can't answer approvals at all.</summary>
    NotOffered,

    /// <summary>It hasn't passed Saffron's test: the user has to be warned first.</summary>
    NeedsWarning,

    /// <summary>It was tested and failed, so it can't be chosen.</summary>
    Failed,

    /// <summary>The database refused it: the choice is as it was.</summary>
    NotSaved,
}
