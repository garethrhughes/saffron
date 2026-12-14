using Microsoft.Win32.SafeHandles;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>No other test opens files while this one counts the process's descriptors.</summary>
[CollectionDefinition(nameof(DescriptorCounting), DisableParallelization = true)]
public sealed class DescriptorCounting;

/// <summary>R-070: the root's descriptor is closed after every open beneath it, whether the file opened, led out or was not there.</summary>
[Collection(nameof(DescriptorCounting))]
public sealed class FileViewDescriptorTests : IDisposable
{
    private const int Rounds = 50;

    private readonly string _root = FolderPaths.Resolved(Directory.CreateTempSubdirectory("saffron-file-view-fds-").FullName)!;

    public FileViewDescriptorTests() => File.WriteAllText(Path.Combine(_root, "plan.md"), "# Plan\n");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Opening_beneath_a_root_leaves_no_descriptor_open()
    {
        StatxFileIdentityReader reader = new();
        OpenEach(reader);
        int before = OpenDescriptors();

        for (int round = 0; round < Rounds; round++)
        {
            OpenEach(reader);
        }

        OpenDescriptors().ShouldBe(before);
    }

    // One that opens, one that leads out of the root (EXDEV) and one that is not there (ENOENT).
    private void OpenEach(StatxFileIdentityReader reader)
    {
        foreach (string relative in new[] { "plan.md", "../outside", "absent" })
        {
            using SafeFileHandle? handle = reader.OpenRegularFile(_root, relative).Handle;
        }
    }

    private static int OpenDescriptors() => Directory.GetFileSystemEntries("/proc/self/fd").Length;
}
