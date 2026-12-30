namespace Saffron.Core.Permissions;

/// <summary>Round 3 (D-21): what an option takes.</summary>
internal enum Arity
{
    /// <summary>Nothing: <c>-n</c>, <c>--count</c>. <c>--count=3</c> is not covered.</summary>
    None,

    /// <summary>A value: the rest of a short option's word or the next word; for a long option <c>=value</c> or the next word.</summary>
    Required,

    /// <summary>A value only after <c>=</c> (<c>--color=never</c>); the bare option takes nothing.</summary>
    Optional,

    /// <summary>A long option whose value is needed, and read only after <c>=</c> (git's <c>--format=%h</c>); the bare option is not covered.</summary>
    Attached,
}

/// <summary>
/// A reading program's options (feature 0031; round 3, D-21): a positive list, each option with its arity, short and long,
/// matched exactly. An option not on the list, a GNU abbreviation of a listed long option among them, is not covered. Read
/// as GNU getopt reads them: options before <c>--</c>, short options clustered, a short option that takes a value ending its
/// cluster. A second check stands behind the list: every word that starts with a dash, an option's value and a word after
/// <c>--</c> included, is checked against the options the program refuses, a refused long option by any prefix of its name.
/// </summary>
/// <param name="GlobSafe">A glob may stand in an operand (D-3): no option of the program writes a file or runs one.</param>
/// <param name="Short">The short options and what each takes.</param>
/// <param name="Long">The long options (with their dashes) and what each takes.</param>
/// <param name="RefusedShort">The short options that make the part not covered wherever they stand.</param>
/// <param name="RefusedLong">The long options that make the part not covered wherever they stand, by any prefix.</param>
/// <param name="RefusesConfigFile">ugrep's <c>---FILE</c>, a config file read from any argument: a word starting <c>---</c> is refused.</param>
/// <param name="Numeric">head's and tail's <c>-N</c>: a dash and digits, alone, is a count.</param>
/// <param name="MostOperands">The most operands: <c>uniq</c>'s second would be a file it writes.</param>
/// <param name="RefusesPlusOperand">An operand starting <c>+</c> is refused: <c>tail</c>'s obsolete <c>+N[bcl][f]</c> form, which can follow.</param>
internal sealed record ProgramOptions(
    bool GlobSafe, IReadOnlyDictionary<char, Arity> Short, IReadOnlyDictionary<string, Arity> Long, string RefusedShort = "",
    IReadOnlyList<string>? RefusedLong = null, bool RefusesConfigFile = false, bool Numeric = false, int MostOperands = int.MaxValue, bool RefusesPlusOperand = false)
{
    /// <summary>Whether the arguments are covered.</summary>
    /// <param name="patternOptions">grep's: the short options whose value is a pattern, where a glob is never allowed.</param>
    /// <param name="patternLongOptions">grep's: the long options whose value is a pattern.</param>
    public bool Accepts(IReadOnlyList<ShellWord> arguments, string patternOptions = "", IReadOnlyList<string>? patternLongOptions = null) =>
        Operands(arguments, patternOptions, patternLongOptions) is not null;

    /// <summary>The operands when the arguments are covered; null when they are not.</summary>
    /// <param name="given">Feature 0046: told of each option in order, with its dashes and the value it takes (null when it takes none).</param>
    public IReadOnlyList<ShellWord>? Operands(
        IReadOnlyList<ShellWord> arguments, string patternOptions = "", IReadOnlyList<string>? patternLongOptions = null, Action<string, ShellWord?>? given = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if ((!GlobSafe && arguments.Any(argument => argument.HasGlob)) || arguments.Any(argument => Refused(argument.Text)))
        {
            return null;
        }

        bool options = true;
        bool patternGiven = false;
        List<ShellWord> operands = [];
        for (int index = 0; index < arguments.Count; index++)
        {
            ShellWord argument = arguments[index];
            string word = argument.Text;
            if (options && word == "--")
            {
                options = false;
                continue;
            }

            if (options && word.Length > 2 && word.StartsWith("--", StringComparison.Ordinal))
            {
                int equals = word.IndexOf('=', StringComparison.Ordinal);
                string name = equals < 0 ? word : word[..equals];
                if (!Long.TryGetValue(name, out Arity arity) || (equals >= 0 && arity == Arity.None) || (equals < 0 && arity == Arity.Attached))
                {
                    return null;
                }

                bool pattern = (patternLongOptions ?? []).Contains(name);
                patternGiven |= pattern;
                if (arity == Arity.Required && equals < 0)
                {
                    if (++index >= arguments.Count)
                    {
                        return null;
                    }

                    argument = arguments[index];
                    given?.Invoke(name, argument);
                }
                else
                {
                    given?.Invoke(name, equals < 0 ? null : argument with { Text = word[(equals + 1)..] });
                }

                if (pattern && argument.HasGlob)
                {
                    return null;
                }

                continue;
            }

            if (options && word.Length > 1 && word[0] == '-')
            {
                if (Numeric && word[1..].All(char.IsAsciiDigit))
                {
                    continue;
                }

                for (int at = 1; at < word.Length; at++)
                {
                    char option = word[at];
                    if (!Short.TryGetValue(option, out Arity arity))
                    {
                        return null;
                    }

                    if (arity == Arity.None)
                    {
                        given?.Invoke($"-{option}", null);
                        continue;
                    }

                    bool pattern = patternOptions.Contains(option, StringComparison.Ordinal);
                    patternGiven |= pattern;
                    if (at + 1 == word.Length && arity == Arity.Required)
                    {
                        if (++index >= arguments.Count)
                        {
                            return null;
                        }

                        argument = arguments[index];
                        given?.Invoke($"-{option}", argument);
                    }
                    else
                    {
                        given?.Invoke($"-{option}", at + 1 == word.Length ? null : argument with { Text = word[(at + 1)..] });
                    }

                    if (pattern && argument.HasGlob)
                    {
                        return null;
                    }

                    break;
                }

                continue;
            }

            operands.Add(argument);
            if (operands.Count > MostOperands || (RefusesPlusOperand && word.StartsWith('+')))
            {
                return null;
            }
        }

        // grep: with no pattern option, its first operand is the pattern.
        if (patternOptions.Length > 0 && !patternGiven && operands.Count > 0 && operands[0].HasGlob)
        {
            return null;
        }

        return operands;
    }

    /// <summary>
    /// The second check: a word that starts with a dash and names a refused option, wherever it stands. Round 4 (infosec
    /// M-1, D-28): a long name is refused when it is a prefix of a refused one (an abbreviation) or a refused one is a prefix
    /// of it (ugrep reads <c>--configFILE</c>); and, where the program refuses it, any word starting <c>---</c>.
    /// </summary>
    private bool Refused(string word)
    {
        if (word.Length < 2 || word[0] != '-' || word == "--")
        {
            return false;
        }

        if (RefusesConfigFile && word.StartsWith("---", StringComparison.Ordinal))
        {
            return true;
        }

        if (word[1] == '-')
        {
            int equals = word.IndexOf('=', StringComparison.Ordinal);
            string name = equals < 0 ? word : word[..equals];
            return (RefusedLong ?? []).Any(refused => refused.StartsWith(name, StringComparison.Ordinal) || name.StartsWith(refused, StringComparison.Ordinal));
        }

        return word.AsSpan(1).IndexOfAny(RefusedShort) >= 0;
    }
}

