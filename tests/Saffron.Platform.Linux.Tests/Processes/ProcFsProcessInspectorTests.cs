using System.Diagnostics;
using System.Security.Cryptography;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Processes;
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
    public void A_childs_environment_names_are_read_without_their_values()
    {
        ProcessStartInfo start = new("/bin/sleep") { ArgumentList = { "30" }, UseShellExecute = false };
        start.Environment.Clear();
        start.Environment["SAFFRON_CANARY_SETTINGS_ENV"] = "value-canary-5b1e";
        start.Environment["PATH"] = "/usr/bin:/bin";
        Process child = Process.Start(start)!;
        _started.Add(child);

        // Between the fork and the exec the child still has this process's environment: wait for the exec.
        Stopwatch waited = Stopwatch.StartNew();
        IReadOnlyList<string> names = _inspector.EnvironmentNames(child.Id).ShouldNotBeNull();
        while (names.Count != 2 && waited.Elapsed < Patience)
        {
            Thread.Sleep(10);
            names = _inspector.EnvironmentNames(child.Id).ShouldNotBeNull();
        }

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
    public void A_name_with_spaces_and_parentheses_does_not_confuse_the_reader()
    {
        string folder = Directory.CreateTempSubdirectory("sfp").FullName;
        try
        {
            string odd = Path.Combine(folder, "a b) (c");
            File.Copy("/bin/sleep", odd);
            File.SetUnixFileMode(odd, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Process child = StartDetached(odd, "30");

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
    public void Mapped_files_leave_out_the_kernels_pseudo_entries()
    {
        Process child = StartDetached("/bin/sleep", "30");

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
    public void Descendants_are_found_by_parent_whatever_their_session()
    {
        // The second sleep leaves the shell's session, as the runtime's per-command shell does (Y-3).
        Process shell = StartDetached("/bin/sh", "-c", "sleep 30 & setsid sleep 31 & wait");
        // Wait for the second child to have left the session, not only to exist: setsid's child is listed before
        // it calls setsid(), and a fast runner caught it there every time.
        WaitUntil(() => _inspector.Descendants(shell.Id) is { Count: >= 2 } found
                        && found.Any(facts => facts.SessionId != shell.Id));

        IReadOnlyList<ProcessFacts> descendants = _inspector.Descendants(shell.Id);

        descendants.ShouldAllBe(facts => facts.ParentPid == shell.Id);
        descendants.ShouldContain(facts => facts.SessionId != shell.Id);
    }

    [Fact]
    public void In_session_lists_the_users_processes_in_that_session()
    {
        Process shell = StartDetached("/bin/sh", "-c", "sleep 30 & wait");
        WaitUntil(() => _inspector.InSession(shell.Id, User).Count >= 2);

        _inspector.InSession(shell.Id, User).ShouldContain(shell.Id);
        _inspector.InSession(shell.Id, User + 1).ShouldBeEmpty();
    }

    [Fact]
    public void Killing_the_group_ends_a_grandchild_that_ignores_sigterm()
    {
        Process shell = StartDetached("/bin/sh", "-c", "trap '' TERM; sleep 600 & wait");
        WaitUntil(() => _inspector.Descendants(shell.Id).Count >= 1);
        int grandchild = _inspector.Descendants(shell.Id)[0].Pid;

        _inspector.KillGroup(shell.Id);

        WaitUntil(() => IsGone(grandchild));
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
    public void The_sweep_kills_a_recorded_session_and_spares_another()
    {
        Process recorded = StartDetached("/bin/sh", "-c", "sleep 30 & wait");
        Process other = StartDetached("/bin/sh", "-c", "sleep 31 & wait");
        WaitUntil(() => _inspector.InSession(recorded.Id, User).Count >= 2 && _inspector.InSession(other.Id, User).Count >= 2);
        ProcessFacts leader = _inspector.Read(recorded.Id).ShouldNotBeNull();

        ProcessSweepResult result = ProcessSweep.Run(
            [new ProcessMark(new RunId("run-1"), leader.Pid, leader.SessionId, leader.StartTicks, _inspector.BootId!)], _inspector, User);

        result.Killed.ShouldBe(2);
        recorded.WaitForExit(Patience).ShouldBeTrue();
        WaitUntil(() => _inspector.InSession(recorded.Id, User).Count == 0);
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

    private static bool IsGone(int pid) => !Directory.Exists("/proc/" + pid) || File.ReadAllText($"/proc/{pid}/stat").Contains(") Z ", StringComparison.Ordinal);

    /// <summary>The path the kernel names the process's executable by: what its maps say.</summary>
    private static string ExecutableOf(int pid) => File.ResolveLinkTarget($"/proc/{pid}/exe", returnFinalTarget: false)!.FullName;

    private static void WaitUntil(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > Patience)
            {
                throw new TimeoutException("The processes did not reach the state the test waits for.");
            }

            Thread.Sleep(10);
        }
    }
}
