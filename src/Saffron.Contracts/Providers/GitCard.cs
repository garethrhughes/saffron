namespace Saffron.Contracts.Providers;

/// <summary>What Saffron found of git, for the Git line under the provider cards (feature 0004, sections 3.1 and 9.6; DQ-53).</summary>
public enum GitState { Ready, NotFound, NotSafe, Changed }

/// <summary>The Git line's answer (X2c-I2, amending the step-0 freeze).</summary>
/// <param name="Version">git's version as it reports it; null when it was not found or not run.</param>
public sealed record GitCard(GitState State, string? Version);
