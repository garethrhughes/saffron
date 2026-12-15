using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0025, AC-6 (ADR 0068, point 5): the forwarder is Saffron's own binary in a second small mode beside the scoped one,
/// started first inside the sandbox. Its argument check is strict and pure: its mark first, the command's environment as
/// <c>NAME=VALUE</c> entries, <c>--</c>, then Saffron's shell and its arguments, and nothing else. The app describes how to
/// start it (the runtime's host and the app's assembly, or a self-contained build's own program) and which folders it loads
/// from, which are shown read-only and must not be ones a command may write.
/// </summary>
public sealed class RegistryForwardTests
{
    [Fact]
    public void The_mode_is_asked_for_by_its_mark_first()
    {
        (RegistryForward.IsAsked([RegistryForward.Mark, "--", "/bin/bash"]), RegistryForward.IsAsked([ScopedExec.Mark]), RegistryForward.IsAsked([]),
            RegistryForward.IsAsked(["x", RegistryForward.Mark])).ShouldBe((true, false, false, false));
    }

    [Fact]
    public void Its_arguments_are_the_commands_environment_then_saffrons_shell_and_its_arguments()
    {
        ForwardRequest request = RegistryForward.Parse([RegistryForward.Mark, "HOME=/home/u", "GIT_DIR=a=b", "EMPTY=", "--", CommandRunner.Shell, "-c", "echo --", "--"])!;

        (string.Join(";", request.Environment.Select(pair => pair.Key + ":" + pair.Value)), request.Program, string.Join("|", request.Arguments))
            .ShouldBe(("HOME:/home/u;GIT_DIR:a=b;EMPTY:", CommandRunner.Shell, "-c|echo --|--"));
    }

    [Fact]
    public void An_empty_environment_is_allowed()
    {
        RegistryForward.Parse([RegistryForward.Mark, "--", CommandRunner.Shell])!.Environment.Count.ShouldBe(0);
    }

    [Theory]
    [InlineData("/bin/sh")]
    [InlineData("bash")]
    [InlineData("/usr/bin/bwrap")]
    [InlineData("/bin/bash/")]
    public void It_starts_nothing_but_saffrons_shell(string program)
    {
        RegistryForward.Parse([RegistryForward.Mark, "--", program, "-c", "true"]).ShouldBeNull();
    }

    [Theory]
    [InlineData("1A=x")]
    [InlineData("A")]
    [InlineData("=x")]
    [InlineData("A-B=1")]
    [InlineData("A B=1")]
    [InlineData("--x")]
    public void An_entry_that_is_not_a_plain_variable_is_refused(string entry)
    {
        RegistryForward.Parse([RegistryForward.Mark, entry, "--", CommandRunner.Shell]).ShouldBeNull();
    }

    [Fact]
    public void A_variable_given_twice_is_refused()
    {
        RegistryForward.Parse([RegistryForward.Mark, "A=1", "A=2", "--", CommandRunner.Shell]).ShouldBeNull();
    }

    [Fact]
    public void Without_its_separator_or_a_program_nothing_is_allowed()
    {
        (RegistryForward.Parse([RegistryForward.Mark, "A=1", CommandRunner.Shell]), RegistryForward.Parse([RegistryForward.Mark, "--"]),
            RegistryForward.Parse(["--", CommandRunner.Shell]), RegistryForward.Parse([])).ShouldBe((null, null, null, null));
    }

    // --- how the app starts it

    /// <summary>The files an app at /opt/app loads, as its manifest lists them (infosec L-3: only these are shown, never its folder).</summary>
    private static readonly string[] OptApp = ["/opt/app/Saffron.dll", "/opt/app/Saffron.deps.json", "/opt/app/Saffron.runtimeconfig.json", "/opt/app/Saffron.Sandbox.dll"];

    [Fact]
    public void A_framework_dependent_app_is_started_by_its_runtimes_host_with_its_assembly()
    {
        RegistryForwarder forwarder = RegistryForwarder.ForThisProcess("/opt/app/Saffron", "/opt/app/Saffron.dll", "/usr/lib/dotnet/shared/Microsoft.NETCore.App/11.0.1/", OptApp)!;

        (forwarder.Program, string.Join("|", forwarder.LeadingArguments), string.Join("|", forwarder.Shown)).ShouldBe((
            "/usr/lib/dotnet/dotnet", "/opt/app/Saffron.dll",
            string.Join("|", OptApp) + "|/usr/lib/dotnet/dotnet|/usr/lib/dotnet/host|/usr/lib/dotnet/shared/Microsoft.NETCore.App/11.0.1"));
    }

