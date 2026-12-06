namespace Saffron.Contracts.Providers;

/// <summary>
/// What Saffron found of git, for the Git row of the provider card (feature 0004, sections 3.1 and 9.6; DQ-53). Unconfirmed:
/// older than <see cref="Workspace.GitRequirements.Floor"/>, or a version Saffron cannot read; it runs once the user says
/// "Use this git anyway" (R-051).
/// </summary>
public enum GitState
{
    Ready,
    NotFound,
    NotSafe,
    Changed,
    Unconfirmed,

    /// <summary>Refused: the git found is a script, not a program (delta 2026-12-07, Providers).</summary>
    Script,

    /// <summary>Refused: the git found didn't answer with its version at all (delta 2026-12-07, Providers).</summary>
    NoVersion,
}

/// <summary>The Git row's answer (X2c-I2, amending the step-0 freeze).</summary>
/// <param name="Version">git's version as it reports it; null when it was not found or not run.</param>
/// <param name="Path">
/// Where git was found on PATH, home folder as <c>~</c>; null when nothing was found (DQ-53). The card is the only
/// place it is shown, and it is never logged.
/// </param>
/// <param name="ChosenAnyway">Ready, and older or unreadable: it runs because the user chose it (R-051).</param>
public sealed record GitCard(GitState State, string? Version, string? Path = null, bool ChosenAnyway = false);
