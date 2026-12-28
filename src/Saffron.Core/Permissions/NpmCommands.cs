namespace Saffron.Core.Permissions;

/// <summary>
/// Which command npm runs for a word, as its own resolver reads it (npm 11.11.0, <c>lib/utils/cmd-list.js</c>; feature 0046, AC-5): capitals
/// become <c>-</c> and a small letter, then an exact command, then an alias, then any beginning that only one of them has (<c>pu</c> is
/// <c>publish</c>, <c>to</c> is <c>token</c>).
/// </summary>
internal static class NpmCommands
{
    private static readonly HashSet<string> Commands = new(StringComparer.Ordinal)
    {
        "access", "adduser", "audit", "bugs", "cache", "ci", "completion", "config", "dedupe", "deprecate", "diff", "dist-tag", "docs", "doctor",
        "edit", "exec", "explain", "explore", "find-dupes", "fund", "get", "help", "help-search", "init", "install", "install-ci-test",
        "install-test", "link", "ll", "login", "logout", "ls", "org", "outdated", "owner", "pack", "ping", "pkg", "prefix", "profile", "prune",
        "publish", "query", "rebuild", "repo", "restart", "root", "run", "sbom", "search", "set", "shrinkwrap", "star", "stars", "start", "stop",
        "team", "test", "token", "trust", "undeprecate", "uninstall", "unpublish", "unstar", "update", "version", "view", "whoami",
    };

    /// <summary>The aliases of what <see cref="Publishing"/> lists.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["author"] = "owner",
        ["dist-tags"] = "dist-tag",
        ["add-user"] = "adduser",
        ["ogr"] = "org",
    };

    /// <summary>The aliases of every other command: they publish nothing, but a beginning they share with a command that does is nobody's.</summary>
    private static readonly HashSet<string> OtherAliases = new(StringComparer.Ordinal)
    {
        "home", "issues", "info", "show", "find", "add", "unlink", "remove", "rm", "r", "un", "rb", "list", "ln", "create", "i", "it", "cit", "up",
        "c", "s", "se", "tst", "t", "ddp", "v", "run-script", "clean-install", "clean-install-test", "x", "why", "la", "verison", "ic", "innit", "in",
        "ins", "inst", "insta", "instal", "isnt", "isnta", "isntal", "isntall", "install-clean", "isntall-clean", "hlep", "upgrade", "udpate", "rum",
        "sit", "urn",
    };

    /// <summary>What changes a registry, or who may: publishing, its tags and marks, logins and tokens, and the owners' and teams' rights.</summary>
    private static readonly HashSet<string> Publishing = new(StringComparer.Ordinal)
    {
        "publish", "unpublish", "deprecate", "undeprecate", "dist-tag", "login", "adduser", "token", "access", "owner", "team", "trust", "org", "profile",
    };

    public static bool Publishes(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return Resolve(word) is string command && Publishing.Contains(command);
    }

    private static string? Resolve(string word)
    {
        string name = string.Concat(word.Select(character => char.IsAsciiLetterUpper(character) ? "-" + char.ToLowerInvariant(character) : character.ToString()));
        if (Commands.Contains(name))
        {
            return name;
        }

        if (OtherAliases.Contains(name))
        {
            return null;
        }

        if (Aliases.TryGetValue(name, out string? command))
        {
            return command;
        }

        string[] begun = [.. Commands.Concat(Aliases.Keys).Concat(OtherAliases).Where(known => known.StartsWith(name, StringComparison.Ordinal)).Take(2)];
        return begun is [string only] ? Aliases.GetValueOrDefault(only, only) : null;
    }
}
