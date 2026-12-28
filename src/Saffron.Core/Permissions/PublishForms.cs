using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// Feature 0046, AC-5 (R-080): whether a command could publish, or be a package manager's login or token form, which is the user's to
/// answer: a registry is reachable without the network, and what is published can't be taken back. Read by the words of the command and not
/// their order. Where Saffron can read the whole of it, a program answers for its own words only; otherwise every word of the text
/// counts, so <c>echo publish | xargs npm</c> and <c>C=publish; npm $C</c> do. It errs towards the user. What a script does behind its name
/// (<c>npm run release</c>, <c>make publish</c>), and a name the shell puts together, can't be read from the text: those are the checker's to refuse.
/// </summary>
internal static partial class PublishForms
{
    /// <summary>Settings that hold a registry's login, whichever program writes them.</summary>
    private static readonly string[] LoginSettings = ["_authtoken", ":_auth", ":_password"];

    /// <summary>The npm family, and what starts one of its tools.</summary>
    private static readonly HashSet<string> Npm = new(StringComparer.Ordinal)
    {
        "npm", "npm-cli", "pnpm", "pnpx", "yarn", "yarnpkg", "bun", "npx", "npx-cli", "bunx", "corepack", "lerna", "changeset", "deno", "jsr",
    };

    /// <summary>Programs that do nothing but release.</summary>
    private static readonly HashSet<string> Releasers = new(StringComparer.Ordinal) { "semantic-release", "release-it", "cargo-release", Np };

    /// <summary>One of <see cref="Releasers"/>, and too short a word to look for in a whole text: Python calls numpy so.</summary>
    private const string Np = "np";

    private static readonly (string[] Programs, Func<string, bool> Publishes)[] Others =
    [
        (["yarn", "yarnpkg"], Any("tag")),
        (["cargo"], Any("publish", "login", "yank", "owner", "release", "smart-release")),
        (["twine"], Any("upload", "register")),
        (["poetry", "uv", "hatch", "flit", "pdm", "rye", "maturin"], Any("publish", "upload")),
        (["setup.py"], Any("upload", "register", "upload_docs")),
        (["vsce", "ovsx"], Any("publish", "unpublish", "login", "create-publisher")),
        (["gem"], Any("push", "signin", "yank", "owner")),
        (["rake"], word => word.Split(':')[0] == "release"),
        (["nuget"], Any("push", "setapikey", "delete")),
        (["mix", "rebar3"], Any("hex.publish", "publish")),
        (["dart", "flutter"], Any("publish")),
        (["pod"], Any("trunk")),
        (["docker", "podman", "nerdctl", "buildah", "helm", "oras", "crane"], Any("push", "--push", "login")),
        (["mvn", "mvnw", "mvnd"], IsMavenRelease),
        (["gradle", "gradlew"], IsGradleRelease),
        (["sbt"], IsSbtRelease),
        (["goreleaser"], Any("release", "publish")),
        (["conan", "conda", "anaconda", "luarocks", "cabal"], Any("upload")),
        (["melos"], Any("publish")),
        (["swift"], Any("package-registry")),
        (["nx"], Any("release")),
        (["lerna"], Any("version")),
    ];

    public static bool Matches(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string text = command.Replace("\\\n", string.Empty, StringComparison.Ordinal);
        IReadOnlyList<string> words = CommandText.Words(text);
        if (LoginSettings.Any(setting => text.Contains(setting, StringComparison.OrdinalIgnoreCase)) || words.Contains("_auth", StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        return CommandText.PartsOf(text, IsKnown) is { } parts
            ? parts.Any(part => Publishes([part.Program, .. part.Arguments.SelectMany(argument => CommandText.Words(argument.Text))], whole: false))
            : Publishes(words, whole: true) || StartsNp().IsMatch(text);
    }

    private static bool IsKnown(string program) =>
        IsNpm(program) || Releasers.Contains(program) || Others.Any(other => other.Programs.Contains(program));

    /// <summary>With yarn's own release files, which a project keeps as <c>yarn-4.5.0.cjs</c>.</summary>
    private static bool IsNpm(string program) => Npm.Contains(program) || program.StartsWith("yarn-", StringComparison.Ordinal);

    /// <param name="whole">The words are the whole text's, so that any of them may be the program.</param>
    private static bool Publishes(IReadOnlyList<string> words, bool whole)
    {
        HashSet<string> programs = [.. (whole ? words : words.Take(1)).SelectMany(word => (string[])[CommandText.ProgramOf(word), Named(word)])];
        bool npm = programs.Any(IsNpm);
        return programs.Any(program => Releasers.Contains(program) && (program != Np || npm || !whole))
            || (npm && words.Any(word => NpmCommands.Publishes(word) || NpmCommands.Publishes(word.ToLowerInvariant())))
            || Others.Any(other => other.Programs.Any(programs.Contains) && words.Any(word => other.Publishes(word.ToLowerInvariant())));

        // setup.py is a script's whole name, not a program's with an ending taken off.
        static string Named(string word) => word[(word.LastIndexOf('/') + 1)..].ToLowerInvariant();
    }

    private static Func<string, bool> Any(params string[] forms) => word => forms.Contains(word, StringComparer.Ordinal);

    /// <summary>The <c>deploy</c> phase, or a goal of a plugin that deploys, releases or publishes, by its short name or in full.</summary>
    private static bool IsMavenRelease(string word) =>
        !word.StartsWith('-') && (word.Contains("maven-deploy-plugin", StringComparison.Ordinal) || word.Contains("maven-release-plugin", StringComparison.Ordinal)
            || word.Split(':').Any(segment => segment.StartsWith("deploy", StringComparison.Ordinal) || segment.StartsWith("release", StringComparison.Ordinal)
                || segment.StartsWith("publish", StringComparison.Ordinal)));

    /// <summary>A task that publishes or uploads, by any of the shortened names Gradle takes for <c>publish</c>. Android's <c>assembleRelease</c> only builds.</summary>
    private static bool IsGradleRelease(string word) =>
        !word.StartsWith('-') && word.Split(':').Any(task => task.Contains("publish", StringComparison.Ordinal) || task.Contains("upload", StringComparison.Ordinal)
            || task.StartsWith("release", StringComparison.Ordinal) || (task.Length >= 2 && "publish".StartsWith(task, StringComparison.Ordinal)));

    /// <summary>A task that publishes, for one project or every Scala version; <c>publishLocal</c> and <c>publishM2</c> stay on the machine.</summary>
    private static bool IsSbtRelease(string word) =>
        word[(word.LastIndexOf('/') + 1)..].TrimStart('+') is "publish" or "publishsigned" or "release" || word.StartsWith("sonatype", StringComparison.Ordinal);

    /// <summary><c>np</c> where a command starts.</summary>
    [GeneratedRegex(@"(?:^|[\n;&|(])\s*np(?:\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex StartsNp();
}
