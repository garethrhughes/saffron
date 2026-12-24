using System.Collections.Frozen;

namespace Saffron.Contracts.Connections;

/// <summary>
/// The rule for the name of a connection's value, one for the engine and the page (issue #86, AC-31). <see cref="IsRefused"/> has the names no value of a connection's can have (feature 0040, AC-16), in the file or on the page, in any case: those by which a shell, a
/// loader, a language or a package manager is told what code to load, and those that change whom a program talks to. The list is fixed.
/// What Saffron sets for every server is set after the values, so none replaces it whether or not its name is here.
/// </summary>
public static class ConnectionValueNames
{
    private static readonly FrozenSet<string> Names = new[]
    {
        "PATH", "HOME", "USER", "LOGNAME", "SHELL", "IFS", "PS4", "SHELLOPTS", "BASHOPTS", "PROMPT_COMMAND", "CDPATH", "ZDOTDIR", "BASH_ENV", "ENV",
        "GCONV_PATH", "GLIBC_TUNABLES", "LOCPATH", "TMPDIR",
        "NODE_OPTIONS", "NODE_PATH", "NODE_EXTRA_CA_CERTS", "NODE_TLS_REJECT_UNAUTHORIZED",
        "VIRTUAL_ENV",
        "SSH_ASKPASS", "SSH_ASKPASS_REQUIRE", "SSH_AUTH_SOCK",
        "EDITOR", "VISUAL", "PAGER", "BROWSER", "LESSOPEN", "LESSCLOSE",
        "PERLLIB", "RUBYOPT", "RUBYLIB", "GEM_HOME", "GEM_PATH", "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "CLASSPATH", "PHPRC", "PHP_INI_SCAN_DIR",
        "GOFLAGS", "GOPROXY", "GOPATH", "GOROOT", "GOENV", "GOTOOLCHAIN", "GOSUMDB", "RUSTFLAGS",
        "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY", "SSL_CERT_FILE", "SSL_CERT_DIR", "REQUESTS_CA_BUNDLE",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Prefixes =
    [
        "LD_", "DYLD_", "XDG_",
        "NPM_CONFIG_", "YARN_", "PNPM_", "COREPACK_", "BUN_", "DENO_",
        "PYTHON", "PIP_", "UV_", "PIPX_", "POETRY_",
        "GIT_",
        "PERL5", "BUNDLE_", "DOTNET_", "CORECLR_", "COMPLUS_", "LUA_",
        "CARGO_", "RUSTC", "RUSTUP_",
        "OPENSSL_", "CURL_", "DOCKER_",
        "SAFFRON_",
    ];

    /// <summary>As many as one connection can list.</summary>
    public const int MostOfAConnection = 64;

    /// <summary>The most characters a name can have.</summary>
    public const int MostCharacters = 128;

    /// <summary>Whether <paramref name="name"/> has the form of a name: letters, digits and underscores of ASCII, and no digit first. It can be refused all the same.</summary>
    public static bool HasForm(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Length is > 0 and <= MostCharacters && !char.IsAsciiDigit(name[0]) && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    }

    public static bool IsRefused(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Names.Contains(name) || Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
