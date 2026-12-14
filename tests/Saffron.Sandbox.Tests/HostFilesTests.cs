using System.Diagnostics;
using System.Globalization;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0023, round 6 (review m-A, m-B): <see cref="SystemHostFiles.Blocking"/> and the owner <c>statx</c> gives, on the
/// host's own files, as the cover reads them to decide whether a command could <c>chmod</c> a locked folder back.
/// </summary>
[HostOnly(HostNeed.HostUsersAndGroups)]
public sealed class HostFilesTests : IDisposable
{
    private const UnixFileMode Open = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _root = Directory.CreateDirectory(Path.Combine("/var/tmp", "saffron-hostfiles-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly List<string> _locked = [];
    private readonly SystemHostFiles _files = new(mounts: null);

    public void Dispose()
    {
        // Outermost first, so each inner one can be reached to open it.
        _locked.Reverse();
        _locked.ForEach(folder => File.SetUnixFileMode(folder, Open));
        Directory.Delete(_root, recursive: true);
    }

    private string Locked(string folder)
    {
        File.SetUnixFileMode(folder, UnixFileMode.None);
        _locked.Add(folder);
        return folder;
    }

    [Fact]
    public void The_folder_blocking_a_path_is_the_first_this_user_cannot_search_with_its_owner()
    {
        string locked = Directory.CreateDirectory(Path.Combine(_root, "locked")).FullName;
        ulong inode = Posix.Lstat(locked)!.Value.Inode;
        Locked(locked);

        EntryStat blocking = _files.Blocking(Path.Combine(locked, "s.sock")).ShouldNotBeNull();

        (blocking.Inode, blocking.Uid).ShouldBe((inode, Posix.EffectiveUser));
    }

    [Fact]
    public void Of_two_locked_folders_on_the_way_the_outer_one_blocks()
    {
        string inner = Directory.CreateDirectory(Path.Combine(_root, "outer", "inner")).FullName;
        string outer = Path.GetDirectoryName(inner)!;
        ulong inode = Posix.Lstat(outer)!.Value.Inode;
        Locked(inner);
        Locked(outer);

        _files.Blocking(Path.Combine(inner, "s.sock")).ShouldNotBeNull().Inode.ShouldBe(inode);
    }

    [Fact]
    public void A_path_through_a_missing_folder_has_nothing_blocking_it()
    {
        _files.Blocking(Path.Combine(_root, "missing", "s.sock")).ShouldBeNull();
    }

    [Fact]
    public void A_files_owner_is_its_user_not_its_group()
    {
        // A uid read from the gid's offset would give the group here: a supplementary group whose id is not this user's.
        uint user = Posix.EffectiveUser;
        uint? group = Groups().FirstOrDefault(id => id != user && id != Primary());
        Assert.SkipWhen(group is null, "This user has no supplementary group whose id differs from its own.");
        string folder = Directory.CreateDirectory(Path.Combine(_root, "grouped")).FullName;
        Run("chgrp", group!.Value.ToString(CultureInfo.InvariantCulture), folder).ShouldBe(0);

        Posix.Lstat(folder).ShouldNotBeNull().Uid.ShouldBe(user);
    }

    private static uint Primary() => uint.Parse(Output("id", "-g").Trim(), CultureInfo.InvariantCulture);

    private static List<uint?> Groups() =>
        [.. Output("id", "-G").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(id => (uint?)uint.Parse(id, CultureInfo.InvariantCulture))];

    private static string Output(string program, string argument)
    {
        using Process process = Process.Start(new ProcessStartInfo(program, argument) { RedirectStandardOutput = true })!;
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output;
    }

    private static int Run(string program, params string[] arguments)
    {
        ProcessStartInfo start = new(program);
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        process.WaitForExit();
        return process.ExitCode;
    }
}
