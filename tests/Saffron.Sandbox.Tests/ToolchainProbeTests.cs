using Saffron.Core.Commands;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// ADR 0059's probes against the real bwrap (feature 0016, AC-15): a listed toolchain folder is readable and cannot be
/// written; its bin folder is on PATH; a listed folder on the deny list, one holding one, a link into one and the home
/// folder itself are never bound, and the command still runs; the rest of home stays hidden and there is still no network.
/// The home folder here is one made for the test under the rig's root, never the user's. Skipped where there is no bwrap.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed class ToolchainProbeTests : IDisposable
{
    private readonly SandboxRig _rig = new();

    public ToolchainProbeTests()
    {
        Home = Path.Combine(_rig.Root, "home");
        Directory.CreateDirectory(Path.Combine(Home, ".tool", "bin"));
        Directory.CreateDirectory(Path.Combine(Home, ".ssh"));
        Directory.CreateDirectory(Path.Combine(Home, ".nuget", "NuGet"));
        File.WriteAllText(Path.Combine(Home, ".tool", "readme.txt"), "toolcanary\n");
        string program = Path.Combine(Home, ".tool", "bin", "saffron-probe-tool");
        File.WriteAllText(program, "#!/bin/sh\necho tool-ran\n");
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(Home, ".ssh", "id_probe"), "sshcanary\n");
        File.WriteAllText(Path.Combine(Home, ".nuget", "NuGet", "NuGet.Config"), "feedcanary\n");
        File.WriteAllText(Path.Combine(Home, "other.txt"), "othercanary\n");
        File.CreateSymbolicLink(Path.Combine(Home, "keys"), Path.Combine(Home, ".ssh"));
    }

    private string Home { get; }

    private string In(string relative) => Path.Combine(Home, relative);

    public void Dispose() => _rig.Dispose();

    private Task<CommandResult> ShAsync(string command, params string[] toolchains)
    {
        SandboxPolicy policy = CommandPolicy.For(
            _rig.Work, [Path.Combine(_rig.Work, ".git")], Home, _rig.Data, Path.Combine(_rig.Work, ".git"), _rig.Work, toolchains);
        return _rig.Runner.RunAsync(policy, command, _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_listed_folders_files_are_readable()
    {
        CommandResult result = await ShAsync($"cat '{In(".tool/readme.txt")}'", In(".tool"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("toolcanary");
    }

    [Fact]
    public async Task A_write_into_a_listed_folder_fails()
    {
        CommandResult result = await ShAsync($"echo x > '{In(".tool/written.txt")}' || echo refused-write", In(".tool"));

        result.Kept.ShouldContain("refused-write");
        File.Exists(In(".tool/written.txt")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_listed_folders_bin_is_on_PATH_ahead_of_the_system_one()
    {
        CommandResult result = await ShAsync("saffron-probe-tool && echo \"$PATH\"", In(".tool"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("tool-ran");
        result.Kept.ShouldContain(In(".tool/bin") + ":" + CommandPlatforms.Linux.SearchPath);
    }

    [Fact]
    public async Task A_listed_deny_list_folder_a_folder_holding_one_a_link_into_one_and_home_itself_are_not_bound_and_the_command_still_runs()
    {
        CommandResult result = await ShAsync(
            $"for p in '{In(".ssh/id_probe")}' '{In(".nuget/NuGet/NuGet.Config")}' '{In("keys/id_probe")}' '{In("other.txt")}'; do test -e \"$p\" && echo FOUND $p; done; echo end",
            In(".ssh"), In(".nuget"), In("keys"), Home);

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain("FOUND");
        result.Kept.ShouldContain("end");
    }

    [Fact]
    public async Task The_rest_of_home_stays_hidden_beside_a_listed_folder()
    {
        CommandResult result = await ShAsync($"test -e '{In("other.txt")}' && echo FOUND; ls -A '{Home}'", In(".tool"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain("FOUND");
        result.Kept.Trim().ShouldBe(".tool");
    }

    [Fact]
    public async Task The_tool_home_is_writable_scratch()
    {
        CommandResult result = await ShAsync("mkdir -p \"$DOTNET_CLI_HOME\" && touch \"$DOTNET_CLI_HOME/x\" && echo scratch-ok", In(".tool"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("scratch-ok");
    }

    [Fact]
    public async Task The_dotnet_certificate_stores_keys_under_a_listed_dotnet_folder_cannot_be_read()
    {
        string store = In(".dotnet/corefx/cryptography/x509stores/my");
        Directory.CreateDirectory(store);
        File.WriteAllText(Path.Combine(store, "key.pfx"), "pfxcanary\n");
        File.WriteAllText(In(".dotnet/readme.txt"), "dotnetcanary\n");

        CommandResult result = await ShAsync(
            $"cat '{In(".dotnet/readme.txt")}'; cat '{Path.Combine(store, "key.pfx")}' 2>/dev/null; echo \"[$(ls -A '{In(".dotnet/corefx")}')]\"", In(".dotnet"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("dotnetcanary");
        result.Kept.ShouldNotContain("pfxcanary");
        result.Kept.ShouldContain("[]");
    }

    [Fact]
    public async Task A_listed_folder_inside_the_certificate_store_is_not_bound()
    {
        string store = In(".dotnet/corefx/cryptography/x509stores/my");
        Directory.CreateDirectory(store);
        File.WriteAllText(Path.Combine(store, "key.pfx"), "pfxcanary\n");

        CommandResult result = await ShAsync($"cat '{Path.Combine(store, "key.pfx")}' 2>/dev/null; echo end", store);

        result.Kept.ShouldNotContain("pfxcanary");
        result.Kept.ShouldContain("end");
    }

    [Fact]
    public async Task A_masked_credential_file_under_a_listed_folder_reads_empty_and_the_rest_of_the_folder_reads()
    {
        Directory.CreateDirectory(In(".cargo/bin"));
        File.WriteAllText(In(".cargo/credentials.toml"), "cargocanary\n");
        File.WriteAllText(In(".cargo/env"), "envcanary\n");

        CommandResult result = await ShAsync(
            $"cat '{In(".cargo/env")}'; cat '{In(".cargo/credentials.toml")}'; echo \"size=$(wc -c < '{In(".cargo/credentials.toml")}')\"", In(".cargo"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("envcanary");
        result.Kept.ShouldNotContain("cargocanary");
        result.Kept.ShouldContain("size=0");
    }

    [Fact]
    public async Task Cargos_own_config_under_a_listed_folder_reads_empty()
    {
        Directory.CreateDirectory(In(".cargo/bin"));
        File.WriteAllText(In(".cargo/config.toml"), "configcanary\n");

        CommandResult result = await ShAsync($"cat '{In(".cargo/config.toml")}'; echo \"size=$(wc -c < '{In(".cargo/config.toml")}')\"", In(".cargo"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldNotContain("configcanary");
        result.Kept.ShouldContain("size=0");
    }

    [Fact]
    public async Task A_listed_folder_commands_can_write_is_not_bound()
    {
        string other = In("code/other-project");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "file.txt"), "projectcanary\n");
        SandboxPolicy policy = CommandPolicy.For(
            _rig.Work, [Path.Combine(_rig.Work, ".git")], Home, _rig.Data, Path.Combine(_rig.Work, ".git"), _rig.Work, [other], runtimeFolders: null, writableFolders: [other]);

        CommandResult result = await _rig.Runner.RunAsync(
            policy, $"cat '{Path.Combine(other, "file.txt")}' 2>/dev/null; echo end", _rig.Work, TimeSpan.FromSeconds(60), live: null, TestContext.Current.CancellationToken);

        result.Kept.ShouldNotContain("projectcanary");
        result.Kept.ShouldContain("end");
    }

    [Fact]
    public async Task A_listed_folder_with_a_colon_in_its_path_is_not_bound()
    {
        Directory.CreateDirectory(In("odd:bin"));
        File.WriteAllText(In("odd:bin/file.txt"), "coloncanary\n");

        CommandResult result = await ShAsync($"cat '{In("odd:bin/file.txt")}' 2>/dev/null; echo \"$PATH\"", In("odd:bin"));

        result.Kept.ShouldNotContain("coloncanary");
        result.Kept.ShouldNotContain("odd:");
    }

    [Fact]
    public async Task The_runtime_folder_is_one_only_the_command_may_enter_and_it_may_write_there()
    {
        CommandResult result = await ShAsync("stat -c 'mode=%a' \"$XDG_RUNTIME_DIR\" && touch \"$XDG_RUNTIME_DIR/x\" && echo runtime-ok", In(".tool"));

        result.ExitCode.ShouldBe(0, result.Kept);
        result.Kept.ShouldContain("mode=700");
        result.Kept.ShouldContain("runtime-ok");
    }

    [Fact]
    public async Task There_is_still_no_network_with_a_folder_listed()
    {
        CommandResult result = await ShAsync("python3 -c \"import socket; socket.create_connection(('1.1.1.1',80),3)\"", In(".tool"));

        result.ExitCode.ShouldNotBe(0);
        result.Kept.ShouldMatch("unreachable|Errno 101");
    }
}
