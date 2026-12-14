using System.Diagnostics;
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
/// the open file itself, so a pipe or a device swapped in after the look is refused, never waited on. Each call here runs on
/// the test's own thread; the reader's open(2) is wrapped so that one asked for without O_NONBLOCK or O_NOFOLLOW fails
/// the test before it reaches the pipe, instead of waiting there. Nothing waits on time.
/// </summary>
public sealed class ThreadFileViewOnRealFilesTests : IDisposable
{
    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-file-view-real-").FullName)!;
    // Every open first proves it cannot wait or follow a link: a flag lost fails the test here, at once, rather than
    // leaving the open on a pipe waiting for a writer that never comes.
    private readonly StatxFileIdentityReader _reader = new((path, flags) =>
    {
        (flags & StatxFileIdentityReader.NeverWaitsOrFollows).ShouldBe(StatxFileIdentityReader.NeverWaitsOrFollows);
        return StatxFileIdentityReader.SystemOpen(path, flags);
    });

    public ThreadFileViewOnRealFilesTests() => File.WriteAllText(Path.Combine(_root, "plan.md"), "# Plan\n");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void A_regular_file_opens_read_only()
    {
        using SafeFileHandle handle = _reader.OpenRegularFile(Path.Combine(_root, "plan.md")).ShouldNotBeNull();
        byte[] read = new byte[16];

        RandomAccess.Read(handle, read, 0).ShouldBe(7);
    }

    [Fact]
    public void A_pipe_a_link_a_device_a_folder_and_nothing_do_not_open()
    {
        string fifo = Path.Combine(_root, "pipe");
        MakeFifo(fifo);
        string link = Path.Combine(_root, "link.md");
        File.CreateSymbolicLink(link, Path.Combine(_root, "plan.md"));
        string device = Path.Combine(_root, "zero");
        File.CreateSymbolicLink(device, "/dev/zero");

        new[] { fifo, link, device, "/dev/zero", _root, Path.Combine(_root, "absent") }
            .Select(_reader.OpenRegularFile).ShouldAllBe(handle => handle == null);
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
    public void The_open_never_waits_and_never_follows_a_link()
    {
        (StatxFileIdentityReader.OpenRegularFlags & StatxFileIdentityReader.NeverWaitsOrFollows).ShouldBe(StatxFileIdentityReader.NeverWaitsOrFollows);
    }

    private static void MakeFifo(string path)
    {
        using Process made = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path }, UseShellExecute = false })!;
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }
}
