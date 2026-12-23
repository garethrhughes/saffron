using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Feature 0039, "The file": an absolute path or a name on the user's PATH, found without a shell.</summary>
public sealed class CommandPathTests : IDisposable
{
    private const UnixFileMode Runs = UnixFileMode.UserRead | UnixFileMode.UserExecute;

    private readonly string _root = Directory.CreateTempSubdirectory("saffron-path-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_name_is_the_first_program_of_that_name_on_the_path()
    {
        MakeFile("one/tool", UnixFileMode.UserRead);
        Directory.CreateDirectory(Path.Combine(_root, "two", "tool"));
        string third = MakeFile("three/tool", Runs);
        MakeFile("four/tool", Runs);

        CommandPath.Find("tool", $"{_root}/none:{_root}/one:{_root}/two:{_root}/three:{_root}/four").ShouldBe(third);
    }

    [Fact]
    public void A_link_is_found_by_its_own_name()
    {
        string program = MakeFile("real/manager", Runs);
        string shim = Path.Combine(_root, "tool");
        File.CreateSymbolicLink(shim, program);

        CommandPath.Find("tool", _root).ShouldBe(shim);
        CommandPath.Find(shim, null).ShouldBe(shim);
    }

    /// <summary>An empty or relative entry means the folder the program is started in, which the server can write to.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(":")]
    [InlineData(".")]
    [InlineData("bin")]
    [InlineData(null)]
    public void An_entry_that_is_not_absolute_is_passed_over(string? path)
    {
        string relative = Path.GetRelativePath(Environment.CurrentDirectory, _root);
        MakeFile("tool", Runs);

        CommandPath.Find("tool", path).ShouldBeNull();
        CommandPath.Find("tool", relative).ShouldBeNull();
    }

    [Fact]
    public void An_absolute_path_is_the_program_there_or_nothing()
    {
        string program = MakeFile("tool", Runs);
        string text = MakeFile("text", UnixFileMode.UserRead);

        CommandPath.Find(program, null).ShouldBe(program);
        CommandPath.Find(text, _root).ShouldBeNull();
        CommandPath.Find(_root, _root).ShouldBeNull();
        CommandPath.Find(Path.Combine(_root, "gone"), _root).ShouldBeNull();
        CommandPath.Find("./tool", _root).ShouldBeNull();
    }

    private string MakeFile(string name, UnixFileMode mode)
    {
        string path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "#!/bin/sh\n");
        File.SetUnixFileMode(path, mode);
        return path;
    }
}
