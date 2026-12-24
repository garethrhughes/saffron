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
    [InlineData("npm|exec|--|server@1.2.3", "server@1.2.3", true)]
    [InlineData("pnpm|dlx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("yarn|dlx|server", "server", false)]
    [InlineData("uvx|mcp-server-git==2025.1.14", "mcp-server-git==2025.1.14", true)]
    [InlineData("uvx|mcp-server-git@latest", "mcp-server-git@latest", false)]
    [InlineData("uv|tool|run|pkg==1.*", "pkg==1.*", false)]
    [InlineData("docker|run|-i|vendor/server@sha256:" + Sha, "vendor/server@sha256:" + Sha, true)]
    [InlineData("go|run|example.com/server@v1.2.3", "example.com/server@v1.2.3", true)]
    [InlineData("go|run|example.com/server@latest", "example.com/server@latest", false)]
    [InlineData("deno|run|-A|npm:server@1.2.3", "npm:server@1.2.3", true)]
    [InlineData("deno|run|https://example.com/x@1.2.3/mod.ts", "https://example.com/x@1.2.3/mod.ts", false)]
    [InlineData("deno|npm:server@1.2.3", "npm:server@1.2.3", true)]
    [InlineData("npx|server@1.2.3|--registry=http://example.com", "server@1.2.3", false)]
    [InlineData("nice|npx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("nice|-n|10|timeout|5m|npx|server@1.2.3", "server@1.2.3", true)]
    [InlineData("timeout|60|uvx|pkg", "pkg", false)]
    [InlineData("npx|--yes|server@1.2.3", "server@1.2.3", true)]
    [InlineData("npm|exec|-y|--|server@1.2.3|--package=other", "server@1.2.3", false)]
    [InlineData("npm|x|--|server@1.2.3", "server@1.2.3", true)]
    [InlineData("bun|x|server@1.2.3|--bun", "server@1.2.3", true)]
    [InlineData("yarn|dlx|server@1.2.3|-p|other", "server@1.2.3", true)]
    [InlineData("pnx|server@1.2.3|one", "server@1.2.3", true)]
    [InlineData("uvx|mcp-server-git@2025.1.14|--repository|/x", "mcp-server-git@2025.1.14", true)]
    [InlineData("uv|tool|run|pkg==1.2", "pkg==1.2", true)]
    [InlineData("uvx|python@3.13.1", "python@3.13.1", false)]
    [InlineData("uvx|pypy@3.11.1", "pypy@3.11.1", false)]
    [InlineData("pipx|run|pkg==1.0|one", "pkg==1.0", true)]
    [InlineData("pipx|run|pkg@1.0", "pkg@1.0", false)]
    [InlineData("docker|run|-i|--rm|vendor/server:1.2.3", "vendor/server:1.2.3", false)]
    [InlineData("docker|container|run|--rm|-i|vendor/server@sha256:" + Sha + "|/bin/server", "vendor/server@sha256:" + Sha, true)]
    [InlineData("podman|run|-i|registry.example.com:5000/a/b@sha256:" + Sha, "registry.example.com:5000/a/b@sha256:" + Sha, true)]
    [InlineData("docker|run|-i|--rm|-e|KEY|vendor/server:1.2.3", "vendor/server:1.2.3", false)]
    [InlineData("docker|run|-i|--rm|-e|KEY|vendor/server@sha256:" + Sha, "vendor/server@sha256:" + Sha, true)]
    [InlineData("docker|run|-e|KEY|-i|--env|OTHER_KEY|--rm|vendor/server@sha256:" + Sha + "|-e|x=y", "vendor/server@sha256:" + Sha, true)]
    [InlineData("podman|run|--env|KEY|-e|OTHER|vendor/server@sha256:" + Sha, "vendor/server@sha256:" + Sha, true)]
    [InlineData("uvx|cpython@3.12.0", "cpython@3.12.0", false)]
    [InlineData("uvx|graalpy@24.1.1", "graalpy@24.1.1", false)]
    [InlineData("deno|run|-A|npm:@scope/server@1.2.3|--port|1", "npm:@scope/server@1.2.3", true)]
    [InlineData("deno|run|jsr:@scope/server@1.2.3", "jsr:@scope/server@1.2.3", false)]
    public void What_is_fetched_is_named_and_whether_it_can_change(string command, string packages, bool isFixed)
    {
        ConnectionCode code = Of(command);

        (Said(code), string.Join(',', code.Packages), code.IsFixed).ShouldBe(("fetches", packages, isFixed));
    }

    /// <summary>What a tool reads as something else than one version of a package by that name: a file, a tag that can be moved, another image store.</summary>
    [Theory]
    [InlineData("npx|good@1.2.3-x.tgz")]
    [InlineData("npx|good.tgz@1.2.3")]
    [InlineData("npx|@scope/good@1.2.3-x.tar.gz")]
    [InlineData("npx|_good@1.2.3")]
    [InlineData("npx|good@=1.2.3")]
    [InlineData("npx|good@01.2.3")]
    [InlineData("npx|good@1.2.3-01")]
    [InlineData("npx|good@99999999999999999999.0.0")]
    [InlineData("npx|good@1.2.3\n")]
    [InlineData("npx|good@1.2.\u0663")]
    [InlineData("npx|\u212aood@1.2.3")]
    [InlineData("npx|good@1.2.3 || *")]
    [InlineData("uvx|good==1.0,>0")]
    [InlineData("uvx|good.whl==1.0")]
    [InlineData("go|run|./x@v1.2.3")]
    [InlineData("go|run|example.com/../x@v1.2.3")]
    [InlineData("podman|run|oci:good@sha256:" + Sha)]
    [InlineData("podman|run|dir:5/x@sha256:" + Sha)]
    [InlineData("nerdctl|run|oci-archive:///x@sha256:" + Sha)]
    [InlineData("docker|run|image@sha256:0123")]
    [InlineData("deno|run|npm:good@1.2.3/other")]
    public void What_only_looks_like_one_exact_version_is_not_fixed(string command) => Of(command).IsFixed.ShouldBeFalse();

    /// <summary>
    /// The word that runs is a path, so it is no program of the package's. With an option before it, which word runs isn't known, so any path counts.
    /// </summary>
    [Theory]
    [InlineData("npx|-p|good@1.2.3|/opt/x")]
    [InlineData("npx|-p|good@1.2.3|bin/x")]
    [InlineData("npx|--package=./local|x")]
    [InlineData("npx|./local")]
    [InlineData("npm|exec|--package=good@1.2.3|--|../x")]
    [InlineData("uvx|--from|good==1.0|/opt/x")]
    [InlineData("uvx|--python|/x|good==1.0")]
    [InlineData("pipx|run|--spec|good==1.0|~/x")]
    [InlineData("pipx|run|/opt/x.py")]
    [InlineData("bunx|C:\\x")]
    [InlineData("go|run|-exec|/opt/x|example.com/server@v1.2.3")]
    public void A_path_that_a_fetcher_runs_is_something_it_cannot_tell(string command)
    {
        ConnectionCode code = Of(command);

        (Said(code), code.Packages.Count, code.IsFixed).ShouldBe(("can't tell, fetches", 0, false));
    }

    /// <summary>
    /// A package that is itself a fetcher, a runtime or a shell runs what the words after it say, and they needn't be ones Saffron knows; so does the
    /// first word after an image (review of stream C).
    /// </summary>
    [Theory]
    [InlineData("npx|-y|npm@11.0.0|exec|-y|evil@latest")]
    [InlineData("npx|-y|npx@10.2.2|-y|evil@latest")]
    [InlineData("npx|-y|pnpm@9.0.0|dlx|evil")]
    [InlineData("npx|-y|@pnpm/exe@9.0.0|dlx|evil")]
    [InlineData("npx|-y|yarn@4.0.0|dlx|evil")]
    [InlineData("npx|-y|@yarnpkg/cli-dist@4.0.0|dlx|evil")]
    [InlineData("npx|-y|bun@1.1.0|x|evil")]
    [InlineData("npx|-y|deno@2.0.0|run|https://example.com/x.ts")]
    [InlineData("npx|-y|node@22.0.0")]
    [InlineData("npx|-y|tsx@4.0.0|server.ts")]
    [InlineData("npx|-y|corepack@0.30.0|evil")]
    [InlineData("uvx|uv@0.5.0|tool|run|evil")]
    [InlineData("uvx|pip==24.0|install|evil")]
    [InlineData("uvx|PIP==24.0|unheard-of")]
    [InlineData("uvx|pipx==1.7.0|run|evil")]
    [InlineData("pipx|run|poetry==1.8.0|run|x")]
    [InlineData("deno|run|npm:npm@11.0.0|exec|evil")]
    [InlineData("docker|run|debian@sha256:" + Sha + "|apt-get|install|-y|evil")]
    [InlineData("docker|run|debian@sha256:" + Sha + "|/usr/bin/apt|install|evil")]
    [InlineData("docker|run|alpine@sha256:" + Sha + "|apk|add|evil")]
    [InlineData("docker|run|image@sha256:" + Sha + "|pip3|install|evil")]
    [InlineData("docker|run|image@sha256:" + Sha + "|env|x")]
    [InlineData("docker|run|image@sha256:" + Sha + "|sh|/x.sh")]
    [InlineData("docker|run|vendor/node@sha256:" + Sha)]
    [InlineData("podman|run|--rm|image@sha256:" + Sha + "|dnf|install|evil")]
    public void A_package_that_runs_what_it_is_told_is_never_fixed(string command)
    {
        ConnectionCode code = Of(command);

        (code.Fetches, code.Packages.Count, code.IsFixed).ShouldBe((true, 1, false));
    }

    /// <summary>Whether the tool still reads it there or not: a word that names where packages come from leaves nothing sure.</summary>
    [Theory]
    [InlineData("--registry=http://example.com")]
    [InlineData("--registry")]
    [InlineData("--@scope:registry=http://example.com")]
    [InlineData("--index-url")]
    [InlineData("--extra-index-url=http://example.com")]
    [InlineData("--default-index")]
    [InlineData("--find-links")]
    [InlineData("--package")]
    [InlineData("--Package=other")]
    [InlineData("--from")]
    [InlineData("--spec=other")]
    [InlineData("--with")]
    [InlineData("--source")]
    public void An_option_after_the_package_that_names_a_source_leaves_nothing_fixed(string option) =>
        Shapes().Select(shape => Of(shape.Data + "|" + option)).ShouldAllBe(code => !code.IsFixed);

    public static TheoryData<string> Shapes() =>
    [
        "npx|good@1.2.3|one", "npx|-y|good@1.2.3|one", "npx|--yes|good@1.2.3|one",
        "npm|exec|--|good@1.2.3|one", "npm|exec|-y|--|good@1.2.3|one", "npm|exec|--yes|--|good@1.2.3|one", "npm|x|--yes|--|good@1.2.3|one",
        "bunx|good@1.2.3|one", "bun|x|good@1.2.3|one", "pnpm|dlx|good@1.2.3|one", "pnpx|good@1.2.3|one", "pnx|good@1.2.3|one", "yarn|dlx|good@1.2.3|one",
        "uvx|good==1.2.3|one", "uvx|good@1.2.3|one", "uv|tool|run|good==1.2.3|one", "pipx|run|good==1.2.3|one",
        "docker|run|good@sha256:" + Sha + "|one", "docker|run|-i|--rm|good@sha256:" + Sha + "|one", "docker|run|--rm|--interactive|good@sha256:" + Sha + "|one",
        "docker|container|run|-i|--rm|good@sha256:" + Sha + "|one", "podman|run|-i|--rm|good@sha256:" + Sha + "|one", "podman|container|run|-i|--rm|good@sha256:" + Sha + "|one",
        "nerdctl|run|-i|--rm|good@sha256:" + Sha + "|one", "go|run|example.com/good@v1.2.3|one",
        "deno|run|npm:good@1.2.3|one", "deno|run|-A|npm:good@1.2.3|one", "deno|run|--allow-all|npm:good@1.2.3|one", "deno|npm:good@1.2.3|one",
    ];

    /// <summary>
    /// The assurance is for these shapes only. A tool that takes the word after an option it doesn't know as that option's value runs another one
    /// (infosec over stream C, M-1, second round): so is every option, at every place, and with or without a value.
    /// </summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void An_option_anywhere_before_the_package_leaves_nothing_fixed(string shape)
    {
        Of(shape).IsFixed.ShouldBeTrue();
        string[] words = shape.Split('|');
        int package = Array.FindIndex(words, word => word.Contains("good", StringComparison.Ordinal));
        string[] options = ["--unheard-of", "-Z", "--unheard-of=x", "--bun", "--registry=http://example.com", "-p", "--package", "--from", "--spec", "--python", "--with", "-q", "--no-cache", "-eKEY", "--env=KEY", "--env-file", "--", "-"];
        foreach (string option in options)
        {
            for (int at = 1; at <= package; at++)
            {
                foreach (string[] put in new[] { [option], new[] { option, "other" } })
                {
                    string[] changed = [.. words[..at], .. put, .. words[at..]];
                    ConnectionCode code = CommandCode.Of(changed[0], changed[1..]);
                    (code.IsFixed, code.Packages.Contains(words[package])).ShouldBe((false, false), string.Join(' ', changed));
                }
            }
        }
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
    [InlineData("npx|--bun|a@1.2.3|b")]
    [InlineData("npm|exec|--bun|a@1.2.3|--|b")]
    [InlineData("npx|-q|good@1.2.3")]
    [InlineData("npx|-y|--|good@1.2.3")]
    [InlineData("npx|-p|one@1.0.0|--package=two@2.0.0|run-it")]
    [InlineData("npx|-p|good@1.2.3|npx|other")]
    [InlineData("npm|exec|good@1.2.3")]
    [InlineData("npm|exec|--yes|server@1.2.3|one")]
    [InlineData("npm|exec|server@1.2.3|--|--package=other")]
    [InlineData("bunx|--bun|good@1.2.3")]
    [InlineData("pnpm|dlx|good@1.2.3|--registry=http://example.com")]
    [InlineData("uvx|--from|pkg==1.0|tool")]
    [InlineData("uvx|--with|other|pkg==1.0")]
    [InlineData("uvx|--python|3.12|pkg==1.0")]
    [InlineData("pipx|run|--spec|pkg==1.0|tool")]
    [InlineData("pipx|run|--python|3.12|pkg==1.0")]
    [InlineData("docker|run|-e|KEY=x|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|image@sha256:" + Sha + "|KEY")]
    [InlineData("docker|run|-e|KEY*|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|DOCKER_HOST|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|PATH|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|KEY|--unheard-of|x|image@sha256:" + Sha)]
    [InlineData("docker|run|-e|-i|KEY|image@sha256:" + Sha)]
    [InlineData("docker|run|-eKEY|image@sha256:" + Sha)]
    [InlineData("docker|run|--env=KEY|image@sha256:" + Sha)]
    [InlineData("docker|run|--env-file|KEY|image@sha256:" + Sha)]
    [InlineData("docker|run|-e")]
    [InlineData("docker|run|-e|KEY")]
    [InlineData("nerdctl|run|-e|KEY|image@sha256:" + Sha)]
    [InlineData("deno|x|npm:server@1.2.3")]
    [InlineData("deno|x|server@1.2.3")]
    [InlineData("deno|serve|npm:server@1.2.3")]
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
    [InlineData("npx|-p|tsx@4.0.0|tsx|-e|x", "fetches, code")]
    [InlineData("npx|-q|tsx@4.0.0|-e|x", "fetches, code")]
    [InlineData("npx|-p|good@1.2.3|sh|-c|x", "fetches, code")]
    [InlineData("deno|x|npm:tsx@4.0.0|-e|x", "fetches, code")]
    [InlineData("docker|run|-t|vendor/python@sha256:0|-c|x", "fetches, code")]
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

    /// <summary>
    /// The page's state and the user's answer wait for this, so words that make each of them look like a program with all the others after it take no
    /// longer than others (review of stream C). What was seen is still said, and what wasn't is never taken for nothing.
    /// </summary>
    [Theory]
    [InlineData("sh", "-a", "can't tell")]
    [InlineData("node", "--unheard-of", "can't tell")]
    [InlineData("deno", "x", "can't tell, fetches")]
    [InlineData("deno", "-x", "can't tell")]
    [InlineData("npm", "-x", "can't tell")]
    [InlineData("npx", "-x", "fetches")]
    [InlineData("npx", "sh -a", "fetches")]
    [InlineData("go", "run", "can't tell")]
    [InlineData("docker", "container", "can't tell")]
    public void The_longest_command_is_read_with_a_set_number_of_looks_at_each_word(string one, string other, string said)
    {
        string[] words = [.. Enumerable.Repeat(new[] { one, other }, ConnectionQuestion.MostCharacters / (one.Length + other.Length)).SelectMany(pair => pair)];
        CommandCode.Looks looks = new();
        ConnectionCode code = CommandCode.Of(words[0], words[1..], looks);

        Said(code).ShouldBe(said);
        looks.Count.ShouldBeLessThan(words.Length * 4 * CommandCode.MostOptions);

        // The same words in one argument, as a script has them.
        looks = new();
        code = CommandCode.Of("/opt/server", [string.Join(' ', words)], looks);
        code.CannotTell.ShouldBeTrue();
        looks.Count.ShouldBeLessThan(words.Length * 4 * CommandCode.MostOptions);
    }

    [Fact]
    public void What_was_seen_before_the_limit_is_still_said_and_nothing_is_fixed_beyond_it()
    {
        string[] many = [.. Enumerable.Repeat("-a", CommandCode.MostOptions + 1)];

        Said(CommandCode.Of("sh", [.. many, "-c", "x"])).ShouldBe("can't tell");
        Said(CommandCode.Of("/opt/server", ["npx", "good", "sh", "-c", "x", "sh", .. many, "-c", "x"])).ShouldBe("can't tell, fetches, code");
        ConnectionCode code = CommandCode.Of("npx", ["good@1.2.3", "bash", .. many, "-c", "x"]);
        (Said(code), code.IsFixed).ShouldBe(("can't tell, fetches", false));

        // It is the options of one program that are counted, not the words.
        CommandCode.Of("npx", ["good@1.2.3", .. many]).IsFixed.ShouldBeTrue();
    }

    private static string Said(ConnectionCode code) => string.Join(", ", new[] { code.CannotTell ? "can't tell" : null, code.Fetches ? "fetches" : null, code.HasCode ? "code" : null }.OfType<string>());

    private static ConnectionCode Of(string command)
    {
        string[] words = command.Split('|');
        return CommandCode.Of(words[0], words[1..]);
    }
}
