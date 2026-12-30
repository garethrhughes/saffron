using System.Text;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>Feature 0051, infosec of ce897a38, M-1: what git lists of its index, read on real files. What can't be told counts as held. With real git: <see cref="SnapshotTests"/>.</summary>
public sealed class UnseenEntriesTests : IDisposable
{
    private const string Id = "e69de29bb2d1d6434b8b29ae775ad8c2e48c5391";

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-unseen-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("", false)]
    [InlineData("H 100644 " + Id + " 0\ta.txt\0", false)]
    [InlineData("M 100644 " + Id + " 1\ta.txt\0M 100644 " + Id + " 2\ta.txt\0", false)]
    [InlineData("S 100644 " + Id + " 0\ta.txt\0", true)]
    [InlineData("s 100644 " + Id + " 0\ta.txt\0", true)]
    [InlineData("h 100644 " + Id + " 0\ta.txt\0", true)]
    [InlineData("H 100644 " + Id + " 0\ta.txt\0S 100644 " + Id + " 0\tgone/b.txt\0S 100644 " + Id + " 0\tgone/c.txt\0S 100644 " + Id + " 0\tsrc/d.txt\0", false)]
    [InlineData("S 100644 " + Id + " 0\tgone/b.txt\0S 100644 " + Id + " 0\ta.txt\0", true)]
    [InlineData("H 160000 " + Id + " 0\tempty\0", false)]
    [InlineData("H 160000 " + Id + " 0\tsrc\0", true)]
    [InlineData("H 160000 " + Id + " 0\tlink\0", true)]
    [InlineData("S 100644 " + Id + " 0\tlink/a.txt\0", true)]
    [InlineData("S 100644 " + Id + " 0\t\u00ff.txt\0", true)]
    [InlineData("H 100644 " + Id + " 0\ta.txt", true)]
    [InlineData("H 100644 " + Id + " 0 a.txt\0", true)]
    [InlineData("H 100644 " + Id + " 0\t\0", true)]
    [InlineData("a.txt\0", true)]
    public void Only_a_list_that_can_be_read_and_names_nothing_there_says_no(string listed, bool held)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Paths are looked at through statx.");
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        Directory.CreateDirectory(Path.Combine(_root, "empty"));
        File.WriteAllText(Path.Combine(_root, "a.txt"), "1");
        File.WriteAllText(Path.Combine(_root, "src", "a.txt"), "1");
        File.CreateSymbolicLink(Path.Combine(_root, "link"), "src");

        UnseenEntries.AnyIn(_root, Encoding.Latin1.GetBytes(listed), new StatxFileIdentityReader()).ShouldBe(held);
    }
}
