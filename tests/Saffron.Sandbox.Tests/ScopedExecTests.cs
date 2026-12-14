using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0068, point 10 (infosec M-2), as built in feature 0024's round 2: a network run's bwrap is started through Saffron's
/// own binary in a small mode, which scopes itself with Landlock and execs bwrap, so the scope holds for that bwrap and its
/// command and for nothing of Saffron's. The mode starts bwrap and nothing else.
/// </summary>
public sealed class ScopedExecTests
{
    [Fact]
    public void The_mode_is_asked_for_by_its_mark_first()
    {
        (ScopedExec.IsAsked([ScopedExec.Mark, LinuxCommandSandbox.BwrapPath]), ScopedExec.IsAsked(["--theme", "dark"]), ScopedExec.IsAsked([]), ScopedExec.IsAsked(["x", ScopedExec.Mark]))
            .ShouldBe((true, false, false, false));
    }

    [Theory]
    [InlineData("/bin/sh")]
    [InlineData("/usr/bin/bwrap2")]
    [InlineData("bwrap")]
    public void It_runs_nothing_but_the_distributions_bwrap(string program)
    {
        // Refused before anything is scoped: this test's own thread is left as it was.
        ScopedExec.Run([ScopedExec.Mark, program, "--version"]).ShouldBe(ScopedExec.Refused);
    }

    [Fact]
    public void With_no_program_it_refuses()
    {
        ScopedExec.Run([ScopedExec.Mark]).ShouldBe(ScopedExec.Refused);
    }

    [Fact]
    public void An_apphost_is_its_own_wrapper_with_only_the_runtimes_location_passed_on()
    {
        Dictionary<string, string> environment = new(StringComparer.Ordinal) { ["DOTNET_ROOT"] = "/opt/dotnet", ["HOME"] = "/home/u", ["ANTHROPIC_API_KEY"] = "secret" };

        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/usr/lib/saffron/Saffron", "/usr/lib/saffron/Saffron.dll", name => environment.GetValueOrDefault(name))!;

        (wrapper.Program, wrapper.LeadingArguments.Count, string.Join(',', wrapper.Environment.Select(pair => pair.Key + "=" + pair.Value)))
            .ShouldBe(("/usr/lib/saffron/Saffron", 0, "DOTNET_ROOT=/opt/dotnet"));
    }

    [Fact]
    public void Under_the_dotnet_host_the_entry_assembly_is_named_first()
    {
        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/home/u/.dotnet/dotnet", "/src/bin/Saffron.dll", _ => null)!;

        (wrapper.Program, string.Join('|', wrapper.LeadingArguments), wrapper.Environment.Count).ShouldBe(("/home/u/.dotnet/dotnet", "/src/bin/Saffron.dll", 0));
    }

    [Fact]
    public void Without_DOTNET_ROOT_the_runtime_this_process_runs_on_is_named()
    {
        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/src/bin/Saffron", "/src/bin/Saffron.dll", _ => null, "/home/u/.dotnet/shared/Microsoft.NETCore.App/11.0.0/")!;

        string.Join(',', wrapper.Environment.Select(pair => pair.Key + "=" + pair.Value)).ShouldBe("DOTNET_ROOT=/home/u/.dotnet");
    }

    [Fact]
    public void A_self_contained_runtime_names_no_root()
    {
        ScopeWrapper.ForThisProcess("/usr/lib/saffron/Saffron", "/usr/lib/saffron/Saffron.dll", _ => null, "/usr/lib/saffron/")!.Environment.ShouldBeEmpty();
    }

    [Fact]
    public void Without_a_path_to_this_process_there_is_no_wrapper()
    {
        ScopeWrapper.ForThisProcess(null, "/src/bin/Saffron.dll", _ => null).ShouldBeNull();
    }

    [Fact]
    public void A_sandbox_with_no_wrapper_never_claims_to_scope_abstract_sockets()
    {
        using SandboxRig rig = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi, wrapper: null);

        rig.Sandbox.NetworkRunsScopeAbstractSockets.ShouldBeFalse();
    }
}
