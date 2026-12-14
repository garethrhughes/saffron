using Xunit.v3;

namespace Saffron.Testing;

/// <summary>What a <see cref="HostOnlyAttribute"/> test needs that Saffron's command sandbox does not give it.</summary>
public enum HostNeed
{
    /// <summary>
    /// A Unix socket (the bridge and hub, the peer reader), which the sandbox refused until ADR 0067; such a test is kept on the
    /// host until it is shown to run inside.
    /// </summary>
    UnixSocket,

    /// <summary>bwrap's namespaces and the network (the sandbox probes), which the sandbox withholds.</summary>
    BwrapAndNetwork,

    /// <summary>The real git, which Saffron refuses where its files are not root's, as they are not in the sandbox's user namespace.</summary>
    RealGit,

    /// <summary>The host's own file owners and groups (a folder's uid, a supplementary group), which the sandbox's user namespace maps away.</summary>
    HostUsersAndGroups,
}

/// <summary>
/// Feature 0016, AC-15: the test needs the host, so the sandboxed <c>check</c> in <c>.saffron/commands.yml</c> leaves it out
/// with <c>-trait- Category=Host</c>; CI runs it. The trait's name and value are that filter's: change them only together.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class HostOnlyAttribute(HostNeed need) : Attribute, ITraitAttribute
{
    /// <summary>The trait's name, as the filter gives it.</summary>
    public const string TraitName = "Category";

    /// <summary>The trait's value, as the filter gives it.</summary>
    public const string TraitValue = "Host";

    /// <summary>Why the test needs the host.</summary>
    public HostNeed Need { get; } = need;

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new(TraitName, TraitValue)];
}
