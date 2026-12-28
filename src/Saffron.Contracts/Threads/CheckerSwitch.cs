using Saffron.Contracts.Providers;

namespace Saffron.Contracts.Threads;

/// <summary>What became of a turn of the checker's switch (feature 0046, AC-1).</summary>
public enum CheckerSwitchResult
{
    Done,

    /// <summary>The thread is gone, or its provider has no model that can answer.</summary>
    NotOffered,

    /// <summary>The model hasn't passed Saffron's test: the user has to be warned first.</summary>
    NeedsWarning,

    ModelFailed,

    /// <summary>The model isn't the one the user was shown any more: nothing changed.</summary>
    ModelChanged,

    /// <summary>The database refused it. Turned off, it is off until Saffron closes; turned on, it isn't on.</summary>
    NotSaved,
}

/// <summary>The user's yes to a model that answers approvals for them.</summary>
/// <param name="Model">The one they were shown (<see cref="CheckerModelCard.Name"/>).</param>
/// <param name="Warned">They went on after the warning that it hasn't passed Saffron's test.</param>
public sealed record CheckerChoice(string Model, bool Warned);

/// <summary>The checker's switch in a thread, or in a new one before it starts (feature 0046, AC-1 and AC-2).</summary>
/// <param name="Provider">Whom the commands and messages are sent to, by name.</param>
/// <param name="Now">The model a press of the switch says yes to; null when none is set.</param>
public sealed record CheckerSwitch(string Provider, CheckerModelCard? Now)
{
    public bool IsOn { get; init; }

    /// <summary>While on: the user said yes to a model that hasn't passed Saffron's test.</summary>
    public bool IsUntested { get; init; }

    /// <summary>While on: the model they said yes to isn't the one that would answer now, so each request is theirs until they say yes to <see cref="Now"/>.</summary>
    public bool NeedsYes { get; init; }

    /// <summary>It was turned off, which couldn't be saved: it is on again once Saffron was closed.</summary>
    public bool OffNotSaved { get; init; }
}
