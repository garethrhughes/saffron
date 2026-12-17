namespace Saffron.Core.Permissions;

/// <summary>
/// A reading program whose every option is allowed but those it refuses (feature 0031, the table's "any option but those
/// refused"), read as GNU getopt reads them: options anywhere before <c>--</c>, short options clustered, a short option that
/// takes an argument ending its cluster, and a long option accepted by any unambiguous abbreviation, so a refused long option
/// is refused by every prefix of its name too.
/// </summary>
/// <param name="GlobSafe">A glob may stand in an operand (D-3): no option of the program writes a file or runs one.</param>
/// <param name="WithArgument">The short options that take an argument, attached or the next word.</param>
/// <param name="RefusedShort">The short options that make the part not covered.</param>
/// <param name="RefusedLong">The long options (with their dashes) that make the part not covered, by any prefix.</param>
/// <param name="LongWithArgument">The long options that take the next word as their argument when not given with <c>=</c>.</param>
/// <param name="MostOperands">The most operands: <c>uniq</c>'s second would be a file it writes.</param>
/// <param name="RefusesPlusOperand">An operand starting <c>+</c> is refused: <c>tail</c>'s obsolete <c>+N[bcl][f]</c> form, which can follow.</param>
internal sealed record ProgramOptions(
    bool GlobSafe, string WithArgument = "", string RefusedShort = "", IReadOnlyList<string>? RefusedLong = null,
    IReadOnlyList<string>? LongWithArgument = null, int MostOperands = int.MaxValue, bool RefusesPlusOperand = false)
{
    /// <summary>Whether the arguments are covered.</summary>
    /// <param name="patternOptions">grep's: the short options whose argument is a pattern, where a glob is never allowed.</param>
    /// <param name="patternLongOptions">grep's: the long options whose argument is a pattern.</param>
    public bool Accepts(IReadOnlyList<ShellWord> arguments, string patternOptions = "", IReadOnlyList<string>? patternLongOptions = null)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        if (!GlobSafe && arguments.Any(argument => argument.HasGlob))
        {
            return false;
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
                if ((RefusedLong ?? []).Any(refused => refused.StartsWith(name, StringComparison.Ordinal)))
                {
                    return false;
                }

                bool pattern = (patternLongOptions ?? []).Contains(name);
                patternGiven |= pattern;
                if (pattern && argument.HasGlob)
                {
                    return false;
                }

                if (equals < 0 && (LongWithArgument ?? []).Contains(name) && ++index < arguments.Count && pattern && arguments[index].HasGlob)
                {
                    return false;
                }

                continue;
            }

            if (options && word.Length > 1 && word[0] == '-')
            {
                for (int at = 1; at < word.Length; at++)
                {
                    char option = word[at];
                    if (RefusedShort.Contains(option, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (!WithArgument.Contains(option, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    bool pattern = patternOptions.Contains(option, StringComparison.Ordinal);
                    patternGiven |= pattern;
                    if (at + 1 < word.Length)
                    {
                        // The rest of the word is the argument.
                        if (pattern && argument.HasGlob)
                        {
                            return false;
                        }
                    }
                    else if (++index < arguments.Count && pattern && arguments[index].HasGlob)
                    {
                        return false;
                    }

                    break;
                }

                continue;
            }

            operands.Add(argument);
            if (operands.Count > MostOperands || (RefusesPlusOperand && word.StartsWith('+')))
            {
                return false;
            }
        }

        // grep: with no pattern option, its first operand is the pattern.
        return patternOptions.Length == 0 || patternGiven || operands.Count == 0 || !operands[0].HasGlob;
    }
}

/// <summary>The option rules of the reading programs (feature 0031), each checked against its manual and <c>--help</c>.</summary>
internal static class Options
{
    /// <summary>
    /// GNU grep 3.12: nothing writes or runs. ugrep's options that run a program, read a config or write one are refused.
    /// Round 2 (reviewer Major 1): not glob-safe, since on a system whose grep is ugrep a glob can expand to a file named as
    /// one of those options; <c>--color</c> and <c>--colour</c> take their argument only after <c>=</c>, so they never take
    /// the next word.
    /// </summary>
    public static readonly ProgramOptions Grep = new(
        GlobSafe: false, WithArgument: "efmdDABC",
        RefusedLong: ["--filter", "--filter-magic-label", "--pager", "--view", "--config", "--save-config", "--format-open"],
        LongWithArgument: ["--regexp", "--file", "--max-count", "--directories", "--devices", "--after-context", "--before-context", "--context",
            "--include", "--exclude", "--exclude-from", "--exclude-dir", "--label", "--group-separator", "--binary-files"]);

    /// <summary>ripgrep: no preprocessor, no decompressor, no program for the host name; not glob-safe.</summary>
    public static readonly ProgramOptions Rg = new(
        GlobSafe: false, WithArgument: "efEmjgdtTABCMr", RefusedShort: "z", RefusedLong: ["--pre", "--pre-glob", "--search-zip", "--hostname-bin"]);

    public static readonly ProgramOptions Cat = new(GlobSafe: true);

    public static readonly ProgramOptions Head = new(GlobSafe: true, WithArgument: "cn");

    /// <summary>
    /// tail: never follows (<c>-f</c>, <c>-F</c>, <c>--follow</c>, and the obsolete <c>+Nf</c> operand). As built: not
    /// glob-safe, since a glob can expand to a file named <c>-f</c>. Round 2 (reviewer Minor 1): <c>+</c> is refused only as
    /// an operand, so <c>-n +5</c> is covered.
    /// </summary>
    public static readonly ProgramOptions Tail = new(GlobSafe: false, WithArgument: "cns", RefusedShort: "fF", RefusedLong: ["--follow"], RefusesPlusOperand: true);

    public static readonly ProgramOptions Wc = new(GlobSafe: true);

    public static readonly ProgramOptions Ls = new(GlobSafe: true, WithArgument: "ITw");

    public static readonly ProgramOptions Stat = new(GlobSafe: true, WithArgument: "c");

    public static readonly ProgramOptions Pwd = new(GlobSafe: false);

    public static readonly ProgramOptions True = new(GlobSafe: false);

    /// <summary>
    /// file 5.46: not <c>-C</c>/<c>--compile</c> (writes a magic file). As built: nor <c>-p</c>/<c>--preserve-date</c> (sets a
    /// file's times) or <c>-S</c>/<c>--no-sandbox</c> (turns off its own system-call filter). Round 2 (infosec L-2): nor
    /// <c>-z</c>/<c>--uncompress</c> or <c>-Z</c>/<c>--uncompress-noreport</c>, which can start an external decompressor.
    /// </summary>
    public static readonly ProgramOptions File = new(
        GlobSafe: false, WithArgument: "mefFP", RefusedShort: "CpSzZ",
        RefusedLong: ["--compile", "--preserve-date", "--no-sandbox", "--uncompress", "--uncompress-noreport"]);

    /// <summary>sort: no output file (<c>-o</c>), no temporary folder (<c>-T</c>), no compressor program.</summary>
    public static readonly ProgramOptions Sort = new(
        GlobSafe: false, WithArgument: "ktoTS", RefusedShort: "oT", RefusedLong: ["--output", "--temporary-directory", "--compress-program"]);

    /// <summary>uniq: at most one operand; a second is a file it writes.</summary>
    public static readonly ProgramOptions Uniq = new(
        GlobSafe: false, WithArgument: "fsw", LongWithArgument: ["--skip-fields", "--skip-chars", "--check-chars"], MostOperands: 1);

    public static readonly ProgramOptions Cut = new(GlobSafe: true, WithArgument: "bcdfO", LongWithArgument: ["--bytes", "--characters", "--delimiter", "--fields", "--output-delimiter"]);

    /// <summary>tr reads only its standard input; its operands are sets, never files, so a glob is not allowed in them.</summary>
    public static readonly ProgramOptions Tr = new(GlobSafe: false);

    /// <summary>
    /// GNU diff 3.12. Round 2 (infosec L-1): not <c>-l</c>/<c>--paginate</c>, which starts <c>pr</c>; and not glob-safe, so a
    /// glob cannot expand to a file named as that option.
    /// </summary>
    public static readonly ProgramOptions Diff = new(GlobSafe: false, WithArgument: "CUWxXIFDS", RefusedShort: "l", RefusedLong: ["--paginate"]);
}
