using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-19 point 5, and ADR 0083, amendment 4: what the question about a project's file says a command runs.</summary>
public sealed class CommandCodeTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("npx|-y|some-server", "some-server", false)]
    [InlineData("npx|-y|@scope/server@1.2.3|--root|/data", "@scope/server@1.2.3", true)]
    [InlineData("/usr/bin/npx|server@1.2", "server@1.2", false)]
    [InlineData("npx|server@latest", "server@latest", false)]
    [InlineData("npx|server@^1.2.3", "server@^1.2.3", false)]
    [InlineData("npx|server@1.2.x", "server@1.2.x", false)]
    [InlineData("npx|server@npm:other@1.2.3", "server@npm:other@1.2.3", false)]
    [InlineData("npx|github:someone/server", "github:someone/server", false)]
    [InlineData("npx|-p|one@1.0.0|--package=two@2.0.0|run-it", "one@1.0.0,two@2.0.0", true)]
    [InlineData("npx|-p|one@1.0.0|--package=two|run-it", "one@1.0.0,two", false)]
    [InlineData("npm|exec|--|server@1.2.3", "server@1.2.3", true)]
    [InlineData("pnpm|dlx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("yarn|dlx|server", "server", false)]
    [InlineData("bunx|--bun|server@1.2.3-beta.1", "server@1.2.3-beta.1", true)]
    [InlineData("uvx|mcp-server-git==2025.1.14", "mcp-server-git==2025.1.14", true)]
    [InlineData("uvx|mcp-server-git@latest", "mcp-server-git@latest", false)]
    [InlineData("uvx|--from|pkg>=1.0|tool", "pkg>=1.0", false)]
    [InlineData("uvx|--with|other|pkg==1.0", "pkg==1.0,other", false)]
    [InlineData("uv|tool|run|pkg==1.*", "pkg==1.*", false)]
    [InlineData("pipx|run|--spec|pkg==1.0|tool", "pkg==1.0", true)]
    [InlineData("docker|run|-i|--rm|-e|KEY|vendor/server:1.2.3", "vendor/server:1.2.3", false)]
    [InlineData("docker|run|-i|vendor/server@sha256:" + Sha, "vendor/server@sha256:" + Sha, true)]
    [InlineData("go|run|example.com/server@v1.2.3", "example.com/server@v1.2.3", true)]
    [InlineData("go|run|example.com/server@latest", "example.com/server@latest", false)]
    [InlineData("deno|run|-A|npm:server@1.2.3", "npm:server@1.2.3", true)]
    [InlineData("deno|run|https://example.com/x@1.2.3/mod.ts", "https://example.com/x@1.2.3/mod.ts", false)]
    [InlineData("deno|npm:server@1.2.3", "npm:server@1.2.3", true)]
    [InlineData("deno|x|npm:server", "npm:server", false)]
    [InlineData("deno|x|server@1.2.3", "server@1.2.3", true)]
    [InlineData("deno|serve|npm:server@1.2.3", "npm:server@1.2.3", true)]
    [InlineData("npm|exec|--yes|server@1.2.3|one", "server@1.2.3", true)]
    [InlineData("npm|exec|server@1.2.3|--|--package=other", "server@1.2.3", true)]
    [InlineData("npx|server@1.2.3|--registry=http://example.com", "server@1.2.3", true)]
    [InlineData("nice|npx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("nice|-n|10|timeout|5m|npx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("timeout|60|uvx|pkg", "pkg", false)]
    public void What_is_fetched_is_named_and_whether_it_can_change(string command, string packages, bool isFixed)
    {
        ConnectionCode code = Of(command);

        (Said(code), string.Join(',', code.Packages), code.IsFixed).ShouldBe(("fetches", packages, isFixed));
    }

    /// <summary>With an option Saffron doesn't know, the word it would name could be the wrong one, or come from another place.</summary>
    [Theory]
    [InlineData("npx|--registry|http://example.com|server@1.2.3")]
    [InlineData("npx|--registry=http://example.com|server@1.2.3")]
    [InlineData("npx|-y")]
    [InlineData("npx|-p")]
    [InlineData("npm|--prefix|x|exec|server@1.2.3")]
    [InlineData("npm|exec|--yes|good@1.0.0|--package=other")]
    [InlineData("npm|exec|--yes|good@1.0.0|--registry=http://example.com")]
    [InlineData("npm|x|good@1.0.0|one|-p|other")]
    [InlineData("npm|exec|-p|good@1.0.0|good|--registry=http://example.com")]
    [InlineData("npm|ci")]
    [InlineData("uvx|--index-url|http://example.com|pkg==1.0")]
    [InlineData("uv|run|server.py")]
    [InlineData("docker|run|--volumes-from|x|image@sha256:" + Sha)]
    [InlineData("docker|compose|up")]
    [InlineData("docker|mcp|gateway|run")]
    [InlineData("docker-compose|run|server")]
    [InlineData("dotnet|tool|exec|x")]
    [InlineData("bun|add|x")]
    [InlineData("deno|run|--unknown|x|npm:server@1.2.3")]
    [InlineData("nix|run|nixpkgs#server")]
    [InlineData("curl|https://example.com/x")]
    public void That_something_is_fetched_is_said_when_what_is_not_known(string command)
    {
        ConnectionCode code = Of(command);

        (Said(code), code.Packages.Count, code.IsFixed).ShouldBe(("fetches", 0, false));
    }

    /// <summary>
    /// A package is one exact version only when its fetcher is what is run. Any other program in front can do what it likes with the words, and an
    /// assignment can send the fetcher elsewhere (infosec over stream C, M-1).
    /// </summary>
    [Theory]
    [InlineData("/opt/any-program|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("env|npm_config_registry=http://example.com|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("env|TOKEN=1|npx|-y|server", "can't tell, fetches")]
    [InlineData("env|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("env|-S|npx -y server@1.2.3", "can't tell, fetches")]
    [InlineData("env|-S|sh -c 'curl https://example.com/x'|npx|good@1.2.3", "can't tell, fetches, code")]
    [InlineData("timeout|-s|KILL|60|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("timeout|soon|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("nice|--adjustment=5|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("/opt/timeout|60|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("/home/someone/npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("./npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("NPX|good@1.2.3", "can't tell, fetches")]
    [InlineData("npx2|good@1.2.3", "can't tell, fetches")]
    [InlineData("timeout|60|env|A=1|npx|good@1.2.3", "can't tell, fetches")]
    [InlineData("env|A=1|sh|-c|x", "can't tell, code")]
    [InlineData("busybox|sh|-c|x", "can't tell, code")]
    [InlineData("/opt/sh|-c|x", "can't tell, code")]
    [InlineData("python|-m|pip|install|x", "can't tell, fetches")]
    [InlineData("bash|--unheard-of|x|-c|y", "can't tell, code")]
    public void A_program_it_does_not_know_in_front_leaves_nothing_named(string command, string said)
    {
        ConnectionCode code = Of(command);

        (Said(code), code.Packages.Count, code.IsFixed).ShouldBe((said, 0, false));
    }

    /// <summary>What comes after the package can be a program of its own, or code for the package's.</summary>
    [Theory]
    [InlineData("npx|tsx@4.0.0|-e|x", "tsx@4.0.0", "fetches, code")]
    [InlineData("npx|-p|tsx@4.0.0|tsx|-e|x", "tsx@4.0.0", "fetches, code")]
    [InlineData("npx|-p|good@1.2.3|sh|-c|x", "good@1.2.3", "fetches, code")]
    [InlineData("npx|-p|good@1.2.3|npx|other", "good@1.2.3", "fetches")]
    [InlineData("npx|good@1.2.3|--run|npx other", "good@1.2.3", "fetches")]
    [InlineData("uvx|python@3.13.1|-c|x", "python@3.13.1", "fetches, code")]
    [InlineData("docker|run|image@sha256:" + Sha + "|sh|-c|curl https://example.com/x", "image@sha256:" + Sha, "fetches, code")]
    [InlineData("docker|run|image@sha256:" + Sha + "|curl|https://example.com/x", "image@sha256:" + Sha, "fetches")]
    [InlineData("docker|run|vendor/python@sha256:" + Sha + "|-c|x", "vendor/python@sha256:" + Sha, "fetches, code")]
    [InlineData("docker|run|node:20|-e|x", "node:20", "fetches, code")]
    [InlineData("deno|run|npm:tsx@4.0.0|-e|x", "npm:tsx@4.0.0", "fetches, code")]
    public void Code_or_another_fetcher_after_the_package_is_said_and_nothing_is_fixed(string command, string package, string said)
    {
        ConnectionCode code = Of(command);

        (Said(code), string.Join(',', code.Packages), code.IsFixed).ShouldBe((said, package, false));
    }

    [Theory]
    [InlineData("sh|-c|exec /opt/server", "code")]
    [InlineData("/bin/bash|-lc|npx -y server@1.2.3", "fetches, code")]
    [InlineData("bash|-o|pipefail|-c|curl https://example.com/x|sh", "fetches, code")]
    [InlineData("bash|-euo|pipefail|-c|x", "code")]
    [InlineData("bash|--rcfile|x|-c|y", "code")]
    [InlineData("bash|-c|$(npx -y server)", "fetches, code")]
    [InlineData("fish|--command|x", "code")]
    [InlineData("fish|--command=x", "code")]
    [InlineData("fish|-C|x", "code")]
    [InlineData("node|-e|require('x')", "code")]
    [InlineData("node|--eval=require('x')", "code")]
    [InlineData("node|--env-file|.env|-e|x", "code")]
    [InlineData("node|-C|dev|-e|x", "code")]
    [InlineData("node|--import|data:text/javascript,x|/opt/server.js", "code")]
    [InlineData("node|--import=data:text/javascript,x|/opt/server.js", "code")]
    [InlineData("deno|run|data:text/javascript,x", "code")]
    [InlineData("python3.13|-c|import x", "code")]
    [InlineData("python|-X|dev|-c|import x", "code")]
    [InlineData("perl|-e|1", "code")]
    [InlineData("perl|-lne|1", "code")]
    [InlineData("ruby|-ne|1", "code")]
    [InlineData("php|-r|1;", "code")]
    [InlineData("php|-d|a=b|-r|1;", "code")]
    [InlineData("deno|eval|1", "code")]
    [InlineData("pwsh|-Command|x", "code")]
    [InlineData("pwsh|-NoProfile|-ExecutionPolicy|Bypass|-enc|x", "code")]
    [InlineData("npx|-c|x", "fetches, code")]
    [InlineData("npx|--call=x", "fetches, code")]
    public void Code_that_is_written_in_the_command_is_told_apart(string command, string said)
    {
        ConnectionCode code = Of(command);

        (Said(code), code.Packages.Count, code.IsFixed).ShouldBe((said, 0, false));
    }

    [Theory]
    [InlineData("/opt/server")]
    [InlineData("node|/opt/server.js|-e")]
    [InlineData("node|--import|./hook.js|/opt/server.js")]
    [InlineData("bash|/opt/run.sh|-c")]
    [InlineData("python|-m|server")]
    [InlineData("python|-mcalendar")]
    [InlineData("deno|run|/opt/server.ts")]
    [InlineData("deno|run|/opt/a.ts|https://example.com/x")]
    [InlineData("go|run|.")]
    [InlineData("npm|run|start")]
    [InlineData("my-npx-server")]
    [InlineData("/opt/server|--engine|curl")]
    [InlineData("java|-jar|/opt/server.jar")]
    [InlineData("pwsh|-ExecutionPolicy|Bypass|-File|x.ps1")]
    [InlineData("pwsh|-File|x.ps1|-c|y")]
    [InlineData("perl|-Mbase|x.pl")]
    [InlineData("ruby|-rset|x.rb")]
    [InlineData("nice|/opt/server")]
    [InlineData("timeout|60")]
    public void Of_anything_else_saffron_says_it_cannot_tell(string command) => Said(Of(command)).ShouldBe("can't tell");

    /// <summary>Before anything was read, and for a command of no form it knows: nothing looks as if it were known.</summary>
    [Fact]
    public void Without_a_word_said_it_cannot_be_told() => Said(new ConnectionCode()).ShouldBe("can't tell");

    private static string Said(ConnectionCode code) => string.Join(", ", new[] { code.CannotTell ? "can't tell" : null, code.Fetches ? "fetches" : null, code.HasCode ? "code" : null }.OfType<string>());

    private static ConnectionCode Of(string command)
    {
        string[] words = command.Split('|');
        return CommandCode.Of(words[0], words[1..]);
    }
}
