using Saffron.Core.Providers;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// Which program the live run may use (feature 0046, AC-20): a version the adapter is tested with, or one a person named exactly, whose preflight
/// passed whole. The app lets its user allow an unexpected file; nobody does so here.
/// </summary>
internal static class LiveRuntime
{
    public const string AcceptVariable = "SAFFRON_LIVE_ACCEPT_VERSION";

    /// <summary>Why the run may not use it, in a line to show; null when it may.</summary>
    /// <param name="accepted">The version a person named, or null. It is held against what the program says of itself, never against its file's name.</param>
    public static async Task<string?> RefusalAsync(
        RuntimePin pin, bool tested, string? accepted, Func<RuntimePin, CancellationToken, Task<PreflightResult>> preflight, CancellationToken cancellationToken)
    {
        if (tested)
        {
            return null;
        }

        if (!string.Equals(accepted, pin.Version, StringComparison.Ordinal))
        {
            return $"{pin.Version} is not a tested version. To use it all the same, name it: {AcceptVariable}={pin.Version}";
        }

        PreflightResult result = await preflight(pin, cancellationToken);
        return result is { Passed: true, Code: null, Stray: null, WorktreeIsolationChecked: true }
            ? null
            : $"{pin.Version} did not pass the whole preflight: {result.Code ?? "its worktree part did not run"}";
    }

    public static bool IsSame(RuntimePin pin, string agreedSha256) => pin.Sha256 is { Length: > 0 } hash && string.Equals(hash, agreedSha256, StringComparison.Ordinal);
}
