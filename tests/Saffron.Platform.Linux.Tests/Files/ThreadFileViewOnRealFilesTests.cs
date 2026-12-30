using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Microsoft.Win32.SafeHandles;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Threads;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// Infosec over streams A and D, M-2: the file view opens a path without following a link and without waiting, then checks
/// the open file itself, so a pipe or a device swapped in after the look is refused, never waited on. R-070: it opens beneath
/// the root with openat2, so a folder on the way swapped for a link out of the root opens nothing. Each call here runs on the
/// test's own thread; the reader's open(2) and openat2(2) are wrapped so that one asked for without O_NONBLOCK or O_NOFOLLOW
/// fails the test before it reaches the pipe, instead of waiting there, and each records what it opened. Nothing waits on time.
/// </summary>
public sealed class ThreadFileViewOnRealFilesTests : IDisposable
{
    private const int NoSuchSystemCall = 38;
    private const int NotPermitted = 1;

    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-file-view-real-").FullName)!;

    // Where every descriptor the reader opened pointed, as /proc/self/fd names it.
    private readonly List<string> _opened = [];

    // Every path asked of open(2), the fallback opener.
    private readonly List<string> _openedWithoutBeneath = [];

    private readonly StatxFileIdentityReader _reader;

    public ThreadFileViewOnRealFilesTests()
    {
        File.WriteAllText(Path.Combine(_root, "plan.md"), "# Plan\n");
        _reader = new(Open, OpenBeneath);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Every open of a file first proves it cannot wait or follow a link: a flag lost fails the test here, at once, rather
    // than leaving the open on a pipe waiting for a writer that never comes.
    private int Open(string path, int flags)
    {
        (flags & StatxFileIdentityReader.NeverWaitsOrFollows).ShouldBe(StatxFileIdentityReader.NeverWaitsOrFollows);
        _openedWithoutBeneath.Add(path);
        return Recorded(StatxFileIdentityReader.SystemOpen(path, flags));
    }

    // As Open, and a file is opened only beneath its root; the root's own open (O_PATH) reads nothing.
    private int OpenBeneath(int directory, string path, int flags, ulong resolve)
    {
        if ((flags & StatxFileIdentityReader.PathOnly) == 0)
        {
            (flags & StatxFileIdentityReader.NeverWaitsOrFollows).ShouldBe(StatxFileIdentityReader.NeverWaitsOrFollows);
            (resolve & StatxFileIdentityReader.ResolveBeneath).ShouldBe(StatxFileIdentityReader.ResolveBeneath);
        }

        return Recorded(StatxFileIdentityReader.SystemOpenBeneath(directory, path, flags, resolve));
    }

    private int Recorded(int descriptor)
    {
        if (descriptor >= 0)
        {
            _opened.Add(new FileInfo($"/proc/self/fd/{descriptor}").LinkTarget ?? "unnamed");
        }

        return descriptor;
    }

    // The root opens beneath nothing; the file's openat2 fails with error.
    private static StatxFileIdentityReader.OpenBeneath FailingFileOnly(int error) => (directory, path, flags, resolve) =>
    {
        if ((flags & StatxFileIdentityReader.PathOnly) != 0)
        {
            return StatxFileIdentityReader.SystemOpenBeneath(directory, path, flags, resolve);
        }

        Marshal.SetLastPInvokeError(error);
        return -1;
    };

    // As a kernel before 5.6 (ENOSYS) or a seccomp filter that refuses the call (EPERM) answers openat2.
    private static StatxFileIdentityReader.OpenBeneath Failing(int error) => (_, _, _, _) =>
    {
        Marshal.SetLastPInvokeError(error);
        return -1;
    };

    [Fact]
    public void A_regular_file_opens_read_only()
    {
        FileOpening opening = _reader.OpenRegularFile(_root, "plan.md");
        using SafeFileHandle handle = opening.Handle.ShouldNotBeNull();
        opening.Links.ShouldBe(1ul);
        byte[] read = new byte[16];

        RandomAccess.Read(handle, read, 0).ShouldBe(7);
    }

    /// <summary>Feature 0051, infosec L-6: where openat2 is missing a link on the way is still refused, by a look at each step.</summary>
    [Fact]
    public void Without_openat2_a_link_on_the_way_is_refused_by_a_look()
    {
        const int NoSuchSystemCall = 38;
        Directory.CreateDirectory(Path.Combine(_root, "real"));
        File.WriteAllText(Path.Combine(_root, "real", "marker"), "x");
        Directory.CreateSymbolicLink(Path.Combine(_root, "way"), "real");
        StatxFileIdentityReader reader = new(Open, Failing(NoSuchSystemCall));

        using (reader.OpenWithoutLinks(_root, "real/marker").Handle.ShouldNotBeNull())
        {
        }

        reader.OpenWithoutLinks(_root, "way/marker").Handle.ShouldBeNull();
        reader.OpenWithoutLinks(_root, "real/../plan.md").Handle.ShouldBeNull();
    }

    /// <summary>Feature 0040: a file with a second name says so, opened by either, and with that one gone it has one again.</summary>
    [Fact]
    public void An_open_file_says_how_many_names_it_has()
    {
        string plan = Path.Combine(_root, "plan.md");
        string second = Path.Combine(_root, "second.md");
        ulong Links(string name)
        {
            FileOpening opening = _reader.OpenRegularFile(_root, name);
            opening.Handle.ShouldNotBeNull().Dispose();
            return opening.Links;
        }

        File.CreateHardLink(second, plan);
        (Links("plan.md"), Links("second.md")).ShouldBe((2ul, 2ul));
        File.Delete(second);
        Links("plan.md").ShouldBe(1ul);
    }

    [Fact]
    public void A_pipe_a_link_a_device_a_folder_and_nothing_do_not_open_and_each_says_why()
    {
        // DQ-199: a folder, a pipe or device, and nothing there are told apart.
        string fifo = Path.Combine(_root, "pipe");
        MakeFifo(fifo);
        string link = Path.Combine(_root, "link.md");
        File.CreateSymbolicLink(link, Path.Combine(_root, "plan.md"));
        string device = Path.Combine(_root, "zero");
        File.CreateSymbolicLink(device, "/dev/zero");

        new[] { (_root, "pipe"), (_root, "link.md"), (_root, "zero"), ("/dev", "zero"), (_root, "."), (_root, "absent") }
            .Select(path => _reader.OpenRegularFile(path.Item1, path.Item2)).Select(opening => (opening.Handle is null, opening.Refusal)).ShouldBe(
            [
                (true, FileOpenRefusal.NotRegular), (true, FileOpenRefusal.NotRegular), (true, FileOpenRefusal.NotRegular),
                (true, FileOpenRefusal.NotRegular), (true, FileOpenRefusal.Folder), (true, FileOpenRefusal.Missing),
            ]);
    }

    [Fact]
    public void A_file_the_user_cannot_read_is_not_allowed()
    {
        Assert.SkipWhen(Environment.UserName == "root", "root reads every file");
        string secret = Path.Combine(_root, "secret.md");
        File.WriteAllText(secret, "x");
        File.SetUnixFileMode(secret, UnixFileMode.None);

        _reader.OpenRegularFile(_root, "secret.md").Refusal.ShouldBe(FileOpenRefusal.NotAllowed);
    }

    [Fact]
    public async Task A_pipe_swapped_in_after_the_look_is_not_a_file_and_is_not_waited_on()
    {
        string plan = Path.Combine(_root, "plan.md");
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            File.Delete(plan);
            MakeFifo(plan);
        });

