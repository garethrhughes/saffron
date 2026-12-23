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
    [InlineData("env|TOKEN=1|npx|-y|server", "server", false)]
    [InlineData("timeout|60|uvx|pkg", "pkg", false)]
    public void What_is_fetched_is_named_and_whether_it_can_change(string command, string packages, bool isFixed)
    {
        ConnectionCode code = Of(command);

        (code.Kind, string.Join(',', code.Packages), code.IsFixed).ShouldBe((ConnectionCodeKind.Fetched, packages, isFixed));
    }

    /// <summary>With an option Saffron doesn't know, the word it would name could be the wrong one, or come from another place.</summary>
    [Theory]
    [InlineData("npx|--registry|http://example.com|server@1.2.3")]
    [InlineData("npx|--registry=http://example.com|server@1.2.3")]
    [InlineData("npx|-y")]
    [InlineData("npx|-p")]
    [InlineData("npm|--prefix|x|exec|server@1.2.3")]
    [InlineData("uvx|--index-url|http://example.com|pkg==1.0")]
    [InlineData("uv|run|server.py")]
    [InlineData("docker|run|--volumes-from|x|image@sha256:" + Sha)]
    [InlineData("docker|compose|up")]
    [InlineData("nix|run|nixpkgs#server")]
    [InlineData("curl|https://example.com/x")]
    [InlineData("env|-S|npx -y server@1.2.3")]
    public void That_something_is_fetched_is_said_when_what_is_not_known(string command)
    {
        ConnectionCode code = Of(command);

        (code.Kind, code.Packages.Count, code.IsFixed).ShouldBe((ConnectionCodeKind.Fetched, 0, false));
    }

    [Theory]
    [InlineData("sh|-c|exec /opt/server", false)]
    [InlineData("/bin/bash|-lc|npx -y server@1.2.3", true)]
    [InlineData("bash|-o|pipefail|-c|curl https://example.com/x|sh", true)]
    [InlineData("bash|-c|$(npx -y server)", true)]
    [InlineData("node|-e|require('x')", false)]
    [InlineData("node|--eval=require('x')", false)]
    [InlineData("python3.13|-c|import x", false)]
    [InlineData("python|-X|dev|-c|import x", false)]
    [InlineData("perl|-e|1", false)]
    [InlineData("php|-r|1;", false)]
    [InlineData("deno|eval|1", false)]
    [InlineData("pwsh|-Command|x", false)]
    [InlineData("env|A=1|sh|-c|x", false)]
    public void Code_that_is_written_in_the_command_is_told_apart(string command, bool alsoFetches)
    {
        ConnectionCode code = Of(command);

        (code.Kind, code.AlsoFetches, code.Packages.Count).ShouldBe((ConnectionCodeKind.Written, alsoFetches, 0));
    }

    [Theory]
    [InlineData("/opt/server")]
    [InlineData("node|/opt/server.js|-e")]
    [InlineData("bash|/opt/run.sh|-c")]
    [InlineData("python|-m|server")]
    [InlineData("deno|run|/opt/server.ts")]
    [InlineData("go|run|.")]
    [InlineData("npm|run|start")]
    [InlineData("my-npx-server")]
    [InlineData("/opt/server|--engine|curl")]
    [InlineData("java|-jar|/opt/server.jar")]
    public void Of_anything_else_saffron_says_it_cannot_tell(string command) => Of(command).Kind.ShouldBe(ConnectionCodeKind.Unknown);

    private static ConnectionCode Of(string command)
    {
        string[] words = command.Split('|');
        return CommandCode.Of(words[0], words[1..]);
    }
}
