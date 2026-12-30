using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0051, AC-12 and AC-33 test 2 (ADR 0089, point 2): the check of a project's part starts in that part's folder or nowhere. Its folder is looked at with the
/// lease held, and the shell looks again before it runs the line; an agent's own command keeps its fallback.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
public sealed class StrictStartTests : IDisposable
{
    /// <summary>What the shell of a command that starts strictly runs.</summary>
    private const string StrictShell =
        """
        exec 3>&2 2>&1; unset RUST_SIGPIPE
        trap 'trap "" PIPE; if [ -e /dev/fd/10 ]; then printf "\nSAFFRON-CWD:%s\n" "$PWD" 2>/dev/null >&10; else printf "\nSAFFRON-CWD:%s\n" "$PWD" 2>/dev/null >&3; fi' EXIT
        trap 'exit 129' HUP; trap 'exit 130' INT; trap 'exit 131' QUIT; trap 'exit 138' USR1; trap 'exit 140' USR2; trap 'exit 142' ALRM; trap 'exit 143' TERM
        cd -- "$1" 2>/dev/null && [ "$(pwd -P; printf x)" = "$1"$'\n'x ] || { trap - EXIT; printf "\nSAFFRON-FOLDER-GONE\n" >&3; exit 125; }
        { eval "$3"; } 3>&-

        """;

    /// <summary>Linux's values, written out: what the hash below was made with, on whichever platform the tests run.</summary>
    private static readonly CommandPlatform Linux = new(["/usr/local/bin"], ["/usr/bin", "/bin"], ["/usr/bin/env", "--default-signal"], "/bin/true");

    /// <summary>Resolved: a Mac's temporary folder is reached through a link, and the command's shell says where it really is.</summary>
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-strict-").FullName)!;
    private readonly FakeCommandSandbox _sandbox = new();
    private readonly CommandRunner _runner;

