using System.Runtime.CompilerServices;

namespace Saffron.Platform.Linux.Corrections;

/// <summary>
/// A mapper addition runs every time its property changes, but a signal or a controller must be attached to a
/// native widget once. This remembers which widgets a correction has already claimed, without keeping them
/// alive. Not a gap itself: it goes when the last correction that uses it does.
/// </summary>
public sealed class OncePerInstance<T>
    where T : class
{
    private static readonly object Claimed = new();

    private readonly ConditionalWeakTable<T, object> _claimed = [];

    /// <summary>True the first time <paramref name="instance"/> is seen, false ever after.</summary>
    public bool TryClaim(T instance) => _claimed.TryAdd(instance, Claimed);
}
