using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// What bwrap's own messages on its control stream are read as (feature 0006, section 3.2). The lines are bwrap 0.9.0's
/// and 0.11.1's, as printed on Ubuntu 24.04 with its default AppArmor restriction and no profile for bwrap (CI run
/// 47000338274; and here with a copy of bwrap that no profile names).
/// </summary>
public sealed class SandboxReasonTests
{
    private readonly LinuxCommandSandbox _sandbox = new(NullLogger<LinuxCommandSandbox>.Instance);

    [Theory]
    [InlineData("saffron: scoped exec: Landlock refused the scope (-2147024809)\n")]
    [InlineData("saffron: scoped exec: bwrap could not be started (2)\n")]
    public void The_scoped_starts_own_refusal_is_read_as_the_scope_unavailable(string control)
    {
        // Infosec R2-2: the wrapper's line (it exits 126 with it) is a sandbox refusal, never an ordinary result.
        _sandbox.ReasonFor(control).ShouldBe(SandboxReasons.ScopeUnavailable);
    }

    [Theory]
    [InlineData("bwrap: setting up uid map: Permission denied\n")]
    [InlineData("bwrap: loopback: Failed RTM_NEWADDR: Operation not permitted\n")]
    [InlineData("bwrap: Creating new namespace failed: Operation not permitted\n")]
    public void A_user_namespace_without_its_privileges_is_user_namespaces_off(string control)
    {
        _sandbox.ReasonFor(control).ShouldBe(SandboxReasons.NamespacesOff);
    }

    [Fact]
    public void An_option_bwrap_does_not_know_is_bwrap_too_old()
    {
        _sandbox.ReasonFor("bwrap: Unknown option --clearenv\n").ShouldBe(SandboxReasons.BwrapTooOld);
    }

    [Fact]
    public void Any_other_message_of_bwrap_is_a_start_failure()
    {
        _sandbox.ReasonFor("bwrap: Can't mount proc on /newroot/proc: Device or resource busy\n").ShouldBe(SandboxReasons.StartFailed);
    }

    // Issue #63: bwrap 0.11.1's lines, as printed when a covered host socket closed before its cover was laid (load runs, 2026-12-23).
    [Theory]
    [InlineData("bwrap: Can't mkdir parents for /shown/a/s.sock: Read-only file system\n", "/shown/a/s.sock")]
    [InlineData("bwrap: Can't create file at /shown/a/s.sock: Read-only file system\n", "/shown/a/s.sock")]
    [InlineData("bwrap: Can't bind mount /bindfileqDaUfS on /newroot/shown/a/s.sock: Unable to find \"/newroot/shown/a/s.sock\" in mount table\n", "/shown/a/s.sock")]
    [InlineData("bwrap: Can't bind mount /bindfileqDaUfS on /newroot/shown/a/s.sock: Unable to remount destination \"/newroot/shown/a/s.sock\" with correct flags: No such file or directory\n", "/shown/a/s.sock")]
    [InlineData("bwrap: Can't find source path /work/run: No such file or directory\n", "/work/run")]
    [InlineData("bwrap: Can't create file at /shown/a/s.sock.d: Read-only file system\n", null)]
    [InlineData("bwrap: Can't create file at /etc/other: Read-only file system\n", null)]
    [InlineData("bwrap: Creating new namespace failed: Operation not permitted\nbwrap: Can't create file at /shown/a/s.sock: Read-only file system\n", null)]
    [InlineData("said by a command: Can't create file at /shown/a/s.sock: Read-only file system\n", null)]
    public void Only_bwraps_own_first_line_naming_a_covered_socket_says_it_stopped_there(string control, string? path)
    {
        LinuxCommandSandbox.CoverIn(control, ["/shown/a/s.sock", "/work/run"]).ShouldBe(path);
    }

    [Fact]
    public void A_covered_socket_a_mask_and_each_folder_pinned_above_one_may_go()
    {
        ToolchainMounts mounts = new([], [], [new MaskedFile("/work/keys/token", 9)], [])
        {
            CoveredSockets = [new MaskedFile("/work/run/a/s.sock", 10), new MaskedFile("/shown/b.sock", 11)],
            Pinned = ["/work/keys", "/work/run", "/work/run/a"],
        };

        IReadOnlyList<string> places = LinuxCommandSandbox.PlacesThatMayGo(mounts, [new SandboxFile("/shown/.git/config", ""), new SandboxFile("/run/saffron-git-excludes", "")], ["/shown/.git/logs"]);

        places.ShouldBe(["/work/run/a/s.sock", "/shown/b.sock", "/work/keys", "/work/run", "/work/run/a", "/work/keys/token", "/shown/.git/config", "/shown/.git/logs"]);
        LinuxCommandSandbox.CoverIn("bwrap: Can't find source path /work/run/a: No such file or directory\n", places).ShouldBe("/work/run/a");
    }

    /// <summary>Feature 0056, AC-20a: bwrap names the user's file, not the place it is laid over.</summary>
    [Fact]
    public void A_hidden_file_may_go_by_its_place_and_by_its_path_on_the_host()
    {
        ToolchainMounts mounts = new([], [], [], []);

        LinuxCommandSandbox.PlacesThatMayGo(mounts, [new SandboxFile("/home/u/.sdk/.env", "") { Over = "/opt/sdk/.env" }], []).ShouldBe(["/home/u/.sdk/.env", "/opt/sdk/.env"]);
    }

    [Fact]
    public void A_hidden_file_seen_at_two_places_is_laid_over_at_both_and_counted_once()
    {
        IReadOnlyList<string> mounts = ["--ro-bind", "/", "/", "--tmpfs", "/home/u", "--ro-bind", "/opt/sdk", "/home/u/.sdk", "--chdir", "/w"];

        (IReadOnlyList<SandboxFile> places, int files) = LinuxCommandSandbox.Hidden(["/opt/sdk/.env", "/w/.env", "/home/u/.env"], mounts);

        places.Select(place => (place.Path, place.Over)).ShouldBe([("/opt/sdk/.env", "/opt/sdk/.env"), ("/home/u/.sdk/.env", "/opt/sdk/.env"), ("/w/.env", "/w/.env")]);
        files.ShouldBe(2);
    }

    [Fact]
    public void A_descriptor_bwrap_names_is_read_as_the_folder_held_by_it()
    {
        // bwrap 0.11.1's line for a folder removed once it was held (ADR 0081).
        Dictionary<string, int> held = new() { ["/work/a"] = 7, ["/work/a/.git"] = 71 };

        LinuxCommandSandbox.CoverIn("bwrap: Can't find source path /proc/self/fd/7: No such file or directory\n", ["/work/a", "/work/a/.git"], held).ShouldBe("/work/a");
        LinuxCommandSandbox.CoverIn("bwrap: Can't find source path /proc/self/fd/71: No such file or directory\n", ["/work/a", "/work/a/.git"], held).ShouldBe("/work/a/.git");
        LinuxCommandSandbox.CoverIn("bwrap: Can't find source path /proc/self/fd/8: No such file or directory\n", ["/work/a", "/work/a/.git"], held).ShouldBeNull();
        LinuxCommandSandbox.CoverIn("said: Can't find source path /proc/self/fd/7: No such file or directory\n", ["/work/a"], held).ShouldBeNull();
    }

    [Fact]
    public void A_control_stream_without_a_message_of_bwrap_names_no_reason()
    {
        _sandbox.ReasonFor("saffron-dir /work\n").ShouldBeNull();
    }
}
