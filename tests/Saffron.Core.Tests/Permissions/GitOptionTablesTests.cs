using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0054, AC-6a: the guard's tables against the installed git. An option the table says takes nothing, or a value only after <c>=</c>, must leave the
/// next word to be read as an option of its own; one it says takes a value must take it. Fails when git is missing, as the Git tests do.
/// </summary>
public sealed class GitOptionTablesTests
{
    /// <summary>An option no git has. git names it, or shows its usage, when it reads it as an option.</summary>
    private const string Unknown = "--saffron-no-such";

    private const int Usage = 129;

    /// <summary>What else each subcommand needs to get as far as its options; nothing here changes a file.</summary>
    private static readonly Dictionary<string, string[]> Operands = new(StringComparer.Ordinal)
    {
        ["add"] = ["none"],
        ["annotate"] = ["a.txt"],
        ["apply"] = ["none"],
        ["blame"] = ["a.txt"],
        ["cat-file"] = ["HEAD"],
        ["check-attr"] = ["x", "--", "a.txt"],
        ["check-ignore"] = ["a.txt"],
        ["check-ref-format"] = ["main"],
        ["checkout"] = ["none"],
        ["cherry"] = ["main"],
        ["clean"] = ["none"],
        ["diff-index"] = ["HEAD"],
        ["diff-tree"] = ["HEAD"],
        ["grep"] = ["pat"],
        ["ls-tree"] = ["HEAD"],
        ["merge-base"] = ["HEAD", "HEAD"],
        ["mv"] = ["none", "other"],
        ["name-rev"] = ["HEAD"],
        ["range-diff"] = ["HEAD", "HEAD", "HEAD"],
        ["restore"] = ["none"],
        ["rev-list"] = ["HEAD", "--", "a.txt"],
        ["rev-parse"] = ["HEAD"],
        ["rm"] = ["none"],
        ["shortlog"] = ["HEAD"],
        ["log"] = ["--", "a.txt"],
        ["show"] = ["--", "a.txt"],
        ["whatchanged"] = ["--", "a.txt"],
        ["switch"] = ["none"],
    };

    public static TheoryData<string> Subcommands => [.. GitOptions.Subcommands];

    [Theory]
    [MemberData(nameof(Subcommands))]
    public void Every_option_is_one_of_the_installed_gits_and_takes_what_its_table_says(string subcommand)
    {
        using StandInFolder folder = new();
        List<string> wrong = [];
        foreach ((string option, Arity takes) in GitOptions.Of(subcommand))
        {
            string given = takes == Arity.Attached ? option + (option == "--format" ? "=%h" : "=absolute") : option;
            bool nextIsAnOption = ReadsTheNextWord(folder, subcommand, given, out string said);
            if (takes == Arity.Required)
            {
                if (nextIsAnOption && !Ask(folder, [subcommand, option]).Said.Contains("requires a", StringComparison.Ordinal) && !said.Contains("malformed object name " + Unknown, StringComparison.Ordinal))
                {
                    wrong.Add($"{option} takes no value: {said}");
                }

                continue;
            }

            if (!nextIsAnOption)
            {
                wrong.Add($"{option} took the next word: {said}");
            }

            // Git knows the option itself, so it was the next word that it did not.
            string alone = Ask(folder, [subcommand, given, .. Operands.GetValueOrDefault(subcommand, [])]).Said;
            string first = alone.Split('\n')[0];
            if ((first.StartsWith("usage:", StringComparison.Ordinal) && !first.Contains(option, StringComparison.Ordinal)) || Refusals.Any(refusal => alone.Contains(refusal, StringComparison.Ordinal)))
            {
                wrong.Add($"{option} is not an option: {first}");
            }

            if (takes == Arity.Optional && option.StartsWith("--", StringComparison.Ordinal)
                && Ask(folder, [subcommand, option + "=1", .. Operands.GetValueOrDefault(subcommand, [])]).Said.Contains("takes no value", StringComparison.Ordinal))
            {
                wrong.Add($"{option} takes no value after =");
            }
        }

        wrong.ShouldBeEmpty(string.Join('\n', wrong));
    }

    /// <summary>What git says of an option it does not know, whichever way the subcommand reads them.</summary>
    private static readonly string[] Refusals = ["unknown option", "unknown switch", "unrecognized argument", "invalid option"];

    private static (int Code, string Said) Ask(StandInFolder folder, IReadOnlyList<string> arguments) => folder.Run("git", ["--no-pager", .. arguments]);

    /// <summary>Whether git reads the word after <paramref name="option"/> as an option of its own.</summary>
    private static bool ReadsTheNextWord(StandInFolder folder, string subcommand, string option, out string said)
    {
        if (subcommand == "rev-parse")
        {
            // It prints an option it does not know, or in some modes says nothing of it: one it does know answers here.
            said = Ask(folder, [subcommand, option, "--is-inside-work-tree"]).Said;
            return said.Split('\n').Contains("true");
        }

        (int code, string all) = Ask(folder, [subcommand, option, Unknown, .. Operands.GetValueOrDefault(subcommand, [])]);
        said = all.Split('\n')[0];
        return code == Usage || all.Contains("cannot be used together", StringComparison.Ordinal)
            || all.Split('\n').Any(line => line.Contains(Unknown[2..], StringComparison.Ordinal) && Refusals.Any(refusal => line.Contains(refusal, StringComparison.Ordinal)));
    }
}
