namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0046, AC-5 (R-080): whether a command could be a package manager's publish, login or token form, which is the user's to
/// answer: a registry is reachable without the network, and what is published can't be taken back. Read from any text, parsed or not, by
/// the words in it and not their order, so <c>echo publish | xargs npm</c> and <c>C=publish; npm $C</c> count. It errs towards the user.
/// </summary>
internal static class PublishForms
{
    /// <summary>Settings that hold a registry's login, whichever program writes them.</summary>
    private static readonly string[] LoginSettings = ["_authtoken", ":_auth", ":_password"];

    /// <summary>The npm family, and what starts one of its tools.</summary>
    private static readonly string[] Npm = ["npm", "npm-cli.js", "pnpm", "yarn", "bun", "npx", "bunx", "corepack", "lerna", "changeset"];

    /// <summary>npm takes any abbreviation that means one command, so each is matched by a start of at least this length.</summary>
    private static readonly (string Word, int Least)[] NpmForms =
        [("publish", 3), ("unpublish", 3), ("login", 4), ("adduser", 4), ("add-user", 4), ("token", 3), ("dist-tag", 5), ("deprecate", 3)];

    private static readonly (string[] Programs, string[] Forms)[] Others =
    [
        (["cargo"], ["publish", "login", "yank", "owner"]),
        (["twine"], ["upload", "register"]),
        (["poetry", "uv", "hatch", "flit", "pdm"], ["publish"]),
        (["gem"], ["push", "signin", "yank", "owner"]),
        (["nuget", "nuget.exe"], ["push", "setapikey"]),
    ];

    public static bool Matches(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string text = command.Replace("\\\n", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        if (LoginSettings.Any(setting => text.Contains(setting, StringComparison.Ordinal)))
        {
            return true;
        }

        HashSet<string> words = Words(text);
        return words.Contains("_auth")
            || (Npm.Any(words.Contains) && NpmForms.Any(form => words.Any(word => word.Length >= form.Least && form.Word.StartsWith(word, StringComparison.Ordinal))))
            || Others.Any(other => other.Programs.Any(words.Contains) && other.Forms.Any(words.Contains));
    }

    /// <summary>Every word, with quotes and escapes taken out, split wherever a shell could split it, by its last path segment and without an <c>@version</c>.</summary>
    private static HashSet<string> Words(string text)
    {
        HashSet<string> words = new(StringComparer.Ordinal);
        string plain = string.Concat(text.Where(character => character is not ('\'' or '"' or '\\')));
        foreach (string word in plain.Split([' ', '\t', '\n', '\r', ';', '&', '|', '(', ')', '{', '}', '<', '>', '`', '$', '=', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            string last = word[(word.LastIndexOf('/') + 1)..];
            int version = last.IndexOf('@', StringComparison.Ordinal);
            words.Add(version > 0 ? last[..version] : last);
        }

        return words;
    }
}
