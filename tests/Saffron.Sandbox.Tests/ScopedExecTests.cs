using Saffron.Core.Commands;
using Saffron.Testing;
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
    [InlineData("/usr/bin/bwrap/")]
    public void It_allows_nothing_but_the_distributions_bwrap(string program)
    {
        (ScopedExec.IsAllowed([ScopedExec.Mark, program, "--version"]), ScopedExec.IsAllowed([ScopedExec.Mark, LinuxCommandSandbox.BwrapPath, "--version"]))
            .ShouldBe((false, true));
    }

    [Fact]
    public void With_no_program_or_no_mark_nothing_is_allowed()
    {
        (ScopedExec.IsAllowed([ScopedExec.Mark]), ScopedExec.IsAllowed([LinuxCommandSandbox.BwrapPath]), ScopedExec.IsAllowed([])).ShouldBe((false, false, false));
    }

    [Theory]
    [InlineData("/bin/sh")]
    [InlineData("bwrap")]
    public async Task The_built_app_refuses_any_other_program_with_its_line_and_126(string program)
    {
        // Reviewer Minor 3: in a child process, so a mode that wrongly execs cannot replace the test host.
        ScopeWrapper wrapper = SandboxRig.BuiltAppWrapper.Value ?? throw SkipNoApp();
        System.Diagnostics.ProcessStartInfo info = new(wrapper.Program) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in wrapper.LeadingArguments.Append(ScopedExec.Mark).Append(program).Append("-c").Append("echo ran"))
        {
            info.ArgumentList.Add(argument);
        }

        info.Environment.Clear();
        foreach ((string name, string value) in wrapper.Environment)
        {
            info.Environment[name] = value;
        }

        using System.Diagnostics.Process child = System.Diagnostics.Process.Start(info)!;
        Task<string> output = child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> error = child.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await child.WaitForExitAsync(TestContext.Current.CancellationToken).WaitAsync(SandboxRig.HangGuard, TestContext.Current.CancellationToken);

        (child.ExitCode, await output, await error).ShouldBe((ScopedExec.Refused, string.Empty, "saffron: scoped exec: only /usr/bin/bwrap may be started\n"));
    }

    private static Exception SkipNoApp()
    {
        Assert.Skip("The Linux head is not built (src/Saffron.App.Linux/bin/Debug/net11.0/Saffron).");
        return new InvalidOperationException();
    }

    [Fact]
    public void An_apphost_is_its_own_wrapper_with_only_the_runtimes_location_passed_on()
    {
        Dictionary<string, string> environment = new(StringComparer.Ordinal) { ["DOTNET_ROOT"] = "/opt/dotnet", ["HOME"] = "/home/u", ["ANTHROPIC_API_KEY"] = "secret" };

        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/usr/lib/saffron/Saffron", "/usr/lib/saffron/Saffron.dll", name => environment.GetValueOrDefault(name))!;

        (wrapper.Program, wrapper.LeadingArguments.Count, Listed(wrapper.Environment))
            .ShouldBe(("/usr/lib/saffron/Saffron", 0, "DOTNET_EnableDiagnostics=0,DOTNET_ROOT=/opt/dotnet"));
    }

    [Fact]
    public void Under_the_dotnet_host_the_entry_assembly_is_named_first()
    {
        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/home/u/.dotnet/dotnet", "/src/bin/Saffron.dll", _ => null)!;

        (wrapper.Program, string.Join('|', wrapper.LeadingArguments), Listed(wrapper.Environment)).ShouldBe(("/home/u/.dotnet/dotnet", "/src/bin/Saffron.dll", "DOTNET_EnableDiagnostics=0"));
    }

    [Fact]
    public void Without_DOTNET_ROOT_the_runtime_this_process_runs_on_is_named()
    {
        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/src/bin/Saffron", "/src/bin/Saffron.dll", _ => null, "/home/u/.dotnet/shared/Microsoft.NETCore.App/11.0.0/")!;

        Listed(wrapper.Environment).ShouldBe("DOTNET_EnableDiagnostics=0,DOTNET_ROOT=/home/u/.dotnet");
    }

    [Fact]
    public void A_self_contained_runtime_names_no_root()
    {
        Listed(ScopeWrapper.ForThisProcess("/usr/lib/saffron/Saffron", "/usr/lib/saffron/Saffron.dll", _ => null, "/usr/lib/saffron/")!.Environment)
            .ShouldBe("DOTNET_EnableDiagnostics=0");
    }

    [Fact]
    public void Every_root_variable_is_passed_and_nothing_else_but_diagnostics_off()
    {
        // R2-4: no diagnostics port or dump in the wrapper, whose environment is otherwise only where the runtime is.
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["DOTNET_ROOT"] = "/a",
            ["DOTNET_ROOT_X64"] = "/b",
            ["DOTNET_ROOT_ARM64"] = "/c",
            ["DOTNET_EnableDiagnostics"] = "1",
            ["DOTNET_DbgEnableMiniDump"] = "1",
            ["DOTNET_STARTUP_HOOKS"] = "/x.dll",
            ["LD_PRELOAD"] = "/x.so",
        };

        Listed(ScopeWrapper.ForThisProcess("/usr/lib/saffron/Saffron", null, name => environment.GetValueOrDefault(name))!.Environment)
            .ShouldBe("DOTNET_EnableDiagnostics=0,DOTNET_ROOT=/a,DOTNET_ROOT_ARM64=/c,DOTNET_ROOT_X64=/b");
    }

    [Fact]
    public void The_folders_it_loads_from_are_the_programs_the_assemblys_and_the_runtimes()
    {
        ScopeWrapper wrapper = ScopeWrapper.ForThisProcess("/home/u/.dotnet/dotnet", "/src/bin/Saffron.dll", name => name == "DOTNET_ROOT" ? "/opt/dotnet" : null)!;

        string.Join('|', wrapper.LoadedFrom).ShouldBe("/home/u/.dotnet|/src/bin|/opt/dotnet");
    }

    [Theory]
    [InlineData("/work/src/bin", true)]
    [InlineData("/work", true)]
    [InlineData("/elsewhere/bin", true)]
    [InlineData("/work-other/bin", false)]
    [InlineData("/usr/lib/saffron", false)]
    public void A_wrapper_loaded_from_a_folder_a_command_can_write_is_named(string folder, bool writable)
    {
        // Reviewer Minor 1: a dev build run inside a project would load assemblies that project's commands can write.
        ScopeWrapper wrapper = new("/usr/lib/saffron/Saffron", [], new Dictionary<string, string>()) { LoadedFrom = [folder] };

        wrapper.LoadsFromAny(["/work", "/elsewhere"]).ShouldBe(writable);
    }

    private static string Listed(IReadOnlyDictionary<string, string> environment) =>
        string.Join(',', environment.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value));

    [Fact]
    public void Without_a_path_to_this_process_there_is_no_wrapper()
    {
        ScopeWrapper.ForThisProcess(null, "/src/bin/Saffron.dll", _ => null).ShouldBeNull();
    }

    [Fact]
    [HostOnly(HostNeed.BwrapAndNetwork)]
    public async Task Where_the_kernel_can_scope_and_there_is_no_wrapper_a_network_run_is_refused_not_run_unscoped()
    {
        // Infosec R2-1: fail closed. The card's "reachable" sentence is only for a kernel that truly cannot scope.
        using SandboxRig rig = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi, wrapper: null);

        CommandResult result = await rig.Runner.RunAsync(rig.Policy with { Network = true }, "echo ran", rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (rig.Sandbox.NetworkRunsScopeAbstractSockets, result.SandboxFailure, result.Kept).ShouldBe((true, SandboxReasons.ScopeUnavailable, string.Empty));
    }

    [Fact]
    [HostOnly(HostNeed.BwrapAndNetwork)]
    public async Task Without_a_wrapper_an_ordinary_run_still_runs()
    {
        using SandboxRig rig = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi, wrapper: null);

        CommandResult result = await rig.ShAsync("echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForModel);
    }

    [Fact]
    [HostOnly(HostNeed.BwrapAndNetwork)]
    public async Task A_wrapper_loaded_from_the_working_folder_refuses_the_network_run()
    {
        // Reviewer Minor 1: a dev build whose files lie in the folder the command may write.
        ScopeWrapper built = SandboxRig.BuiltAppWrapper.Value ?? throw SkipNoApp();
        using SandboxRig project = new(hideSharedFolders: false);
        string bin = Directory.CreateDirectory(Path.Combine(project.Work, "bin")).FullName;
        using SandboxRig rig = new(hideSharedFolders: false, landlockAbi: Landlock.ScopeAbi, wrapper: built with { LoadedFrom = [.. built.LoadedFrom, bin] });

        CommandResult result = await rig.Runner.RunAsync(
            rig.Policy with { WorkingDirectory = project.Work, Network = true }, "echo ran", project.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.ScopeWrapperWritable, string.Empty));
    }
}
