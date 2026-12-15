using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0016, AC-15, and feature 0023, AC-13: the sandboxed <c>check</c> leaves out the tests marked [HostOnly]. A rig that
/// needs the host refuses inside the sandbox (<see cref="InSandbox.Refuse"/>), so a test that builds one and is not marked fails
/// a user's check there, as three of feature 0024's did (corrections log, 2026-12-15). A host-only rig is any type whose
/// constructor refuses, directly or through another such type; a test needs the mark when its code, or its class's constructor,
/// builds one or refuses itself. Read from the compiled tests, so a rig built in a helper, a lambda or an async body is seen.
/// </summary>
public sealed class HostOnlyMarkingTests
{
    private static readonly CalledMethod Refuse = new(typeof(InSandbox).FullName!, nameof(InSandbox.Refuse));

    /// <summary>The classes whose tests build a rig only to see it refused inside the sandbox, which is what they test.</summary>
    private static readonly string[] RefusalTests = ["Saffron.Sandbox.Tests.InSandboxGuardTests", "Saffron.Git.Tests.InSandboxGuardTests"];

    /// <summary>Rigs known to refuse: the sandbox's, the real git's, and a probe class that refuses in its own constructor.</summary>
    private static readonly string[] KnownRigs = ["Saffron.Sandbox.Tests.SandboxRig", "Saffron.Git.Tests.GitSandbox", "Saffron.Sandbox.Tests.HeadlessCheckProbeTests"];

    [Fact]
    public void The_host_only_rigs_are_found_so_the_guard_can_fail()
    {
        using CompiledTestCode code = CompiledTestCode.ReadAll();

        KnownRigs.ShouldBeSubsetOf(HostOnlyRigs(code));
    }

    [Fact]
    public void Every_test_that_builds_a_host_only_rig_is_marked_HostOnly()
    {
        using CompiledTestCode code = CompiledTestCode.ReadAll();
        HashSet<string> rigs = HostOnlyRigs(code);

        string[] unmarked = [.. code.Assemblies.Where(assembly => assembly.IsTestProject).SelectMany(assembly => Unmarked(assembly, rigs))];

        unmarked.ShouldBeEmpty();
    }

    private static IEnumerable<string> Unmarked(CompiledAssembly assembly, HashSet<string> rigs)
    {
        foreach ((string typeName, System.Reflection.Metadata.TypeDefinitionHandle type) in assembly.Types.Where(type => !RefusalTests.Contains(type.Name)))
        {
            bool constructorNeedsHost = assembly.Constructors(type).Any(constructor => NeedsHost(assembly.Calls(constructor, type), rigs));
            foreach (System.Reflection.Metadata.MethodDefinitionHandle test in assembly.Tests(type))
            {
                if ((constructorNeedsHost || NeedsHost(assembly.Calls(test, type), rigs)) && !assembly.IsMarkedHostOnly(test))
                {
                    yield return $"{assembly.Name}: {typeName}.{assembly.MethodName(test)}";
                }
            }
        }
    }

    /// <summary>The types whose constructor refuses inside the sandbox, found until no more are.</summary>
    private static HashSet<string> HostOnlyRigs(CompiledTestCode code)
    {
        HashSet<string> rigs = [];
        bool added = true;
        while (added)
        {
            added = false;
            foreach (CompiledAssembly assembly in code.Assemblies)
            {
                foreach ((string name, System.Reflection.Metadata.TypeDefinitionHandle type) in assembly.Types.Where(type => !rigs.Contains(type.Name)))
                {
                    if (assembly.Constructors(type).Any(constructor => NeedsHost(assembly.Calls(constructor, type), rigs)))
                    {
                        added |= rigs.Add(name);
                    }
                }
            }
        }

        return rigs;
    }

    private static bool NeedsHost(IEnumerable<CalledMethod> calls, HashSet<string> rigs) =>
        calls.Any(call => call == Refuse || (call.Name == ".ctor" && rigs.Contains(call.Type)));
}