        (await ThreadFileView.ReadAsync("plan.md", [new FileViewRoot(_root)], _reader.OpenRegularFile, Token, windows))
            .ShouldBe(new FileViewRefused(FileViewRefusal.NotAFile));
    }

    [Fact]
    public async Task A_link_to_a_device_swapped_in_after_the_look_is_not_a_file()
    {
        string plan = Path.Combine(_root, "plan.md");
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            File.Delete(plan);
            File.CreateSymbolicLink(plan, "/dev/zero");
        });

        (await ThreadFileView.ReadAsync("plan.md", [new FileViewRoot(_root)], _reader.OpenRegularFile, Token, windows))
            .ShouldBe(new FileViewRefused(FileViewRefusal.NotAFile));
    }

    [Fact]
    public async Task A_folder_on_the_way_swapped_for_a_link_out_of_the_thread_is_outside_the_thread()
    {
        (await ReadWithFolderSwappedForLinkAsync("docs", "/dev", "docs/zero")).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_folder_on_the_way_swapped_for_a_link_to_the_devices_opens_no_device()
    {
        await ReadWithFolderSwappedForLinkAsync("docs", "/dev", "docs/zero");

        _opened.ShouldNotContain(target => target.StartsWith("/dev/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_root_swapped_for_a_link_to_the_devices_opens_no_device()
    {
        await ReadWithRootSwappedForLinkAsync();

        _opened.ShouldNotContain(target => target.StartsWith("/dev/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_root_swapped_for_a_link_out_of_the_thread_is_outside_the_thread()
    {
        (await ReadWithRootSwappedForLinkAsync()).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public void A_file_openat2_refuses_with_EPERM_is_not_allowed()
    {
        StatxFileIdentityReader reader = new(Open, FailingFileOnly(NotPermitted));

        reader.OpenRegularFile(_root, "plan.md").Refusal.ShouldBe(FileOpenRefusal.NotAllowed);
    }

    [Fact]
    public void A_file_openat2_refuses_with_EPERM_is_never_opened_through_open()
    {
        StatxFileIdentityReader reader = new(Open, FailingFileOnly(NotPermitted));

        reader.OpenRegularFile(_root, "plan.md").Handle?.Dispose();

        _openedWithoutBeneath.ShouldBeEmpty();
    }

    [Fact]
    public void Once_openat2_is_refused_for_a_root_it_is_not_asked_again_and_one_warning_says_so()
    {
        int asked = 0;
        Lines lines = new();
        StatxFileIdentityReader reader = new(Open, (_, _, _, _) =>
        {
            asked++;
            Marshal.SetLastPInvokeError(NoSuchSystemCall);
            return -1;
        }, lines);

        reader.OpenRegularFile(_root, "plan.md").Handle?.Dispose();
        reader.OpenRegularFile(_root, "plan.md").Handle?.Dispose();

        $"{asked} asks; {string.Join(", ", lines.Written)}".ShouldBe("1 asks; (2304, Warning)");
    }

    [Fact]
    public async Task A_folder_on_the_way_swapped_for_a_link_into_the_git_folder_is_outside_the_thread()
    {
        // A link inside the root is followed beneath it, so the open file's real place is what keeps .git out.
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        File.WriteAllText(Path.Combine(_root, ".git", "config"), "[core]\n");

        (await ReadWithFolderSwappedForLinkAsync("docs", ".git", "docs/config")).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Theory]
    [InlineData(NoSuchSystemCall)]
    [InlineData(NotPermitted)]
    public void Where_openat2_is_refused_the_file_opens_through_open(int error)
    {
        StatxFileIdentityReader reader = new(Open, Failing(error));

        using SafeFileHandle handle = reader.OpenRegularFile(_root, "plan.md").Handle.ShouldNotBeNull();

        RandomAccess.Read(handle, new byte[16], 0).ShouldBe(7);
    }

    [Theory]
    [InlineData(NoSuchSystemCall)]
    [InlineData(NotPermitted)]
    public void Where_openat2_is_refused_the_fallback_still_refuses_a_pipe_without_waiting(int error)
    {
        MakeFifo(Path.Combine(_root, "pipe"));
        StatxFileIdentityReader reader = new(Open, Failing(error));

        reader.OpenRegularFile(_root, "pipe").Refusal.ShouldBe(FileOpenRefusal.NotRegular);
    }

    [Fact]
    public void Where_openat2_works_open_is_never_asked()
    {
        using SafeFileHandle? handle = _reader.OpenRegularFile(_root, "plan.md").Handle;

        _openedWithoutBeneath.ShouldBeEmpty();
    }

    [Fact]
    public void The_open_never_waits_and_never_follows_a_link()
    {
        (StatxFileIdentityReader.OpenRegularFlags & StatxFileIdentityReader.NeverWaitsOrFollows).ShouldBe(StatxFileIdentityReader.NeverWaitsOrFollows);
    }

    // The file is there when the view looks; the folder holding it becomes a link to target just before the open.
    private async Task<FileViewResult> ReadWithFolderSwappedForLinkAsync(string folder, string target, string path)
    {
        string swapped = Path.Combine(_root, folder);
        Directory.CreateDirectory(swapped);
        File.WriteAllText(Path.Combine(_root, path), "not a device\n");
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            Directory.Delete(swapped, recursive: true);
            Directory.CreateSymbolicLink(swapped, target);
        });

        return await ThreadFileView.ReadAsync(path, [new FileViewRoot(_root)], _reader.OpenRegularFile, Token, windows);
    }

    // The reports root below the project: its folder swapped for a link to /dev after the root was checked.
    private async Task<FileViewResult> ReadWithRootSwappedForLinkAsync()
    {
        Directory.CreateDirectory(Path.Combine(_root, "reports"));
        File.WriteAllText(Path.Combine(_root, "reports", "zero"), "not a device\n");
        FileViewWindows windows = new(BeforeOpen: () =>
        {
            Directory.Delete(Path.Combine(_root, "reports"), recursive: true);
            Directory.CreateSymbolicLink(Path.Combine(_root, "reports"), "/dev");
        });

        return await ThreadFileView.ReadAsync(Path.Combine(_root, "reports", "zero"), [new FileViewRoot(_root, "reports")], _reader.OpenRegularFile, Token, windows);
    }

    private sealed class Lines : ILogger
    {
        public List<(int Id, LogLevel Level)> Written { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Written.Add((eventId.Id, logLevel));
    }

    private static void MakeFifo(string path)
    {
        using Process made = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path }, UseShellExecute = false })!;
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }
}
