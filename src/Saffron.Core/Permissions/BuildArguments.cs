using System.Text.RegularExpressions;

namespace Saffron.Core.Permissions;

/// <summary>
/// Round 2 (infosec M-1 and M-2, accepted on record): the arguments a build or test may have and still be covered by
/// <c>BuildsAndTests</c>, as a positive list per toolchain. Anything not listed is not covered: an option that runs a program
/// (<c>dotnet -p:PreBuildEvent=…</c>, go's <c>-ldflags=-extld=…</c>), loads code (<c>-logger</c>, a response file,
/// <c>pytest -p</c>), or names a file it writes or deletes (<c>-o</c>, <c>-bl</c>, <c>--basetemp</c>). Each option is matched
/// exactly, so a different case, a prefix or an abbreviation is not covered either. No glob anywhere.
/// </summary>
internal static partial class BuildArguments
{
    private static readonly string[] DotnetVerbs = ["build", "test", "restore"];
    private static readonly string[] CargoVerbs = ["build", "test", "check"];
    private static readonly string[] GoVerbs = ["build", "test", "vet"];

    private static readonly HashSet<string> DotnetSwitches = new(StringComparer.Ordinal) { "--no-restore", "--nologo", "-tl", "-tl:on", "-tl:off", "-tl:auto" };
    private static readonly HashSet<string> DotnetNamed = new(StringComparer.Ordinal) { "-c", "--configuration", "-f", "--framework", "-v", "--verbosity" };
    private static readonly HashSet<string> CargoSwitches = new(StringComparer.Ordinal) { "--lib", "--bins", "--tests", "--release", "-q", "--all", "--workspace" };
    private static readonly HashSet<string> GoSwitches = new(StringComparer.Ordinal) { "v", "race", "short" };
    private static readonly HashSet<string> PytestStyles = new(StringComparer.Ordinal) { "auto", "long", "short", "line", "native", "no" };

    /// <summary>Whether <paramref name="program"/> with <paramref name="arguments"/> is a listed build or test.</summary>
    public static bool Accepts(string program, IReadOnlyList<ShellWord> arguments)
    {
        if (arguments.Any(argument => argument.HasGlob || argument.Text.Length == 0))
        {
            return false;
        }

        string[] words = [.. arguments.Select(argument => argument.Text)];
        string verb = words.Length > 0 ? words[0] : string.Empty;
        return program switch
        {
            "dotnet" => DotnetVerbs.Contains(verb) && Dotnet(verb, words[1..]),
            "cargo" => CargoVerbs.Contains(verb) && Cargo(verb, words[1..]),
            "go" => GoVerbs.Contains(verb) && Go(words[1..]),
            "npm" => words is ["test"],
            "pytest" => Pytest(words),
            "python" or "python3" => words is ["-m", "pytest", ..] && Pytest(words[2..]),
            _ => false,
        };
    }

    /// <summary>
    /// dotnet build, test, restore: one project or solution path, <c>-c</c>, <c>-f</c>, <c>-v</c> with a plain name,
    /// <c>--no-restore</c>, <c>--nologo</c>, <c>-tl</c>, and for test <c>--no-build</c> and <c>--filter</c>. D-20: for build and
    /// test the path may be given as <c>--solution</c> or <c>--project</c> (relative, no <c>..</c> segment); restore may have
    /// <c>--locked-mode</c>. A value is passed
    /// on to MSBuild as a property, where <c>;</c> and <c>,</c> start another, so values hold neither.
    /// </summary>
    private static bool Dotnet(string verb, string[] words)
    {
        bool operand = false;
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (DotnetSwitches.Contains(word) || (word == "--no-build" && verb == "test") || (word == "--locked-mode" && verb == "restore"))
            {
                continue;
            }

            // D-20: --solution and --project name the one path, relative and with no ".." segment.
            if (word is "--solution" or "--project" && verb is "build" or "test")
            {
                if (operand || ++index >= words.Length || !PathOperand().IsMatch(words[index]) || words[index].Split('/').Contains(".."))
                {
                    return false;
                }

                operand = true;
                continue;
            }

            if (DotnetNamed.Contains(word) || (word == "--filter" && verb == "test"))
            {
                if (++index >= words.Length || !(word == "--filter" ? FilterValue() : NameValue()).IsMatch(words[index]))
                {
                    return false;
                }

                continue;
            }

            // Round 3 (B4): the bare path, like --solution's, has no ".." segment.
            if (operand || !PathOperand().IsMatch(word) || word.Split('/').Contains(".."))
            {
                return false;
            }

            operand = true;
        }

