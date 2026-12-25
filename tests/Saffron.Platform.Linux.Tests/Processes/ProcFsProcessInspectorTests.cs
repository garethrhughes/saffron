using System.Diagnostics;
using System.Security.Cryptography;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Processes;

/// <summary>
/// Feature 0003, sections 2.5, 7.2 and 7.4 on real processes: facts from /proc, the running image and its maps, the
/// descendants walk of Y-3, and the kills. Every child is started in its own session and killed afterwards.
/// </summary>
public sealed class ProcFsProcessInspectorTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    private static readonly uint User = new StatxFileIdentityReader().CurrentUserId;

    private readonly ProcFsProcessInspector _inspector = new();
    private readonly List<Process> _started = [];

    public void Dispose()
    {
        foreach (Process process in _started)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            process.Dispose();
        }
    }

    [Fact]
    public void Proc_is_supported_and_names_the_boot()
    {
        _inspector.IsSupported.ShouldBeTrue();
        _inspector.BootId.ShouldNotBeNull().Length.ShouldBe(36);
    }

    [Fact]
    public async Task A_childs_environment_names_are_read_without_their_values()
    {
        ProcessStartInfo start = new("/bin/sh")
        {
            ArgumentList = { "-c", "echo ready; read -r _" },
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        start.Environment.Clear();
        start.Environment["SAFFRON_CANARY_SETTINGS_ENV"] = "value-canary-5b1e";
        start.Environment["PATH"] = "/usr/bin:/bin";
        Process child = Process.Start(start)!;
        _started.Add(child);

        // Between the fork and the exec the child still has this process's environment. The shell says "ready" only once
        // it runs, and then waits on its input: from then on its environment is the one it was started with (issue #19).
        await ReadyAsync(child, "ready");
        IReadOnlyList<string> names = _inspector.EnvironmentNames(child.Id).ShouldNotBeNull();

        names.Order(StringComparer.Ordinal).ShouldBe(["PATH", "SAFFRON_CANARY_SETTINGS_ENV"]);
        names.ShouldNotContain(name => name.Contains("value-canary", StringComparison.Ordinal));
    }

    [Fact]
    public void The_environment_of_no_process_is_none()
    {
        _inspector.EnvironmentNames(0).ShouldBeNull();
        _inspector.EnvironmentNames(int.MaxValue).ShouldBeNull();
    }

    [Fact]
    public void A_child_is_read_with_this_process_as_its_parent_and_its_own_session()
    {
        Process child = StartDetached("/bin/sleep", "30");

        ProcessFacts facts = _inspector.Read(child.Id).ShouldNotBeNull();

        facts.Pid.ShouldBe(child.Id);
        facts.ParentPid.ShouldBe(Environment.ProcessId);
        facts.SessionId.ShouldBe(child.Id);
        facts.GroupId.ShouldBe(child.Id);
        facts.UserId.ShouldBe(User);
        facts.StartTicks.ShouldBeGreaterThan(0UL);
    }

    [Fact]
    public async Task A_name_with_spaces_and_parentheses_does_not_confuse_the_reader()
    {
        string folder = Directory.CreateTempSubdirectory("sfp").FullName;
        try
        {
            // The suite's own program, which does not care what it is called. A copy of a system tool may: where the tools are one
            // binary that looks at its name, a renamed copy exits at once, and the read below raced that exit (issue #45).
            const string Name = "a b) (c";
            string odd = Path.Combine(folder, Name);
            File.CreateSymbolicLink(odd, Path.Combine(AppContext.BaseDirectory, "Fixtures", "wait-for-input.sh"));
            Process child = StartDetached(odd);
            await ReadyAsync(child, "ready");
            (await File.ReadAllTextAsync($"/proc/{child.Id}/comm", TestContext.Current.CancellationToken)).ShouldBe(Name + "\n");

            _inspector.Read(child.Id).ShouldNotBeNull().ParentPid.ShouldBe(Environment.ProcessId);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_process_that_is_not_there_reads_as_null()
    {
        _inspector.Read(int.MaxValue - 1).ShouldBeNull();
        _inspector.OpenImage(int.MaxValue - 1).ShouldBeNull();
        _inspector.MappedFiles(int.MaxValue - 1).ShouldBeNull();
    }

    [Fact]
    public void The_running_image_is_the_executable_that_was_started()
    {
        Process child = StartDetached("/bin/sleep", "30");

        using Stream image = _inspector.OpenImage(child.Id).ShouldNotBeNull();

        Convert.ToHexString(SHA256.HashData(image)).ShouldBe(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ExecutableOf(child.Id)))));
    }

    [Fact]
    public async Task Mapped_files_leave_out_the_kernels_pseudo_entries()
    {
        // Process.Start returns before the kernel has mapped the new program: only one that answers is sure to be there.
        Process child = StartDetached("/bin/cat");
        await child.StandardInput.WriteLineAsync("mapped".AsMemory(), TestContext.Current.CancellationToken);
        await child.StandardInput.FlushAsync(TestContext.Current.CancellationToken);
        await ReadyAsync(child, "mapped");

        IReadOnlyList<string> mapped = _inspector.MappedFiles(child.Id).ShouldNotBeNull();

        mapped.ShouldContain(ExecutableOf(child.Id));
        mapped.ShouldAllBe(path => path.StartsWith('/'));
        mapped.ShouldNotContain(path => path.StartsWith('['));
        mapped.Distinct(StringComparer.Ordinal).Count().ShouldBe(mapped.Count);
    }

    [Theory]
    [InlineData("7f00-7f10 r-xp 00000000 08:01 1234                       /usr/lib/libc.so.6", "/usr/lib/libc.so.6")]
    [InlineData("7f00-7f10 r-xp 00000000 08:01 1234                       /opt/a b/lib.so", "/opt/a b/lib.so")]
    [InlineData("7f00-7f10 rw-p 00000000 00:00 0                          [heap]", null)]
    [InlineData("7f00-7f10 r-xp 00000000 00:00 0                          [vdso]", null)]
    [InlineData("7f00-7f10 rw-p 00000000 00:00 0", null)]
    public void A_maps_line_names_its_file_and_nothing_else(string line, string? expected)
    {
        ProcFsProcessInspector.MappedPath(line).ShouldBe(expected);
    }

    [Fact]
    public async Task Descendants_are_found_by_parent_whatever_their_session()
    {
        // The second child leaves the shell's session, as the runtime's per-command shell does (Y-3). It says "left" only
        // after setsid(), and the first child was started before it: when the line arrives both are there (issue #19).
        Process shell = StartDetached("/bin/sh", "-c", "sleep 30 & setsid sh -c 'echo left; exec sleep 31' & wait");
        await ReadyAsync(shell, "left");

        IReadOnlyList<ProcessFacts> descendants = _inspector.Descendants(shell.Id);

        descendants.ShouldAllBe(facts => facts.ParentPid == shell.Id);
        descendants.ShouldContain(facts => facts.SessionId != shell.Id);
    }

    [Fact]
    public async Task In_session_lists_the_users_processes_in_that_session()
    {
        // The child is forked before the shell says "up" (issue #19).
        Process shell = StartDetached("/bin/sh", "-c", "sleep 30 & echo up; wait");
        await ReadyAsync(shell, "up");

        _inspector.InSession(shell.Id, User).ShouldContain(shell.Id);
        _inspector.InSession(shell.Id, User + 1).ShouldBeEmpty();
    }

    [Fact]
    public async Task Killing_the_group_ends_a_grandchild_that_ignores_sigterm()
    {
        // The shell names its child once it has forked it (issue #19); the child inherits the ignored SIGTERM.
        Process shell = StartDetached("/bin/sh", "-c", "trap '' TERM; sleep 600 & echo $!; wait");
        int grandchild = int.Parse((await ReadLineAsync(shell)).ShouldNotBeNull(), System.Globalization.CultureInfo.InvariantCulture);
        _inspector.Descendants(shell.Id).ShouldContain(facts => facts.Pid == grandchild);
        using ProcessExitHandle watched = ProcessExit.Watch(grandchild).ShouldNotBeNull();

        _inspector.KillGroup(shell.Id);

        await watched.EndedAsync(Patience);
        shell.WaitForExit(Patience).ShouldBeTrue();
    }

    [Fact]
    public void Kill_ends_one_process()
    {
        Process child = StartDetached("/bin/sleep", "30");

        _inspector.Kill(child.Id);

        child.WaitForExit(Patience).ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(-42)]
    public void Ids_that_would_signal_more_than_one_process_tree_or_init_are_never_signalled(int id)
    {
        ProcFsProcessInspector.IsSignallable(id).ShouldBeFalse();
    }

    [Fact]
    public void This_process_is_never_signalled()
    {
        ProcFsProcessInspector.IsSignallable(Environment.ProcessId).ShouldBeFalse();
    }

    [Fact]
    public async Task The_sweep_kills_a_recorded_session_and_spares_another()
    {
        // Each child is forked before its shell says "up" (issue #19).
        Process recorded = StartDetached("/bin/sh", "-c", "sleep 30 & echo up; wait");
        Process other = StartDetached("/bin/sh", "-c", "sleep 31 & echo up; wait");
        await ReadyAsync(recorded, "up");
        await ReadyAsync(other, "up");
        ProcessFacts leader = _inspector.Read(recorded.Id).ShouldNotBeNull();
        List<ProcessExitHandle> members = WatchSession(recorded.Id);

        ProcessSweepResult result = ProcessSweep.Run(
            [new ProcessMark(new RunId("run-1"), leader.Pid, leader.SessionId, leader.StartTicks, _inspector.BootId!)], _inspector, User);

        result.Killed.ShouldBe(2);
        recorded.WaitForExit(Patience).ShouldBeTrue();
        try
        {
            await ProcessExit.WhenAllEndedAsync(members, Patience);
        }
        finally
        {
            members.ForEach(member => member.Dispose());
        }

        _inspector.InSession(recorded.Id, User).Count.ShouldBe(0);
        other.HasExited.ShouldBeFalse();
        _inspector.InSession(other.Id, User).Count.ShouldBe(2);
    }

    private Process StartDetached(string file, params string[] arguments)
    {
        ProcessStartInfo start = new(file, arguments)
        {
            StartDetached = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        Process process = Process.Start(start)!;
        _started.Add(process);
        return process;
    }

    /// <summary>The path the kernel names the process's executable by: what its maps say.</summary>
    private static string ExecutableOf(int pid) => File.ResolveLinkTarget($"/proc/{pid}/exe", returnFinalTarget: false)!.FullName;

    /// <summary>
    /// A watch on each process in <paramref name="session"/>, each opened while it is still that session's: a pid that
    /// ended and was reused between the listing and the open is never watched.
    /// </summary>
    private List<ProcessExitHandle> WatchSession(int session)
    {
        List<ProcessExitHandle> watched = [];
        foreach (int pid in _inspector.InSession(session, User))
        {
            if (ProcessExit.Watch(pid) is not ProcessExitHandle handle)
            {
                continue;
            }

            if (_inspector.Read(pid)?.SessionId == session)
            {
                watched.Add(handle);
            }
            else
            {
                handle.Dispose();
            }
        }

        return watched;
    }

    /// <summary>The next line <paramref name="process"/> writes; the patience only turns one never written into a failure.</summary>
    private static async Task<string?> ReadLineAsync(Process process) =>
        await process.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(Patience, TestContext.Current.CancellationToken);

    /// <summary>Waits for <paramref name="process"/> to write <paramref name="line"/>, the definite signal that it got that far.</summary>
    private static async Task ReadyAsync(Process process, string line) => (await ReadLineAsync(process)).ShouldBe(line);
}