    [Fact]
    public void An_app_run_under_the_host_is_started_the_same_way()
    {
        RegistryForwarder forwarder = RegistryForwarder.ForThisProcess(
            "/home/u/.dotnet/dotnet", "/home/u/src/bin/Saffron.dll", "/home/u/.dotnet/shared/Microsoft.NETCore.App/11.0.0", ["/home/u/src/bin/Saffron.dll"])!;

        (forwarder.Program, string.Join("|", forwarder.LeadingArguments), forwarder.Shown[0]).ShouldBe(("/home/u/.dotnet/dotnet", "/home/u/src/bin/Saffron.dll", "/home/u/src/bin/Saffron.dll"));
    }

    [Fact]
    public void A_self_contained_app_is_started_by_its_own_program_shown_with_the_files_it_loads()
    {
        RegistryForwarder forwarder = RegistryForwarder.ForThisProcess("/opt/saffron/Saffron", "/opt/saffron/Saffron.dll", "/opt/saffron/", ["/opt/saffron/Saffron.dll", "/opt/saffron/libhostfxr.so"])!;

        (forwarder.Program, forwarder.LeadingArguments.Count, string.Join("|", forwarder.Shown)).ShouldBe(("/opt/saffron/Saffron", 0, "/opt/saffron/Saffron|/opt/saffron/Saffron.dll|/opt/saffron/libhostfxr.so"));
    }

    [Fact]
    public void Without_a_program_an_assembly_or_the_files_it_loads_there_is_none()
    {
        (RegistryForwarder.ForThisProcess(null, "/a/S.dll", "/opt/s/", OptApp), RegistryForwarder.ForThisProcess("/usr/lib/dotnet/dotnet", null, "/usr/lib/dotnet/shared/Microsoft.NETCore.App/11.0.0", OptApp),
            RegistryForwarder.ForThisProcess("/opt/app/Saffron", "/opt/app/Saffron.dll", "/opt/app/", null))
            .ShouldBe((null, null, null));
    }

    [Fact]
    public void Its_environment_is_no_diagnostics_and_nothing_else()
    {
        RegistryForwarder.ForThisProcess("/opt/saffron/Saffron", "/opt/saffron/Saffron.dll", "/opt/saffron/", OptApp)!.Environment
            .ShouldBe(new Dictionary<string, string> { ["DOTNET_EnableDiagnostics"] = "0" });
    }

    [Theory]
    [InlineData("/opt/app", true)]
    [InlineData("/opt", true)]
    [InlineData("/opt/app/sub", false)]
    [InlineData("/usr/lib/dotnet/shared", true)]
    [InlineData("/srv/project", false)]
    public void It_loads_from_a_folder_a_command_may_write_when_any_shown_path_is_or_lies_in_it(string writable, bool loads)
    {
        RegistryForwarder forwarder = RegistryForwarder.ForThisProcess("/opt/app/Saffron", "/opt/app/Saffron.dll", "/usr/lib/dotnet/shared/Microsoft.NETCore.App/11.0.1", OptApp)!;

        forwarder.LoadsFromAny([writable]).ShouldBe(loads);
    }

    // --- the files it loads (infosec L-3)