/// <summary>
/// The option lists of the reading programs (feature 0031; round 3, D-21), each chosen from the program's GNU manual and
/// the forms agents use, kept small. A program found in <c>/usr/bin</c> is trusted by name: a different implementation
/// (ugrep, busybox, uutils) may read these options differently (R-083).
/// </summary>
internal static class Options
{
    private static Dictionary<char, Arity> Shorts(string none, string required = "")
    {
        Dictionary<char, Arity> shorts = [];
        foreach (char option in none)
        {
            shorts.Add(option, Arity.None);
        }

        foreach (char option in required)
        {
            shorts.Add(option, Arity.Required);
        }

        return shorts;
    }

    private static Dictionary<string, Arity> Longs(string[] none, string[]? required = null, string[]? optional = null)
    {
        Dictionary<string, Arity> longs = new(StringComparer.Ordinal);
        foreach (string option in none)
        {
            longs.Add(option, Arity.None);
        }

        foreach (string option in required ?? [])
        {
            longs.Add(option, Arity.Required);
        }

        foreach (string option in optional ?? [])
        {
            longs.Add(option, Arity.Optional);
        }

        return longs;
    }

    /// <summary>
    /// GNU grep 3.12. No <c>-d</c>/<c>--directories</c> or <c>-D</c>/<c>--devices</c> (B3), no <c>--group-separator</c>,
    /// whose value is optional in ugrep and required in GNU grep (B2), no <c>--label</c> or <c>--binary-files</c>. ugrep's
    /// options that run a program, read a config or write one stay refused wherever they stand, with its <c>---FILE</c> and
    /// <c>-Q</c>/<c>--query</c> (round 4, D-28). Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions Grep = new(
        GlobSafe: false,
        Short: Shorts(none: "rRnilLcvwxEFGPHhoqsaI", required: "efmABC"),
        Long: Longs(
            none: ["--recursive", "--dereference-recursive", "--line-number", "--ignore-case", "--no-ignore-case", "--files-with-matches",
                "--files-without-match", "--count", "--invert-match", "--word-regexp", "--line-regexp", "--extended-regexp",
                "--fixed-strings", "--basic-regexp", "--perl-regexp", "--with-filename", "--no-filename", "--only-matching", "--quiet",
                "--silent", "--no-messages", "--text"],
            required: ["--regexp", "--file", "--max-count", "--after-context", "--before-context", "--context", "--include", "--exclude",
                "--exclude-dir"],
            optional: ["--color", "--colour"]),
        RefusedShort: "Q",
        RefusedLong: ["--filter", "--filter-magic-label", "--pager", "--view", "--config", "--save-config", "--format-open", "--query"],
        RefusesConfigFile: true);

    /// <summary>
    /// ripgrep: no <c>--pre</c>, <c>--pre-glob</c>, <c>-z</c>/<c>--search-zip</c> or <c>--hostname-bin</c> (refused wherever
    /// they stand), and no <c>-r</c>/<c>--replace</c> or <c>--type-add</c> (not listed). Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions Rg = new(
        GlobSafe: false,
        Short: Shorts(none: "nNiSslcvwxFHIoquaL", required: "efmABCgtTMdj"),
        Long: Longs(
            none: ["--line-number", "--no-line-number", "--ignore-case", "--case-sensitive", "--smart-case", "--files-with-matches",
                "--files-without-match", "--count", "--count-matches", "--invert-match", "--word-regexp", "--line-regexp",
                "--fixed-strings", "--with-filename", "--no-filename", "--only-matching", "--quiet", "--hidden", "--no-ignore",
                "--follow", "--text", "--files", "--heading", "--no-heading", "--column", "--vimgrep", "--json", "--no-messages"],
            required: ["--regexp", "--file", "--max-count", "--after-context", "--before-context", "--context", "--glob", "--iglob",
                "--type", "--type-not", "--max-columns", "--max-depth", "--threads", "--color", "--sort", "--sortr"]),
        RefusedShort: "z",
        RefusedLong: ["--pre", "--pre-glob", "--search-zip", "--hostname-bin"]);

    public static readonly ProgramOptions Cat = new(
        GlobSafe: true,
        Short: Shorts(none: "AbeEnstTuv"),
        Long: Longs(none: ["--show-all", "--number-nonblank", "--show-ends", "--number", "--squeeze-blank", "--show-tabs", "--show-nonprinting"]));

    public static readonly ProgramOptions Head = new(
        GlobSafe: true,
        Short: Shorts(none: "qv", required: "cn"),
        Long: Longs(none: ["--quiet", "--silent"], required: ["--bytes", "--lines"]),
        Numeric: true);

    /// <summary>
    /// tail: never follows (<c>-f</c>, <c>-F</c>, <c>--follow</c>, the obsolete <c>+Nf</c> operand), and no <c>-s</c> or
    /// <c>--pid</c>, which only matter when following. Not glob-safe, since a glob can expand to a file named <c>-f</c>.
    /// </summary>
    public static readonly ProgramOptions Tail = new(
        GlobSafe: false,
        Short: Shorts(none: "qv", required: "cn"),
        Long: Longs(none: ["--quiet", "--silent"], required: ["--bytes", "--lines"]),
        RefusedShort: "fF",
        RefusedLong: ["--follow"],
        Numeric: true,
        RefusesPlusOperand: true);

    public static readonly ProgramOptions Wc = new(
        GlobSafe: true,
        Short: Shorts(none: "clmwL"),
        Long: Longs(none: ["--bytes", "--chars", "--lines", "--words", "--max-line-length"]));

    public static readonly ProgramOptions Ls = new(
        GlobSafe: true,
        Short: Shorts(none: "aAlhdFRrtS1i"),
        Long: Longs(none: ["--all", "--almost-all", "--human-readable", "--directory", "--recursive", "--reverse"], optional: ["--color"]));

    public static readonly ProgramOptions Stat = new(
        GlobSafe: true,
        Short: Shorts(none: "Lt", required: "c"),
        Long: Longs(none: ["--dereference", "--terse"], required: ["--format"]));

    public static readonly ProgramOptions Pwd = new(GlobSafe: false, Short: Shorts(none: "LP"), Long: Longs(none: []));

    public static readonly ProgramOptions True = new(GlobSafe: false, Short: Shorts(none: string.Empty), Long: Longs(none: []));

    /// <summary>
    /// file 5.46: only reading and output forms. Refused wherever they stand: <c>-C</c>/<c>--compile</c> (writes a magic file),
    /// <c>-p</c>/<c>--preserve-date</c> (sets a file's times), <c>-S</c>/<c>--no-sandbox</c>, and <c>-z</c>/<c>-Z</c> and their
    /// long forms (an external decompressor). No <c>-F</c>/<c>--separator</c>. Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions File = new(
        GlobSafe: false,
        Short: Shorts(none: "bLhiNkr", required: "m"),
        Long: Longs(
            none: ["--brief", "--mime", "--mime-type", "--mime-encoding", "--dereference", "--no-dereference", "--keep-going", "--raw"],
            required: ["--magic-file"]),
        RefusedShort: "CpSzZ",
        RefusedLong: ["--compile", "--preserve-date", "--no-sandbox", "--uncompress", "--uncompress-noreport"]);

    /// <summary>
    /// sort: refused wherever they stand, <c>-o</c>/<c>--output</c>, <c>-T</c>/<c>--temporary-directory</c> and
    /// <c>--compress-program</c>; not listed, <c>--random-source</c>, <c>-S</c>, <c>--files0-from</c>. Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions Sort = new(
        GlobSafe: false,
        Short: Shorts(none: "bdfgiMhnrsuVcC", required: "kt"),
        Long: Longs(
            none: ["--ignore-leading-blanks", "--dictionary-order", "--ignore-case", "--general-numeric-sort", "--ignore-nonprinting",
                "--month-sort", "--human-numeric-sort", "--numeric-sort", "--reverse", "--stable", "--unique", "--version-sort"],
            required: ["--key", "--field-separator"],
            optional: ["--check"]),
        RefusedShort: "oT",
        RefusedLong: ["--output", "--temporary-directory", "--compress-program"]);

    /// <summary>uniq: at most one operand; a second is a file it writes.</summary>
    public static readonly ProgramOptions Uniq = new(
        GlobSafe: false,
        Short: Shorts(none: "cdiu", required: "fsw"),
        Long: Longs(none: ["--count", "--repeated", "--ignore-case", "--unique"], required: ["--skip-fields", "--skip-chars", "--check-chars"]),
        MostOperands: 1);

    public static readonly ProgramOptions Cut = new(
        GlobSafe: true,
        Short: Shorts(none: "s", required: "bcdf"),
        Long: Longs(none: ["--only-delimited", "--complement"], required: ["--bytes", "--characters", "--delimiter", "--fields", "--output-delimiter"]));

    /// <summary>tr reads only its standard input; its operands are sets, never files, so a glob is not allowed in them.</summary>
    public static readonly ProgramOptions Tr = new(
        GlobSafe: false,
        Short: Shorts(none: "cCdst"),
        Long: Longs(none: ["--complement", "--delete", "--squeeze-repeats", "--truncate-set1"]));

    /// <summary>
    /// GNU diff 3.12: refused wherever they stand, <c>-l</c>/<c>--paginate</c> (starts <c>pr</c>); not listed, among others,
    /// <c>-L</c>/<c>--label</c>, <c>-D</c>/<c>--ifdef</c> and <c>-X</c>/<c>--exclude-from</c>. Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions Diff = new(
        GlobSafe: false,
        Short: Shorts(none: "uqsiEbwBaNrcyp", required: "UCx"),
        Long: Longs(
            none: ["--brief", "--report-identical-files", "--ignore-case", "--ignore-tab-expansion", "--ignore-space-change",
                "--ignore-all-space", "--ignore-blank-lines", "--text", "--new-file", "--recursive", "--side-by-side", "--normal",
                "--strip-trailing-cr", "--minimal", "--show-c-function"],
            required: ["--exclude", "--to-file", "--from-file"],
            optional: ["--unified", "--context", "--color"]),
        RefusedShort: "l",
        RefusedLong: ["--paginate"]);

    /// <summary>
    /// curl 8.18.0 (feature 0046, AC-6): only what fetches and where it is kept. Exact names, as curl has read them since it stopped
    /// taking abbreviations. What a value may be is <see cref="NetworkCommand"/>'s to say; every option that sends data or a
    /// file, reads one, or changes the proxy, the address, the resolver, the checks on it or the credentials is absent. Its long form of
    /// <c>-v</c> is absent too, for the guard that keeps a provider's flags out of Core. Not glob-safe.
    /// </summary>
    public static readonly ProgramOptions Curl = new(
        GlobSafe: false,
        Short: Shorts(none: "qfsSLIiOv#N", required: "omHAwX"),
        Long: Longs(
            none: ["--disable", "--fail", "--fail-with-body", "--silent", "--show-error", "--location", "--head", "--include", "--show-headers",
                "--remote-name", "--compressed", "--progress-bar", "--no-progress-meter", "--no-buffer", "--create-dirs", "--http1.1",
                "--tlsv1.2", "--tlsv1.3", "--retry-connrefused", "--retry-all-errors"],
            required: ["--output", "--output-dir", "--max-time", "--connect-timeout", "--retry", "--retry-delay", "--retry-max-time",
                "--max-redirs", "--max-filesize", "--header", "--user-agent", "--write-out", "--url", "--request", "--proto", "--proto-redir"]));

    /// <summary>
    /// GNU Wget 1.25.0 (feature 0046, AC-6), as <see cref="Curl"/>. <c>-n</c> takes the letters that follow it (<c>-nv</c>,
    /// <c>-nc</c>); which are listed is <see cref="NetworkCommand"/>'s to say. Nothing recursive, and no list of addresses from a file.
    /// </summary>
    public static readonly ProgramOptions Wget = new(
        GlobSafe: false,
        Short: Shorts(none: "qSc", required: "ntTOPU"),
        Long: Longs(
            none: ["--no-config", "--no-netrc", "--no-hsts", "--quiet", "--no-verbose", "--no-clobber", "--server-response", "--spider",
                "--continue", "--show-progress"],
            required: ["--tries", "--timeout", "--connect-timeout", "--read-timeout", "--max-redirect", "--output-document",
                "--directory-prefix", "--user-agent", "--header", "--progress"]));
}