    public StrictStartTests()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "The stand-in sandbox runs bash.");
        Directory.CreateDirectory(Path.Combine(Work, "backend", "api"));
        _runner = new CommandRunner(_sandbox, NullLogger.Instance);
    }

    private string Work => Path.Combine(_root, "work");

    private SandboxPolicy Policy => new(Work, [], [], new Dictionary<string, string>());

    private string Ran => Path.Combine(Work, "ran.txt");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("backend")]
    [InlineData("backend/api")]
    public async Task A_part_starts_in_its_own_folder(string folder)
    {
        CommandResult result = await RunAsync(folder, "pwd -P");

        result.Kept.ShouldBe(Path.Combine(Work, folder) + "\n");
        (result.ExitCode, result.FolderGone).ShouldBe((0, false));
        _sandbox.Started.ShouldHaveSingleItem().WorkingDirectory.ShouldBe(Work);
    }

    [Theory]
    [InlineData("-rf")]
    [InlineData("a b")]
    [InlineData("$(id)")]
    [InlineData("a;b")]
    [InlineData("ü")]
    [InlineData("line\nbreak\n")]
    [InlineData("back\\slash")]
    public async Task A_folders_name_is_only_ever_a_folder(string folder)
    {
        Directory.CreateDirectory(Path.Combine(Work, folder));

        CommandResult result = await RunAsync(folder, "pwd -P");

        result.Kept.ShouldBe(Path.Combine(Work, folder) + "\n");
        result.FolderGone.ShouldBeFalse();
    }

    [Fact]
    public async Task Nothing_runs_for_a_folder_that_is_gone()
    {
        Directory.Delete(Path.Combine(Work, "backend"), recursive: true);

        await ShouldRunNowhereAsync("backend");
    }

    [Fact]
    public async Task Nothing_runs_for_a_file_in_the_folders_place()
    {
        await File.WriteAllTextAsync(Path.Combine(Work, "notes"), "x", TestContext.Current.CancellationToken);

        await ShouldRunNowhereAsync("notes");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Nothing_runs_for_a_link_in_the_folders_place(bool inside)
    {
        string target = Directory.CreateDirectory(Path.Combine(inside ? Work : _root, "other")).FullName;
        Directory.CreateSymbolicLink(Path.Combine(Work, "linked"), target);

        await ShouldRunNowhereAsync("linked");
    }

    [Fact]
    public async Task Nothing_runs_for_a_link_on_the_way_to_the_folder()
    {
        Directory.CreateSymbolicLink(Path.Combine(Work, "linked"), Path.Combine(Work, "backend"));

        await ShouldRunNowhereAsync("linked/api");
    }

    [Theory]
    [InlineData("..")]
    [InlineData("backend/../backend")]
    [InlineData("./backend")]
    [InlineData("backend//api")]
    [InlineData("/")]
    public async Task Nothing_runs_for_a_name_that_is_no_folder_below_the_working_one(string folder) => await ShouldRunNowhereAsync(folder);

    [Fact]
    public async Task The_shell_looks_again_before_it_runs_the_line()
    {
        // Between Saffron's own look and the shell's: only something outside Saffron can change it there, as the lease is held.
        _sandbox.OnStart = _ =>
        {
            Directory.Delete(Path.Combine(Work, "backend"), recursive: true);
            Directory.CreateDirectory(Path.Combine(Work, "other"));
            Directory.CreateSymbolicLink(Path.Combine(Work, "backend"), Path.Combine(Work, "other"));
        };

        CommandResult result = await RunAsync("backend", $"echo ran > '{Ran}'");

        (result.FolderGone, result.ExitCode, result.StatusUnknown, result.IsError).ShouldBe((true, null, false, true));
        File.Exists(Ran).ShouldBeFalse();
    }

    [Fact]
    public async Task A_part_that_ends_with_125_itself_ran()
    {
        CommandResult result = await RunAsync("backend", "exit 125");

        (result.ExitCode, result.FolderGone).ShouldBe((125, false));
    }

    [Fact]
    public async Task The_folder_is_looked_at_once_the_command_before_it_has_ended()
    {
        // With the lease held: the part before it deletes the folder, and this one was asked for while that ran.
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string go = Path.Combine(_root, "go");
        using System.Diagnostics.Process fifo = System.Diagnostics.Process.Start("mkfifo", go);
        await fifo.WaitForExitAsync(TestContext.Current.CancellationToken);
        Task<CommandResult> first = _runner.RunWatchedAsync(
            Policy, $"cat '{go}'; rm -r backend", Work, TimeSpan.FromMinutes(1), new CommandWatch(new CommandOutput(), null, _ => began.TrySetResult()), TestContext.Current.CancellationToken);
        await began.Task.WaitAsync(TestContext.Current.CancellationToken);

        Task<CommandResult> second = RunAsync("backend", $"echo ran > '{Ran}'");
        await File.WriteAllTextAsync(go, "go", TestContext.Current.CancellationToken);

        (await first).ExitCode.ShouldBe(0);
        (await second).FolderGone.ShouldBeTrue();
        File.Exists(Ran).ShouldBeFalse();
    }

    [Fact]
    public async Task The_top_folder_is_started_as_every_command_is()
    {
        await RunAsync(string.Empty, "true");
        await _runner.RunAsync(Policy, "true", Work, TimeSpan.FromMinutes(1), null, TestContext.Current.CancellationToken);

        _sandbox.Arguments[0].ShouldBe(_sandbox.Arguments[1]);
        _sandbox.Arguments[0].ShouldBe(CommandRunner.Arguments(_sandbox.Platform, Work, Work, "true"));
    }

    /// <summary>What a command in the top folder, and an agent's in any, is started with stays byte for byte as it was before the strict start came.</summary>
    [Fact]
    public void An_ordinary_commands_shell_is_as_it_was() =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\0', CommandRunner.Arguments(Linux, "/a", "/b", "c")))))
            .ShouldBe("afcce994632a5df6de9e5ac854a3b2cfae7d787a3dd2fbc9c87d20faa1ba76cb");

    /// <summary>A strict start differs from an ordinary one, which the hash holds, only in its shell's text, written out here (feature 0054, AC-1).</summary>
    [Fact]
    public async Task A_strict_start_is_an_ordinary_one_with_another_shell()
    {
        await RunAsync("backend", "true");

        string start = Path.Combine(Work, "backend");
        string[] expected = [.. CommandRunner.Arguments(_sandbox.Platform, start, start, "true")];
        expected[3] = StrictShell;
        _sandbox.Arguments.ShouldHaveSingleItem().ShouldBe(expected);
    }

    private async Task ShouldRunNowhereAsync(string folder)
    {
        bool began = false;
        CommandResult result = await RunAsync(folder, $"echo ran > '{Ran}'", () => began = true);

        (result.FolderGone, result.ExitCode, result.StatusUnknown, result.IsError).ShouldBe((true, null, false, true));
        File.Exists(Ran).ShouldBeFalse();
        began.ShouldBeFalse();
    }

    private Task<CommandResult> RunAsync(string folder, string command, Action? began = null) =>
        _runner.RunInFolderAsync(Policy, command, folder, TimeSpan.FromMinutes(1), new CommandWatch(new CommandOutput(), null, _ => began?.Invoke()), TestContext.Current.CancellationToken);
}