        return true;
    }

    /// <summary>
    /// cargo build, test, check: <c>-p</c>/<c>--package</c> with a name, <c>--lib</c>, <c>--bins</c>, <c>--tests</c>,
    /// <c>--release</c>, <c>-q</c>, <c>--all</c>, <c>--workspace</c>; for test one name filter, then after <c>--</c> plain
    /// words only (no option of the test harness, such as <c>--logfile</c>).
    /// </summary>
    private static bool Cargo(string verb, string[] words)
    {
        bool filter = false;
        bool harness = false;
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (harness)
            {
                if (!PlainWord().IsMatch(word))
                {
                    return false;
                }

                continue;
            }

            if (word == "--" && verb == "test")
            {
                harness = true;
                continue;
            }

            if (CargoSwitches.Contains(word))
            {
                continue;
            }

            if (word is "-p" or "--package")
            {
                if (++index >= words.Length || !NameValue().IsMatch(words[index]))
                {
                    return false;
                }

                continue;
            }

            if (word.StartsWith("--package=", StringComparison.Ordinal))
            {
                if (!NameValue().IsMatch(word["--package=".Length..]))
                {
                    return false;
                }

                continue;
            }

            if (filter || verb != "test" || !PlainWord().IsMatch(word))
            {
                return false;
            }

            filter = true;
        }

        return true;
    }

    /// <summary>
    /// go build, test, vet: <c>-v</c>, <c>-race</c>, <c>-short</c>, <c>-run</c> with a pattern, <c>-count</c> with a number,
    /// <c>-timeout</c> with a duration (each with one dash or two, a value after <c>=</c> or as the next word), and package paths.
    /// </summary>
    private static bool Go(string[] words)
    {
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (!word.StartsWith('-'))
            {
                if (!PackagePath().IsMatch(word))
                {
                    return false;
                }

                continue;
            }

            string flag = word.StartsWith("--", StringComparison.Ordinal) ? word[2..] : word[1..];
            int equals = flag.IndexOf('=', StringComparison.Ordinal);
            string name = equals < 0 ? flag : flag[..equals];
            if (GoSwitches.Contains(name))
            {
                if (equals >= 0)
                {
                    return false;
                }

                continue;
            }

            Regex? value = name switch
            {
                "run" => GoPattern(),
                "count" => Count(),
                "timeout" => GoDuration(),
                _ => null,
            };
            string? given = equals >= 0 ? flag[(equals + 1)..] : ++index < words.Length ? words[index] : null;
            if (value is null || given is null || !value.IsMatch(given))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// pytest: <c>-q</c>, <c>-v</c>, <c>-x</c> (alone or clustered), <c>-k</c> and <c>-m</c> with an expression,
    /// <c>--maxfail</c> with a number, <c>--tb</c> with a style, and test paths or node ids. No <c>@</c> file of arguments.
    /// </summary>
    private static bool Pytest(string[] words)
    {
        for (int index = 0; index < words.Length; index++)
        {
            string word = words[index];
            if (word is "-k" or "-m")
            {
                if (++index >= words.Length || words[index].StartsWith('-') || words[index].StartsWith('@'))
                {
                    return false;
                }

                continue;
            }

            if (word is "--maxfail" or "--tb")
            {
                if (++index >= words.Length || !PytestValue(word, words[index]))
                {
                    return false;
                }

                continue;
            }

            if (word.StartsWith("--maxfail=", StringComparison.Ordinal) || word.StartsWith("--tb=", StringComparison.Ordinal))
            {
                int equals = word.IndexOf('=', StringComparison.Ordinal);
                if (!PytestValue(word[..equals], word[(equals + 1)..]))
                {
                    return false;
                }

                continue;
            }

            if (word.StartsWith('-'))
            {
                if (word.Length < 2 || word[1] == '-' || word[1..].Any(option => option is not ('q' or 'v' or 'x')))
                {
                    return false;
                }

                continue;
            }

            if (word.StartsWith('@'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool PytestValue(string option, string value) => option == "--tb" ? PytestStyles.Contains(value) : Count().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NameValue();

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._~=!&|()-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FilterValue();

    /// <summary>A relative path that MSBuild cannot read as a switch or a response file: no leading <c>-</c>, <c>/</c> or <c>@</c>.</summary>
    [GeneratedRegex("^[A-Za-z0-9._][A-Za-z0-9._/+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PathOperand();

    [GeneratedRegex("^[A-Za-z0-9._][A-Za-z0-9._/~+-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PackagePath();

    [GeneratedRegex("^[A-Za-z0-9_][A-Za-z0-9_.:-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PlainWord();

    [GeneratedRegex("^[^-@].*$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex GoPattern();

    [GeneratedRegex("^[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex Count();

    [GeneratedRegex("^([0-9]+(\\.[0-9]+)?(ns|us|ms|s|m|h))+$|^0$", RegexOptions.CultureInvariant)]
    private static partial Regex GoDuration();
}
