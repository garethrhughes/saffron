using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Core.Git;

namespace Saffron.Core.Providers;

/// <summary>
/// What the provider's settings held at one moment, as far as a queue held by them could be waiting on it (feature 0037, AC-4). Two
/// that are equal would answer a thread's start the same way.
/// </summary>
/// <param name="Git">The check a worktree thread needs is made with git, so another git may let it be made.</param>
internal sealed record QueueGate(SendBlock Block, RuntimePin? Pin, RuntimeTrust Trust, string? Code, bool PreflightDue, bool IsolationChecked, GitAvailability Git);
