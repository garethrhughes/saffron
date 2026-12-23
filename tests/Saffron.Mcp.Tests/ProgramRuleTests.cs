using Saffron.Core.Connections;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Mcp.Tests;

/// <summary>
/// Infosec over stream A, F-2: agents write in a project, a worktree and a Scratchpad, so a program or script there would be an agent's own
/// code run as the user, outside the sandbox.
/// </summary>
public sealed class ProgramRuleTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-rule-").FullName;
    private readonly string _outside;
    private readonly string _inside;

    public ProgramRuleTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "project"));
        Directory.CreateDirectory(Path.Combine(_root, "home", "bin"));
        Directory.CreateDirectory(Path.Combine(_root, "data", "connections", "notes"));
        _outside = Script("home/bin/tool", "#!/bin/sh");
        _inside = Script("project/tool", "#!/bin/sh");
        File.CreateSymbolicLink(Path.Combine(_root, "home", "bin", "linked"), _inside);
        File.CreateSymbolicLink(Path.Combine(_root, "project", "out"), _outside);
        File.CreateSymbolicLink(Path.Combine(_root, "home", "bin", "through"), Path.Combine(_root, "project", "out"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "home", "code"), Path.Combine(_root, "project"));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void A_program_outside_every_agents_folder_is_let_be()
    {
        Refused(_outside, "mcp", "--port=1", "https://example.com/project/tool", "-", "", "--config=" + _root + "/home/config.json", "/usr:/bin").ShouldBeFalse();
        Refused("/bin/sh", "-c", "true").ShouldBeFalse();
    }

    [Theory]
    [InlineData("project/tool")]
    [InlineData("home/bin/linked")]
    [InlineData("home/bin/through")]
    [InlineData("home/code/tool")]
    [InlineData("home/../project/tool")]
    public void A_program_in_one_or_reached_through_one_is_refused(string program) => Refused(Path.Combine(_root, program)).ShouldBeTrue();

    [Theory]
    [InlineData("{0}/project/server.py")]
    [InlineData("--config={0}/project/server.json")]
    [InlineData("-c{0}/project/server.json")]
    [InlineData("{0}/home/bin/linked")]
    [InlineData("--dir={0}/home/code/sub")]
    [InlineData("/usr/lib:{0}/project/lib")]
    [InlineData("PYTHONPATH=/usr/lib,{0}/project/lib")]
    [InlineData("file://{0}/project/server.mjs")]
    [InlineData("../../../project/server.py")]
    [InlineData("{0}/my project/server.py")]
    [InlineData("../../../my project/server.py")]
    [InlineData("{0}/my project/a=b.py")]
    [InlineData("--config={0}/my project/x")]
    [InlineData("--config=../../../my project/x")]
    public void An_argument_that_leads_into_one_is_refused(string argument) => Refused("/bin/sh", "x", argument.Replace("{0}", _root, StringComparison.Ordinal)).ShouldBeTrue();

    /// <summary>A script's first line names the program that runs it: a virtual environment in a project is an agent's to change.</summary>
    [Theory]
    [InlineData("#!{0}/project/venv/bin/python")]
    [InlineData("#! {0}/project/tool -x")]
    [InlineData("#!/usr/bin/env -S {0}/project/tool x")]
    [InlineData("#!/usr/bin/env projecttool")]
    [InlineData("#!{0}/home/bin/nested")]
    public void A_script_run_by_a_program_in_one_is_refused(string first)
    {
        Script("project/projecttool", "#!/bin/sh");
        Script("home/bin/nested", $"#!{_root}/project/tool");
        string script = Script("home/bin/script", first.Replace("{0}", _root, StringComparison.Ordinal));

        Refused(script).ShouldBeTrue();
        Refused("/bin/sh", script).ShouldBeTrue();
    }

    [Fact]
    public void A_path_that_cannot_be_followed_is_refused()
    {
        string loop = Path.Combine(_root, "loop");
        File.CreateSymbolicLink(loop, loop);

        Refused("/bin/sh", loop).ShouldBeTrue();
    }

    /// <summary>Where files cannot be opened to be looked at, nothing can be told of any program.</summary>
    [Fact]
    public void Where_nothing_can_be_read_every_program_is_refused() =>
        ProgramRule.AgentsCanChange("/bin/sh", [], _root, "/usr/bin", new AgentFolders(() => []), open: null).ShouldBeTrue();

    private bool Refused(string program, params string[] arguments) => ProgramRule.AgentsCanChange(
        program, arguments, Path.Combine(_root, "data", "connections", "notes"), $"/usr/bin:{_root}/project",
        new AgentFolders(() => [Path.Combine(_root, "project"), Path.Combine(_root, "my project"), Path.Combine(_root, "gone")]), new StatxFileIdentityReader().OpenRegularFile);

    private string Script(string name, string first)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, first + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
