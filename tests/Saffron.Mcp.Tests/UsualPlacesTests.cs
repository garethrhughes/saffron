using System.Runtime.Versioning;
using Saffron.Core.Connections;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>Issue #86, AC-48: the fixed folders under the user's home, in their order, and nothing agents could change.</summary>
[SupportedOSPlatform("linux")]
public sealed class UsualPlacesTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("saffron-home-").FullName;
    private readonly List<string> _agents = [];

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private string? Find(string name) => UsualPlaces.Find(name, _home, $"{_home}/onpath", new AgentFolders(() => _agents), new StatxFileIdentityReader().OpenRegularFile);

    [Fact]
    public void The_folders_are_looked_in_one_after_the_other()
    {
        string[] places = [".asdf/shims", ".local/share/mise/shims", ".volta/bin", ".local/bin", ".cargo/bin", ".bun/bin"];
        Find("npx").ShouldBeNull();
        foreach (string place in places.Reverse())
        {
            string made = Make($"{place}/npx");
            Find("npx").ShouldBe(made);
        }

        Make("onpath/uvx");
        Find("uvx").ShouldBeNull("only these folders");
    }

    [Fact]
    public void What_can_not_be_run_is_passed_over()
    {
        File.SetUnixFileMode(Make(".asdf/shims/npx"), UnixFileMode.UserRead);
        Directory.CreateDirectory(Path.Combine(_home, ".volta/bin/npx"));

        Find("npx").ShouldBeNull();
        string made = Make(".bun/bin/npx");
        Find("npx").ShouldBe(made);
    }

    /// <summary>The rule a start has for the program itself: where it is, where its links lead, and what its first line says it is run by.</summary>
    [Theory]
    [InlineData("in")]
    [InlineData("link")]
    [InlineData("script")]
    public void What_agents_can_change_is_never_offered(string how)
    {
        string theirs = Make("code/site/run");
        _agents.Add(Path.Combine(_home, "code/site"));
        if (how == "in")
        {
            _agents.Add(Path.Combine(_home, ".asdf"));
            Make(".asdf/shims/npx");
        }
        else if (how == "link")
        {
            Directory.CreateDirectory(Path.Combine(_home, ".asdf/shims"));
            File.CreateSymbolicLink(Path.Combine(_home, ".asdf/shims/npx"), theirs);
        }
        else
        {
            Make(".asdf/shims/npx", $"#!{theirs}\n");
        }

        Find("npx").ShouldBeNull();
        string next = Make(".cargo/bin/npx");
        Find("npx").ShouldBe(next);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("../shims/npx")]
    [InlineData("a/npx")]
    public void Only_a_bare_name_is_looked_for(string name)
    {
        Make(".asdf/shims/npx");
        Make(".asdf/shims/a/npx");
        Find(name).ShouldBeNull();
        UsualPlaces.Find("npx", null, null, new AgentFolders(() => []), new StatxFileIdentityReader().OpenRegularFile).ShouldBeNull();
        UsualPlaces.Find("npx", "home", null, new AgentFolders(() => []), new StatxFileIdentityReader().OpenRegularFile).ShouldBeNull();
    }

    private string Make(string name, string text = "#!/bin/sh\n")
    {
        string path = Path.Combine(_home, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
