using Saffron.Contracts.Connections;
using Saffron.Core.Connections;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Connections;

/// <summary>Feature 0040, AC-16: a name that changes how a program loads its code, or where it talks to, is no value's.</summary>
public sealed class ConnectionValueNamesTests
{
    /// <summary>The brief's list, one of each prefix with something after it.</summary>
    private const string Refused =
        """
        PATH HOME USER LOGNAME SHELL IFS PS4 SHELLOPTS BASHOPTS PROMPT_COMMAND CDPATH ZDOTDIR BASH_ENV ENV LD_PRELOAD LD_LIBRARY_PATH LD_AUDIT DYLD_INSERT_LIBRARIES GCONV_PATH GLIBC_TUNABLES LOCPATH TMPDIR XDG_CONFIG_HOME
        NODE_OPTIONS NODE_PATH NODE_EXTRA_CA_CERTS NODE_TLS_REJECT_UNAUTHORIZED NPM_CONFIG_REGISTRY npm_config_registry YARN_RC_FILENAME PNPM_HOME COREPACK_HOME BUN_INSTALL DENO_DIR
        PYTHONPATH PYTHONSTARTUP PYTHONHOME PIP_INDEX_URL UV_INDEX UV_PYTHON PIPX_HOME POETRY_HOME VIRTUAL_ENV
        GIT_SSH_COMMAND GIT_CONFIG_GLOBAL SSH_ASKPASS SSH_ASKPASS_REQUIRE SSH_AUTH_SOCK
        EDITOR VISUAL PAGER BROWSER LESSOPEN LESSCLOSE
        PERL5LIB PERL5OPT PERLLIB RUBYOPT RUBYLIB GEM_HOME GEM_PATH BUNDLE_GEMFILE JAVA_TOOL_OPTIONS _JAVA_OPTIONS JDK_JAVA_OPTIONS CLASSPATH DOTNET_STARTUP_HOOKS CORECLR_PROFILER COMPLUS_X PHPRC PHP_INI_SCAN_DIR LUA_PATH
        GOFLAGS GOPROXY GOPATH GOROOT GOENV GOTOOLCHAIN GOSUMDB CARGO_HOME RUSTC RUSTC_WRAPPER RUSTUP_HOME RUSTFLAGS
        HTTP_PROXY https_proxy ALL_PROXY no_proxy SSL_CERT_FILE SSL_CERT_DIR OPENSSL_CONF CURL_CA_BUNDLE CURL_HOME REQUESTS_CA_BUNDLE DOCKER_HOST SAFFRON_BRIDGE
        """;

    public static TheoryData<string> RefusedNames => [.. Refused.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    [Theory]
    [MemberData(nameof(RefusedNames))]
    public void A_name_that_changes_how_programs_load_is_refused_in_any_case(string name)
    {
        ConnectionValueNames.IsRefused(name).ShouldBeTrue();
        ConnectionValueNames.IsRefused(name.ToLowerInvariant()).ShouldBeTrue();
        ConnectionValueNames.IsRefused(name.ToUpperInvariant()).ShouldBeTrue();
    }

    [Theory]
    [InlineData("GITHUB_TOKEN")]
    [InlineData("GITHUB_PERSONAL_ACCESS_TOKEN")]
    [InlineData("GOOGLE_API_KEY")]
    [InlineData("OPENAI_API_KEY")]
    [InlineData("SEMGREP_APP_TOKEN")]
    [InlineData("API_KEY")]
    [InlineData("ENVIRONMENT")]
    [InlineData("HOMEPAGE")]
    [InlineData("USERNAME")]
    [InlineData("MY_PATH")]
    [InlineData("SSH_KEY")]
    [InlineData("GOAL")]
    public void An_ordinary_name_is_not(string name) => ConnectionValueNames.IsRefused(name).ShouldBeFalse();

    /// <summary>In the file as on the page, and without the text, which may be a value put there by mistake.</summary>
    [Fact]
    public void A_file_that_lists_one_has_a_problem_that_does_not_repeat_it()
    {
        ConnectionProblem problem = ConnectionsFile.Parse(new YamlDotNetReader(), "connections:\n  a:\n    command: x\n    env: [KEY,\n      ld_preload]\n").Problems.ShouldHaveSingleItem();

        (problem.Id, problem.Line).ShouldBe(("a", 5));
        problem.Reason.ShouldNotContain("preload", Case.Insensitive);
        problem.Reason.ShouldContain("how programs");
    }
}
