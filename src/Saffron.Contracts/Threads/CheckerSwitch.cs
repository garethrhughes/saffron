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

    /// <summary>A yes that the user took back before it counted: it never did.</summary>
    TurnedOff,
}

/// <summary>The user's yes to a model that answers approvals for them.</summary>
/// <param name="Model">The one they were shown (<see cref="CheckerModelCard.Name"/>).</param>
/// <param name="Warned">They went on after the warning that it hasn't passed Saffron's test.</param>
public sealed record CheckerChoice(string Model, bool Warned)
{
    /// <summary>One of <see cref="CheckerExplanations"/>: the words over the switch as they pressed it. Never more than they were told.</summary>
    public int Explanation { get; init; }
}

/// <summary>
/// What the user had been told the switch does when they turned it on (feature 0056, AC-14). It is kept with their yes, and a thread does only what its own says: a new power of the
/// approving agent's takes a new number, once the words over the switch say it.
/// </summary>
public static class CheckerExplanations
{
    /// <summary>That a model answers. Also what is not recorded, as for every thread from before this was kept.</summary>
    public const int AnswersForYou = 0;

    /// <summary>And that reading, known builds and tests, and the project's accepted commands run without being looked at.</summary>
    public const int RunsUnasked = 1;

    /// <summary>What the words say now.</summary>
    public const int Current = RunsUnasked;
}

/// <summary>The checker's switch in a thread, or in a new one before it starts (feature 0046, AC-1 and AC-2).</summary>
/// <param name="Provider">Whom the commands and messages are sent to, by name.</param>
/// <param name="Now">The model a press of the switch says yes to; null when none is set.</param>
public sealed record CheckerSwitch(string Provider, CheckerModelCard? Now)
{
    public bool IsOn { get; init; }

    /// <summary>While on: the user said yes to a model that hasn't passed Saffron's test.</summary>
    public bool IsUntested { get; init; }

    /// <summary>While on: the model there is now doesn't answer, so each request is the user's: they haven't said yes to it as it is, or it has failed Saffron's test, when no yes helps.</summary>
    public bool NeedsYes { get; init; }

    /// <summary>
    /// While on: it was turned on under words that didn't say that some commands run without being looked at (feature 0056, AC-14), so none does, and each still goes to the model.
    /// Turning it on again changes that.
    /// </summary>
    public bool LooksAtEverything { get; init; }

    /// <summary>It was turned off, which couldn't be saved: it is on again once Saffron was closed.</summary>
    public bool OffNotSaved { get; init; }

    /// <summary>Commands reach the user's package registries (Settings, Sandbox), so one that needs the network has them besides the sites it names.</summary>
    public bool Registries { get; init; }
}
