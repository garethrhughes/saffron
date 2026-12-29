using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// R-070: the root's descriptor is closed after every open beneath it, whether the file opened, led out, was a folder or was not there. Only descriptors that lead
/// into this test's own folder count: the rest of the process opens and closes its own meanwhile.
/// </summary>
public sealed class FileViewDescriptorTests : IDisposable
{
    private const int Rounds = 50;

    private readonly string _own = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-file-view-fds-").FullName)!;
    private readonly string _root;
    private readonly StatxFileIdentityReader _reader = new();

    public FileViewDescriptorTests()
    {
        _root = Path.Combine(_own, "root");
        Directory.CreateDirectory(Path.Combine(_root, "folder"));
        File.WriteAllText(Path.Combine(_root, "plan.md"), "# Plan\n");
        File.WriteAllText(Path.Combine(_own, "outside"), "outside\n");
    }

    public void Dispose() => Directory.Delete(_own, recursive: true);

    [Fact]
    public void Opening_beneath_a_root_leaves_no_descriptor_open()
    {
        for (int round = 0; round < Rounds; round++)
        {
            OpenEach();
        }

        Left().ShouldBeEmpty();
    }

    [Fact]
    public void One_that_is_left_open_is_seen()
    {
        using (_reader.OpenRegularFile(_root, "plan.md").Handle.ShouldNotBeNull())
        {
            Left().ShouldBe([Path.Combine(_root, "plan.md")]);
        }

        Left().ShouldBeEmpty();
    }

    /// <summary>Feature 0051, infosec L-6: a link on the way is refused even when it stays beneath the root.</summary>
    [Fact]
    public void Opening_without_links_refuses_one_on_the_way_and_one_at_the_end()
    {
        File.WriteAllText(Path.Combine(_root, "folder", "marker"), "x");
        Directory.CreateSymbolicLink(Path.Combine(_root, "linked"), "folder");
        File.CreateSymbolicLink(Path.Combine(_root, "folder", "last"), "marker");

        using (_reader.OpenWithoutLinks(_root, "folder/marker").Handle.ShouldNotBeNull())
        {
        }

        _reader.OpenWithoutLinks(_root, "linked/marker").Handle.ShouldBeNull();
        _reader.OpenWithoutLinks(_root, "folder/last").Handle.ShouldBeNull();
        _reader.OpenWithoutLinks(_root, "../outside").Handle.ShouldBeNull();
        Left().ShouldBeEmpty();
    }

    [Fact]
    public async Task What_others_open_and_close_meanwhile_isnt_counted()
    {
        string elsewhere = Path.GetTempFileName();
        using CancellationTokenSource over = new();
        TaskCompletionSource begun = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task others = Task.Run(
            () =>
            {
                while (!over.IsCancellationRequested)
                {
                    using SafeFileHandle one = File.OpenHandle(elsewhere);
                    using SafeFileHandle another = File.OpenHandle(elsewhere);
                    begun.TrySetResult();
                }
            },
            TestContext.Current.CancellationToken);
        try
        {
            await begun.Task.WaitAsync(TestContext.Current.CancellationToken);
            using SafeFileHandle held = File.OpenHandle(elsewhere);

            for (int round = 0; round < Rounds; round++)
            {
                OpenEach();
                Left().ShouldBeEmpty();
            }
        }
        finally
        {
            await over.CancelAsync();
            await others;
            File.Delete(elsewhere);
        }
    }

    // One that opens, one that leads out of the root (EXDEV), one that is a folder and one that is not there (ENOENT).
    private void OpenEach()
    {
        foreach (string relative in new[] { "plan.md", "../outside", "folder", "absent" })
        {
            using SafeFileHandle? handle = _reader.OpenRegularFile(_root, relative).Handle;
        }
    }

    /// <summary>Where each open descriptor leads that leads into this test's folder. One that is closed as it is looked at leads nowhere, and isn't one that was left.</summary>
    private string[] Left() =>
        [.. Directory.GetFileSystemEntries("/proc/self/fd").Select(each => new FileInfo(each).LinkTarget).OfType<string>().Where(target => target.StartsWith(_own, StringComparison.Ordinal))];
}