    [Fact]
    public void The_files_an_app_loads_are_its_manifests_assets_that_exist_with_the_manifests_and_its_assembly()
    {
        string folder = Directory.CreateTempSubdirectory("saffron-fwd-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Saffron.deps.json"), """
                {"targets":{".NETCoreApp,Version=v11.0":{
                  "Saffron/1.0.0":{"runtime":{"Saffron.dll":{}}},
                  "Lib/1.0.0":{"runtime":{"lib/net11.0/Lib.dll":{}},"native":{"runtimes/linux-x64/native/libz.so":{}},
                    "resources":{"lib/net11.0/fr/Lib.resources.dll":{"locale":"fr"}},
                    "runtimeTargets":{"runtimes/linux-x64/native/libq.so":{"rid":"linux-x64","assetType":"native"},"runtimes/win-x64/native/q.dll":{"rid":"win-x64","assetType":"native"}}}}}}
                """);
            foreach (string file in (string[])["Saffron.dll", "Saffron.runtimeconfig.json", "Lib.dll", "libz.so", "fr/Lib.resources.dll", "runtimes/linux-x64/native/libq.so", "notes.txt", "secrets/key"])
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, file))!);
                File.WriteAllText(Path.Combine(folder, file), "x");
            }

            IReadOnlyList<string> loaded = RegistryForwarder.AppFilesOf(Path.Combine(folder, "Saffron.dll"))!;

            loaded.Select(path => Path.GetRelativePath(folder, path)).Order(StringComparer.Ordinal).ShouldBe(
                ["Lib.dll", "Saffron.deps.json", "Saffron.dll", "Saffron.runtimeconfig.json", "fr/Lib.resources.dll", "libz.so", "runtimes/linux-x64/native/libq.so"]);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Review round 2, item 5, and infosec R2-2: a manifest that names a file outside the app's folder means no forwarder.
    [Theory]
    [InlineData("""{"targets":{"t":{"L/1":{"runtimeTargets":{"/etc/hostname":{"rid":"linux-x64"}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"runtimeTargets":{"../outside.so":{"rid":"linux-x64"}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"runtimeTargets":{"../missing.so":{"rid":"linux-x64"}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"runtimeTargets":{"/missing/x.so":{"rid":"linux-x64"}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"runtimeTargets":{"runtimes/../../outside.so":{"rid":"linux-x64"}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"resources":{"lib/x/L.resources.dll":{"locale":"../.."}}}}}}""")]
    [InlineData("""{"targets":{"t":{"L/1":{"resources":{"lib/x/L.resources.dll":{"locale":"/etc"}}}}}}""")]
    public void A_manifest_naming_a_path_outside_the_apps_folder_gives_no_forwarder_files(string manifest)
    {
        string parent = Directory.CreateTempSubdirectory("saffron-fwd-").FullName;
        try
        {
            string folder = Path.Combine(parent, "app");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(parent, "outside.so"), "x");
            File.WriteAllText(Path.Combine(parent, "L.resources.dll"), "x");
            File.WriteAllText(Path.Combine(folder, "Saffron.dll"), "x");
            File.WriteAllText(Path.Combine(folder, "Saffron.deps.json"), manifest);

            RegistryForwarder.AppFilesOf(Path.Combine(folder, "Saffron.dll")).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Fact]
    public void A_listed_file_that_links_outside_the_apps_folder_gives_no_forwarder_files()
    {
        string parent = Directory.CreateTempSubdirectory("saffron-fwd-").FullName;
        try
        {
            string folder = Path.Combine(parent, "app");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(parent, "Lib.dll"), "x");
            File.CreateSymbolicLink(Path.Combine(folder, "Lib.dll"), Path.Combine(parent, "Lib.dll"));
            File.WriteAllText(Path.Combine(folder, "Saffron.dll"), "x");
            File.WriteAllText(Path.Combine(folder, "Saffron.deps.json"), """{"targets":{"t":{"Lib/1":{"runtime":{"lib/net11.0/Lib.dll":{}}}}}}""");

            RegistryForwarder.AppFilesOf(Path.Combine(folder, "Saffron.dll")).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(parent, recursive: true);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("""{"targets":[]}""")]
    public void An_app_whose_manifest_is_missing_or_unreadable_has_no_forwarder_files(string? manifest)
    {
        string folder = Directory.CreateTempSubdirectory("saffron-fwd-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "Saffron.dll"), "x");
            if (manifest is not null)
            {
                File.WriteAllText(Path.Combine(folder, "Saffron.deps.json"), manifest);
            }

            RegistryForwarder.AppFilesOf(Path.Combine(folder, "Saffron.dll")).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // --- the arguments (AC-6)

    private static readonly SandboxPolicy Work = new(
        "/srv/w", [], ["/home/u"], new Dictionary<string, string>(StringComparer.Ordinal) { ["PATH"] = "/usr/bin", ["HOME"] = "/home/u" });

    private static readonly RegistryForwarder Forwarder = RegistryForwarder.ForThisProcess("/opt/app/Saffron", "/opt/app/Saffron.dll", "/usr/lib/dotnet/shared/Microsoft.NETCore.App/11.0.1", OptApp)!;

    [Fact]
    public void A_registry_runs_arguments_are_exactly_these()
    {
        ToolchainMounts mounts = new([], [], [], null) { Registry = new RegistryMount("/run/user/1/saffron/registry-ab.sock", Forwarder) };

        IReadOnlyList<string> arguments = BwrapArguments.For(Work, 42, [], mounts, CommandRunner.Shell, ["-c", "echo hi"]);

        string.Join('\n', arguments).ShouldBe(string.Join('\n', (string[])
        [
            "--unshare-all", "--die-with-parent", "--new-session",
            "--ro-bind", "/", "/",
            "--dev", "/dev",
            "--proc", "/proc",
            "--tmpfs", "/tmp",
            "--tmpfs", "/run",
            "--tmpfs", "/home/u",
            "--bind", "/srv/w", "/srv/w",
            "--ro-bind", "/run/user/1/saffron/registry-ab.sock", "/run/saffron/registry.sock",
            "--chdir", "/srv/w",
            "--clearenv",
            "--setenv", "DOTNET_EnableDiagnostics", "0",
            "--seccomp", "42",
            "--", "/usr/lib/dotnet/dotnet", "/opt/app/Saffron.dll", RegistryForward.Mark, "HOME=/home/u", "PATH=/usr/bin", "--", CommandRunner.Shell, "-c", "echo hi",
        ]));
    }

    [Fact]
    public void The_socket_is_bound_after_every_other_mount_the_covered_sockets_included()
    {
        ToolchainMounts mounts = new([new ToolchainBind("/opt/app", "/opt/app")], [], [], null)
        {
            CoveredSockets = [new MaskedFile("/srv/w/s.sock", 11)],
            Registry = new RegistryMount("/run/user/1/saffron/registry-ab.sock", Forwarder),
        };

        string text = string.Join(' ', BwrapArguments.For(Work, 42, [], mounts, CommandRunner.Shell, []));

        text.ShouldContain("--ro-bind-data 11 /srv/w/s.sock --ro-bind /run/user/1/saffron/registry-ab.sock /run/saffron/registry.sock --chdir /srv/w");
    }

    [Fact]
    public void The_socket_cover_reads_the_mounts_without_the_proxy_bind_and_they_differ_by_that_bind_alone()
    {
        // AC-6: the cover is worked out from the mounts less the run's own socket, which is Saffron's; every other mount is the same.
        ToolchainMounts view = new([new ToolchainBind("/opt/app", "/opt/app")], ["/home/u/.dotnet/x"], [], "/tmp/r") { SharedHidden = ["/var/tmp"] };
        ToolchainMounts full = view with { Registry = new RegistryMount("/run/user/1/saffron/registry-ab.sock", Forwarder) };

        List<string> covered = [.. Mounts(BwrapArguments.For(Work, 42, [], view, CommandRunner.Shell, []))];
        List<string> run = [.. Mounts(BwrapArguments.For(Work, 42, [], full, CommandRunner.Shell, []))];

        run.ShouldBe([.. covered, "--ro-bind", "/run/user/1/saffron/registry-ab.sock", RegistrySandbox.SocketInSandbox]);
    }

    [Fact]
    public void Through_the_full_mounts_the_proxy_socket_shows_only_at_its_place_in_run()
    {
        ToolchainMounts full = new([], [], [], null) { Registry = new RegistryMount("/run/user/1/saffron/registry-ab.sock", Forwarder) };

        HostSockets.SeenAt(BwrapArguments.For(Work, 42, [], full, CommandRunner.Shell, []), "/run/user/1/saffron/registry-ab.sock")
            .ShouldBe([RegistrySandbox.SocketInSandbox]);
    }

    [Fact]
    public void Without_a_registry_mount_the_arguments_are_as_before()
    {
        ToolchainMounts mounts = new([], [], [], null);

        BwrapArguments.For(Work, 42, [], mounts, CommandRunner.Shell, ["-c", "x"]).ShouldBe(BwrapArguments.For(Work, 42, CommandRunner.Shell, ["-c", "x"]));
    }

    /// <summary>The arguments up to where the mounts end.</summary>
    private static IEnumerable<string> Mounts(IReadOnlyList<string> arguments) => arguments.TakeWhile(argument => argument != "--chdir");
}
