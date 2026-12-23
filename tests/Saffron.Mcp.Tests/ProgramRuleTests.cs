using Saffron.Core.Connections;
using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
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
        ProgramRule.Check("/bin/sh", [], [], [], null, _root, "/usr/bin", new AgentFolders(() => []), open: null).Refusal.ShouldBe(ConnectionCodes.AgentsCanChange);

    /// <summary>The owner, 2026-12-23: a folder is the user's to allow, one by one; nothing that is in it is.</summary>
    [Theory]
    [InlineData("{0}/project/data")]
    [InlineData("{0}/project")]
    [InlineData("--repository={0}/project/data")]
    [InlineData("-d{0}/project/data")]
    [InlineData("file://{0}/project/data")]
    [InlineData("../../../project/data")]
    [InlineData("--dir=../../../project/data")]
    [InlineData("--dir=../../../my project/a, b")]
    [InlineData("--dir=../../../my project/a, b:/data")]
    [InlineData("{0}/project/data/")]
    [InlineData("{0}/my project/a, b")]
    [InlineData("{0}/project/data/c, d")]
    [InlineData("--dir={0}/my project/a, b")]
    [InlineData("-d{0}/my project/a, b")]
    [InlineData("{0}/project/data:/data")]
    [InlineData("git+file://{0}/project/data")]
    [InlineData("type=bind,source={0}/project/data,target=/data")]
    [InlineData("{0}/my project/a, b:/data")]
    [InlineData("type=bind,source={0}/my project/a, b,target=/data")]
    [InlineData("--dir={0}/project/data/c, d")]
    [InlineData("-d{0}/project/data/c, d")]
    [InlineData("--dir=-d{0}/project/data/c, d")]
    public void A_folder_among_the_arguments_is_refused_until_it_is_allowed(string argument)
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        Directory.CreateDirectory(Path.Combine(_root, "my project", "a, b"));
        Directory.CreateDirectory(Path.Combine(_root, "project", "data", "c, d"));
        string given = argument.Replace("{0}", _root, StringComparison.Ordinal);
        string[] all = [_root + "/project", _root + "/project/data", _root + "/my project/a, b", _root + "/project/data/c, d"];
        string own = all.Where(folder => given.Contains(folder[_root.Length..], StringComparison.Ordinal)).MaxBy(folder => folder.Length)!;

        Check(_outside, [given]).ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(_outside, [given], [.. all.Except([own])]).ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(_outside, [given], own).ShouldBeNull();
        Check(_outside, [given], own + "/").ShouldBeNull();
    }

    /// <summary>What each allowed folder let through is told, so that taking it back can end the server.</summary>
    [Fact]
    public void Only_the_entries_that_were_needed_are_told()
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        string link = Path.Combine(_root, "home", "code");

        ProgramRule.Check(_outside, [link + "/data"], [_root + "/project", _root + "/project/data"], [], null, _root, "/usr/bin", Agents, Open)
            .Granted.ShouldBe([_root + "/project/data"]);
        ProgramRule.Check(_outside, [_root + "/home"], [_root + "/project"], [], null, _root, "/usr/bin", Agents, Open).Granted.ShouldBeEmpty();
    }

    /// <summary>Every folder must be allowed, and a folder that is lets nothing else through.</summary>
    [Theory]
    [InlineData("{0}/project/data", "{0}/my project")]
    [InlineData("{0}/project/data:{0}/my project")]
    public void Each_folder_needs_its_own_entry(params string[] arguments)
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        Directory.CreateDirectory(Path.Combine(_root, "my project"));
        string[] given = [.. arguments.Select(argument => argument.Replace("{0}", _root, StringComparison.Ordinal))];

        Check(_outside, given, _root + "/project/data").ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(_outside, given, _root + "/project/data", _root + "/my project").ShouldBeNull();
    }

    [Theory]
    [InlineData("{0}/project/tool")]
    [InlineData("--config={0}/project/tool")]
    [InlineData("{0}/project/not-there-yet")]
    [InlineData("{0}/project/data:{0}/project/tool")]
    [InlineData("{0}/project/data:{0}/project/not-there-yet")]
    [InlineData("tool")]
    [InlineData("tool={0}/project/data")]
    [InlineData("/usr/lib:{0}/my project/lib")]
    [InlineData("A=/usr/lib,{0}/my project/lib/x y")]
    [InlineData("x:/nowhere,{0}/my project/lib,y")]
    [InlineData("{0}/my project/a, b:{0}/project/tool")]
    [InlineData("{0}/project/data,x.js")]
    [InlineData("{0}/project/pipe")]
    public void A_file_or_what_is_not_there_yet_is_refused_whatever_is_allowed(string argument)
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        File.WriteAllText(Path.Combine(_root, "project", "data,x.js"), string.Empty);
        NamedPipe.Make(Path.Combine(_root, "project", "pipe"));
        string given = argument.Replace("{0}", _root, StringComparison.Ordinal);

        Check(_outside, [given], _root + "/project", _root + "/project/data", given).ShouldBe(ConnectionCodes.AgentsCanChange);
    }

    /// <summary>A repository's address, as <c>uvx</c> and <c>npx</c> take one: decoded, and without the revision after it.</summary>
    [Theory]
    [InlineData("git+file://{0}/my%20project")]
    [InlineData("--from=git+file://{0}/my%20project")]
    [InlineData("git+file://{0}/my%20project@main")]
    [InlineData("git+file://{0}/my%20project#subdirectory=x")]
    [InlineData("git+file://localhost{0}/my%20project")]
    [InlineData("git+file://{0}/my%20project?x=y")]
    [InlineData("git+file://{0}/at%20@home")]
    [InlineData("GIT+FILE://{0}/project@v1.2")]
    [InlineData("git+file://{0}/home/code@main")]
    public void An_address_of_a_repository_in_one_is_a_folder_there(string argument)
    {
        Directory.CreateDirectory(Path.Combine(_root, "my project"));
        Directory.CreateDirectory(Path.Combine(_root, "at @home"));
        string address = argument.Replace("{0}", _root, StringComparison.Ordinal);

        Check(_outside, [address]).ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(_outside, [address], _root + "/project", _root + "/my project", _root + "/at @home").ShouldBeNull();
        Check(Script("home/bin/uvx", "#!/bin/sh"), ["--from", address, "x"], _root + "/project", _root + "/my project", _root + "/at @home").ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    /// <summary>A folder beside a project, whose name begins as the project's does, is not in it.</summary>
    [Fact]
    public void A_folder_with_a_longer_name_is_another_one() => Check(_outside, [$"/usr/lib:{_root}/my projects/x"]).ShouldBeNull();

    [Fact]
    public void A_program_or_a_script_in_an_allowed_folder_is_refused()
    {
        string script = Script("home/bin/script", $"#!{_root}/project/tool");
        string folder = Script("home/bin/folder", $"#!/usr/bin/env -S python3 {_root}/project");

        Check(_inside, [_root + "/project"], _root + "/project").ShouldBe(ConnectionCodes.AgentsCanChange);
        Check(script, [], _root + "/project").ShouldBe(ConnectionCodes.AgentsCanChange);
        Check(folder, [], _root + "/project").ShouldBe(ConnectionCodes.AgentsCanChange);
    }

    /// <summary>An agent can point a link in its project anywhere, the user's own folders included: no entry can allow one, or be one.</summary>
    [Fact]
    public void A_link_agents_can_change_is_never_an_allowed_folder()
    {
        string secret = Path.Combine(_root, "home", "secret");
        string data = Path.Combine(_root, "project", "data");
        string link = Path.Combine(_root, "project", "link");
        string other = Path.Combine(_root, "project", "other");
        Directory.CreateDirectory(secret);
        Directory.CreateDirectory(data);
        Directory.CreateSymbolicLink(link, secret);
        Directory.CreateSymbolicLink(other, data);

        Check(_outside, [link], link, secret).ShouldBe(ConnectionCodes.AgentsCanChange);
        Check(_outside, [other], other, data).ShouldBe(ConnectionCodes.AgentsCanChange);
        Check(_outside, [data], other).ShouldBe(ConnectionCodes.FolderNotAllowed);
    }

    /// <summary>A link of the user's own leads where it leads, on either side.</summary>
    [Fact]
    public void A_folder_is_the_same_one_through_a_link_of_the_users()
    {
        string link = Path.Combine(_root, "home", "code");

        Check(_outside, [link], _root + "/project").ShouldBeNull();
        Check(_outside, [_root + "/project"], link).ShouldBeNull();
    }

    /// <summary>These run what is in the folder, so no entry lets it through.</summary>
    [Theory]
    [InlineData("node", "{0}")]
    [InlineData("node", "--no-warnings", "{0}")]
    [InlineData("node", "--some-new-option", "value", "{0}")]
    [InlineData("node", "-r", "{0}", "server.js")]
    [InlineData("node", "--import={0}", "server.js")]
    [InlineData("node", "inspect", "{0}")]
    [InlineData("node", "--test", "x", "{0}")]
    [InlineData("node", "-e", "require(process.argv[1])", "{0}")]
    [InlineData("node22", "{0}")]
    [InlineData("python3", "{0}")]
    [InlineData("python3.12", "-u", "{0}")]
    [InlineData("python3", "-X", "dev", "{0}")]
    [InlineData("python3", "-uc", "import sys", "{0}")]
    [InlineData("python3", "-uc", "import sys", "x", "{0}")]
    [InlineData("python3", "--", "{0}")]
    [InlineData("npx", "{0}")]
    [InlineData("npx", "-y", "{0}")]
    [InlineData("npx", "-y", "--package={0}", "tool")]
    [InlineData("npx", "-p", "{0}", "tool")]
    [InlineData("npx", "--prefix", "{0}", "tool")]
    [InlineData("npx", "-c", "tool", "{0}")]
    [InlineData("npx", "-y", "tsx", "{0}")]
    [InlineData("npx", "-y", "tsx@latest", "{0}")]
    [InlineData("uvx", "{0}")]
    [InlineData("uvx", "--from", "{0}", "tool")]
    [InlineData("uvx", "--with-editable", "{0}", "tool")]
    [InlineData("uvx", "--directory", "{0}", "tool")]
    [InlineData("uvx", "python@3.12", "{0}")]
    [InlineData("uv", "--directory", "{0}", "run", "server.py")]
    [InlineData("uv", "--directory={0}", "run", "server.py")]
    [InlineData("uv", "--directory", "/usr/lib", "--cache-dir", "/x", "run", "server.py", "{0}")]
    [InlineData("uv", "--directory", "/usr/lib", "sync", "{0}")]
    [InlineData("uv", "--directory", "{0}")]
    [InlineData("mcp-proxy", "{0}", "uv", "tool", "run", "--from={0}", "uv", "--directory")]
    [InlineData("npx", "--registry=http://localhost", "server", "{0}")]
    [InlineData("deno", "run", "--allow-read={0}", "{0}")]
    [InlineData("deno", "run", "--allow-read", "{0}")]
    [InlineData("npm", "exec", "deno", "run", "--allow-read={0}", "x")]
    [InlineData("uv", "run", "--project", "{0}", "server.py")]
    [InlineData("uv", "run", "{0}")]
    [InlineData("uv", "tool", "run", "--from", "{0}", "tool")]
    [InlineData("uv", "tool", "install", "{0}")]
    [InlineData("npm", "exec", "tool", "--prefix", "{0}")]
    [InlineData("npm", "exec", "--", "{0}")]
    [InlineData("npm", "--prefix", "{0}", "start")]
    [InlineData("pnpm", "dlx", "{0}")]
    [InlineData("bun", "run", "{0}")]
    [InlineData("bun", "test", "{0}")]
    [InlineData("bunx", "{0}")]
    [InlineData("deno", "run", "{0}")]
    [InlineData("deno", "task", "--cwd", "{0}", "x")]
    [InlineData("java", "-cp", "{0}", "Server")]
    [InlineData("java", "@/usr/lib/args", "x", "{0}")]
    [InlineData("php", "-r", "include $argv[1];", "x", "{0}")]
    [InlineData("perl", "-f", "-I", "{0}", "x.pl")]
    [InlineData("node", "--eval=require(process.argv[1])", "x", "{0}")]
    [InlineData("fish", "--command=$argv[2]", "x", "{0}")]
    [InlineData("bash", "+x", "-c", "$1", "{0}")]
    [InlineData("tsx", "watch", "{0}")]
    [InlineData("npx", "-y", "tsx", "watch", "{0}")]
    [InlineData("nodemon", "--watch", "/usr", "{0}")]
    [InlineData("deno", "run", "npm:tsx", "{0}")]
    [InlineData("deno", "run", "npm:tsx@4", "{0}")]
    [InlineData("mcp-proxy", "--command", "npx -y", "{0}")]
    [InlineData("mcp-proxy", "--command", "npx -y", "x", "{0}")]
    [InlineData("sudo", "A=b", "PYTHONPATH={0}", "server")]
    [InlineData("dnx", "server", "--source", "{0}")]
    [InlineData("dotnet", "dnx", "server", "--add-source", "{0}")]
    [InlineData("dotnet", "tool", "exec", "server", "--source", "{0}")]
    [InlineData("dx", "-p", "server", "{0}")]
    [InlineData("pnx", "server", "{0}")]
    [InlineData("pkgx", "node", "{0}")]
    [InlineData("pkgx", "server", "{0}")]
    [InlineData("python3.13t", "{0}")]
    [InlineData("python3-dbg", "{0}")]
    [InlineData("go", "run", "--", "{0}")]
    [InlineData("npm", "install", "--", "x", "{0}")]
    [InlineData("bun", "update", "x", "{0}")]
    [InlineData("timeout", "5", "{0}")]
    [InlineData("timeout", "5", "nice", "node", "{0}")]
    [InlineData("env", "sudo", "-E", "node", "{0}")]
    [InlineData("sudo", "-D", "{0}", "node", "server.js")]
    [InlineData("mcp-proxy", "--pass-environment", "node", "{0}")]
    [InlineData("fnm", "exec", "--using=22", "node", "{0}")]
    [InlineData("mcp-proxy", "--command=node", "{0}")]
    [InlineData("mcp-proxy", "--command", "node {0}")]
    [InlineData("mcp-proxy", "--command=node {0}")]
    [InlineData("ruby", "-I", "{0}", "server.rb")]
    [InlineData("make", "-C", "{0}")]
    [InlineData("dotnet", "run", "--project", "{0}")]
    [InlineData("go", "run", "{0}")]
    [InlineData("bash", "-c", "cd {0} && ./server")]
    [InlineData("bash", "-c", "exec node \"$0\"", "{0}")]
    [InlineData("env", "PYTHONPATH={0}", "python3", "-m", "server")]
    [InlineData("env", "A=b", "PYTHONPATH={0}", "server")]
    [InlineData("env", "node", "{0}")]
    [InlineData("env", "A=b", "/usr/bin/node", "{0}")]
    [InlineData("env", "-S", "x", "{0}")]
    [InlineData("timeout", "5", "node", "{0}")]
    [InlineData("mcp-proxy", "--", "node", "{0}")]
    [InlineData("sudo", "-E", "node", "{0}")]
    [InlineData("cargo", "run", "--manifest-path", "{0}", "--", "x")]
    public void A_folder_a_launcher_takes_its_code_from_is_refused_whatever_is_allowed(string name, params string[] arguments)
    {
        string project = Path.Combine(_root, "project");
        string[] given = [.. arguments.Select(argument => argument.Replace("{0}", project, StringComparison.Ordinal))];

        // It would be found on PATH as the word tool, and refused for that.
        File.Delete(_inside);

        Check(Script("home/bin/" + name, "#!/bin/sh"), given, project).ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    [Theory]
    [InlineData("npx", "-y", "@modelcontextprotocol/server-filesystem", "{0}")]
    [InlineData("npx", "--yes", "server@1.2.3", "--root", "{0}")]
    [InlineData("npx", "-y", "--package", "server", "server-bin", "{0}")]
    [InlineData("npx", "-y", "--", "server", "{0}")]
    [InlineData("npx", "--", "--odd", "{0}")]
    [InlineData("uvx", "mcp-server-git", "--repository", "{0}")]
    [InlineData("uvx", "--from", "mcp-server-git", "mcp-server-git", "--repository={0}")]
    [InlineData("uvx", "--python", "3.12", "mcp-server-git", "{0}")]
    [InlineData("uv", "tool", "run", "mcp-server-git", "{0}")]
    [InlineData("uv", "run", "--directory", "/usr/lib", "server.py", "{0}")]
    [InlineData("uv", "--directory", "/usr/lib", "run", "server.py", "{0}")]
    [InlineData("uv", "--directory=/usr/lib", "run", "server.py", "{0}")]
    [InlineData("uv", "--project", "/usr/lib", "tool", "run", "server", "{0}")]
    [InlineData("uvx", "--refresh", "server", "{0}")]
    [InlineData("npx", "--quiet", "--prefer-offline", "server", "{0}")]
    [InlineData("deno", "run", "--allow-read={0}", "/usr/lib/server.ts")]
    [InlineData("pnpm", "dlx", "server", "{0}")]
    [InlineData("bunx", "server", "{0}")]
    [InlineData("bun", "run", "/usr/lib/server.ts", "{0}")]
    [InlineData("deno", "run", "-A", "/usr/lib/server.ts", "{0}")]
    [InlineData("deno", "run", "--allow-read=/etc", "--allow-net", "/usr/lib/server.ts", "{0}")]
    [InlineData("yarn", "dlx", "-q", "-p", "server", "server-bin", "{0}")]
    [InlineData("npx", "tsx", "/usr/lib/server.ts", "{0}")]
    [InlineData("bash", "/usr/lib/server.sh", "{0}")]
    [InlineData("timeout", "5", "/usr/lib/server", "{0}")]
    [InlineData("pipx", "run", "--spec", "server", "server-bin", "{0}")]
    [InlineData("uv", "run", "python", "-m", "server", "{0}")]
    [InlineData("mcp-proxy", "--pass-environment", "npx", "-y", "server", "{0}")]
    [InlineData("mcp-server-code", "--language=python", "--project", "{0}")]
    [InlineData("node", "/usr/lib/server.js", "{0}")]
    [InlineData("node", "--env-file=/etc/server", "/usr/lib/server.js", "--root={0}")]
    [InlineData("python3", "-m", "mcp_server_git", "--repository", "{0}")]
    [InlineData("python3", "-I", "-X", "dev", "/usr/lib/server.py", "{0}")]
    [InlineData("java", "-jar", "/usr/lib/server.jar", "{0}")]
    [InlineData("env", "A=b", "npx", "-y", "server", "{0}")]
    [InlineData("docker", "run", "-i", "-v", "{0}:/data", "image")]
    [InlineData("mcp-server-git", "--repository", "{0}")]
    [InlineData("mcp-server-code", "--language", "python", "--project", "{0}")]
    public void A_folder_a_launcher_hands_on_can_be_allowed(string name, params string[] arguments)
    {
        string project = Path.Combine(_root, "project");
        string[] given = [.. arguments.Select(argument => argument.Replace("{0}", project, StringComparison.Ordinal))];
        string program = Script("home/bin/" + name, "#!/bin/sh");

        // It would be found on PATH as the word tool.
        File.Delete(_inside);

        Check(program, given).ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(program, given, project).ShouldBeNull();
    }

    /// <summary>What is worse is what is said: a file there, or a link, whatever a folder beside it is.</summary>
    [Fact]
    public void A_file_there_is_named_before_a_folder_that_may_be_code()
    {
        string project = Path.Combine(_root, "project");
        string node = Script("home/bin/node", "#!/bin/sh");

        Check(node, [project, _inside]).ShouldBe(ConnectionCodes.AgentsCanChange);
        Check(node, [project, "x", _root + "/project"]).ShouldBe(ConnectionCodes.FolderMayBeCode);
        Check(node, ["x.js", project]).ShouldBe(ConnectionCodes.FolderNotAllowed);
        Check(_outside, ["--root", project, "node", project]).ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    /// <summary>A folder is no program, whatever its name: one that is called as a launcher is says nothing about what comes after it.</summary>
    [Theory]
    [InlineData("go")]
    [InlineData("node")]
    [InlineData("env")]
    [InlineData("time")]
    [InlineData("go stuff")]
    [InlineData("make it")]
    public void A_folder_with_a_launchers_name_can_be_allowed(string name)
    {
        string own = Directory.CreateDirectory(Path.Combine(_root, "code", name)).FullName;
        string other = Directory.CreateDirectory(Path.Combine(_root, "code", "other")).FullName;

        foreach (string[] arguments in new string[][] { [own, other], ["--root=" + own, other], ["--root", own, "-v", other], [other + ":" + own, other], [own + ":/data", other] })
        {
            Check(_outside, arguments).ShouldBe(ConnectionCodes.FolderNotAllowed);
            Check(_outside, arguments, own, other).ShouldBeNull();
        }

        // It is still the code of a launcher that is given it, and a launcher beside it still counts.
        Check(Script("home/bin/node", "#!/bin/sh"), [own], own).ShouldBe(ConnectionCodes.FolderMayBeCode);
        Check(_outside, [own, "node", other], own, other).ShouldBe(ConnectionCodes.FolderMayBeCode);
        Check(_outside, ["--command=node " + own], own).ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    /// <summary>A version manager's <c>node</c> is a link to the manager, which is no launcher by its own name.</summary>
    [Fact]
    public void A_launcher_that_is_a_link_to_a_version_manager_is_known_by_its_own_name()
    {
        string shim = Path.Combine(_root, "home", "bin", "node");
        File.CreateSymbolicLink(shim, Script("home/bin/mise", "#!/bin/sh"));

        Check(shim, [_root + "/project"], _root + "/project").ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    /// <summary>
    /// Feature 0040, AC-16: a value can be anything to its program, a module to load included, so one that leads where agents write is code,
    /// and the folder's being allowed among the arguments changes nothing.
    /// </summary>
    [Theory]
    [InlineData("{0}/project")]
    [InlineData("{0}/project/data")]
    [InlineData("{0}/project/not there yet.js")]
    [InlineData("/usr/lib:{0}/project/lib")]
    [InlineData("--require {0}/my project/x.js")]
    [InlineData("file://{0}/project/server.mjs")]
    [InlineData("~/code/lib")]
    [InlineData("$HOME/code/lib")]
    [InlineData("${{HOME}}/code/lib")]
    [InlineData("~/bin/linked")]
    [InlineData("~/bin/script")]
    [InlineData("tool")]
    public void A_value_that_leads_into_one_is_refused_whatever_is_allowed(string value)
    {
        Script("home/bin/script", $"#!{_root}/project/tool");

        Value(value.Replace("{0}", _root, StringComparison.Ordinal).Replace("{{", "{", StringComparison.Ordinal).Replace("}}", "}", StringComparison.Ordinal), _root + "/project").ShouldBe(ConnectionCodes.ValueMayBeCode);
    }

    [Theory]
    [InlineData("a-made-up/token+with/slashes==")]
    [InlineData("~")]
    [InlineData("~/config.json")]
    [InlineData("~other/code")]
    [InlineData("$HOMEWARD/code")]
    [InlineData("https://example.com/project/tool")]
    [InlineData("sh")]
    [InlineData("two\nlines")]
    public void Another_value_is_let_be(string value) => Value(value).ShouldBeNull();

    /// <summary>What the arguments are refused for is said first: the user can do nothing about the value alone.</summary>
    [Fact]
    public void A_value_hides_no_worse_refusal_and_a_folder_to_allow_is_not_offered_beside_it()
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        string data = _root + "/project/data";

        Whole(_inside, [], [], [data]).Refusal.ShouldBe(ConnectionCodes.AgentsCanChange);
        ProgramVerdict both = Whole(_outside, [data], [], [data]);
        both.Refusal.ShouldBe(ConnectionCodes.ValueMayBeCode);
        both.NotAllowed.ShouldBeEmpty();
    }

    /// <summary>AC-17: the user is told of every folder that needs allowing, by its real path, and of no other.</summary>
    [Fact]
    public void The_folders_to_allow_are_named()
    {
        Directory.CreateDirectory(Path.Combine(_root, "project", "data"));
        Directory.CreateDirectory(Path.Combine(_root, "project", "more"));
        string[] arguments = [_root + "/project/data/", "--dir=" + _root + "/project/more", _root + "/home/code/data", "/usr"];

        ProgramVerdict none = Whole(_outside, arguments, [], []);
        none.Refusal.ShouldBe(ConnectionCodes.FolderNotAllowed);
        none.NotAllowed.ShouldBe([_root + "/project/data", _root + "/project/more"]);
        Whole(_outside, arguments, [_root + "/project/data"], []).NotAllowed.ShouldBe([_root + "/project/more"]);
        Whole(_outside, arguments, none.NotAllowed, []).ShouldSatisfyAllConditions(verdict => verdict.Refusal.ShouldBeNull(), verdict => verdict.NotAllowed.ShouldBeEmpty());
        Whole("/usr/bin/python3", [.. arguments, "-m", "x"], [], []).NotAllowed.ShouldBeEmpty();
    }

    /// <summary>A launcher is known by what a link to it leads to as well.</summary>
    [Fact]
    public void A_launcher_under_another_name_is_known()
    {
        string link = Path.Combine(_root, "home", "bin", "js");
        File.CreateSymbolicLink(link, Script("home/bin/node", "#!/bin/sh"));

        Check(link, [_root + "/project"], _root + "/project").ShouldBe(ConnectionCodes.FolderMayBeCode);
    }

    private AgentFolders Agents => new(() => [Path.Combine(_root, "project"), Path.Combine(_root, "my project"), Path.Combine(_root, "at @home"), Path.Combine(_root, "code"), Path.Combine(_root, "gone")]);

    private static Func<string, string, FileOpening> Open => new StatxFileIdentityReader().OpenRegularFile;

    private string? Check(string program, string[] arguments, params string[] allowed) => ProgramRule.Check(
        program, arguments, allowed, [], null, Path.Combine(_root, "data", "connections", "notes"), $"/usr/bin:{_root}/project", Agents, Open).Refusal;

    private string? Value(string value, params string[] allowed) => Whole("/bin/sh", [], allowed, [value]).Refusal;

    private ProgramVerdict Whole(string program, IReadOnlyList<string> arguments, IReadOnlyList<string> allowed, IReadOnlyList<string> values) => ProgramRule.Check(
        program, arguments, allowed, values, Path.Combine(_root, "home"), Path.Combine(_root, "data", "connections", "notes"), $"/usr/bin:{_root}/project", Agents, Open);

    private bool Refused(string program, params string[] arguments) => Check(program, arguments) == ConnectionCodes.AgentsCanChange;

    private string Script(string name, string first)
    {
        string path = Path.Combine(_root, name);
        File.WriteAllText(path, first + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
