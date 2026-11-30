using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// The matcher and the offer behind Always allow (feature 0003, section 4.3; O-2 a; R-030). Saffron's rule is the only
/// thing between an agent and an unasked command, so every way of stretching a prefix must fail to match.
/// </summary>
public sealed class CommandRulesTests
{
    private static readonly CommandRule NpmInstall = CommandRule.Prefix("rule-1", "Bash", ["npm", "install"]);
    private static readonly CommandRule Ls = CommandRule.Prefix("rule-2", "Bash", ["ls"]);

    [Theory]
    [InlineData("npm install")]
    [InlineData("npm install --save-dev msw")]
    [InlineData("npm  install\tlodash")]
    [InlineData("'npm' \"install\" x")]
    [InlineData("  npm install")]
    public void A_prefix_rule_matches_a_plain_command_that_starts_with_its_words(string command)
    {
        CommandRules.Matches(NpmInstall, "Bash", command).ShouldBeTrue();
    }

    [Theory]
    [InlineData("npm")]
    [InlineData("npm test")]
    [InlineData("npm installer")]
    [InlineData("/usr/bin/npm install")]
    [InlineData("./npm install")]
    [InlineData("NPM install")]
    public void A_prefix_rule_does_not_match_other_words_or_a_path(string command)
    {
        CommandRules.Matches(NpmInstall, "Bash", command).ShouldBeFalse();
    }

    // Every operator of section 4.3 rule 2, appended to a command the rule would otherwise match.
    [Theory]
    [InlineData("ls && rm -rf ~")]
    [InlineData("ls || rm x")]
    [InlineData("ls; rm x")]
    [InlineData("ls ;rm x")]
    [InlineData("ls | sh")]
    [InlineData("ls & rm x")]
    [InlineData("ls $(rm x)")]
    [InlineData("ls `rm x`")]
    [InlineData("ls > /etc/passwd")]
    [InlineData("ls >> out")]
    [InlineData("ls < in")]
    [InlineData("ls 2>&1")]
    [InlineData("ls <(rm x)")]
    [InlineData("ls (x)")]
    [InlineData("ls {a,b}")]
    [InlineData("ls [ab]")]
    [InlineData("ls *")]
    [InlineData("ls ?")]
    [InlineData("ls ~")]
    [InlineData("ls ~/.ssh")]
    [InlineData("ls !$")]
    [InlineData("ls # comment")]
    [InlineData("ls $HOME")]
    [InlineData("ls ${HOME}")]
    [InlineData("ls \\; rm x")]
    [InlineData("ls \"$(rm x)\"")]
    [InlineData("ls \"`rm x`\"")]
    [InlineData("ls \"a\\\"b\"")]
    [InlineData("ls \"!!\"")]
    [InlineData("ls 'unclosed")]
    [InlineData("ls \"unclosed")]
    public void A_prefix_rule_never_matches_a_command_with_shell_syntax(string command)
    {
        CommandRules.Matches(Ls, "Bash", command).ShouldBeFalse();
    }

    [Theory]
    [InlineData("ls\nrm x")]
    [InlineData("ls\rrm x")]
    [InlineData("ls\u0000x")]
    [InlineData("ls\u001bx")]
    [InlineData("ls\u007fx")]
    [InlineData("ls\u0085x")]
    [InlineData("ls\u2028rm x")]
    [InlineData("ls\u2029rm x")]
    [InlineData("ls \u202erm x")]
    [InlineData("ls \u2066x")]
    [InlineData("ls \u200fx")]
    [InlineData("ls \u200bx")]
    [InlineData("ls '\nrm x'")]
    public void A_prefix_rule_never_matches_a_command_with_a_control_or_bidirectional_character(string command)
    {
        CommandRules.Matches(Ls, "Bash", command).ShouldBeFalse();
    }

    [Theory]
    [InlineData("FOO=1 ls")]
    [InlineData("LD_PRELOAD=/tmp/x.so ls")]
    public void An_assignment_before_the_command_never_matches(string command)
    {
        CommandRules.Matches(Ls, "Bash", command).ShouldBeFalse();
    }

    [Fact]
    public void Quoted_literal_text_matches_after_quote_removal()
    {
        CommandRules.Matches(Ls, "Bash", "ls 'a b; c' \"d e\"").ShouldBeTrue();
    }

    [Fact]
    public void A_rule_for_another_tool_does_not_match()
    {
        CommandRules.Matches(Ls, "Write", "ls").ShouldBeFalse();
    }

    [Fact]
    public void An_exact_rule_matches_only_the_identical_text()
    {
        CommandRule exact = CommandRule.Exact("rule-3", "Bash", "ls; touch x");

        CommandRules.Matches(exact, "Bash", "ls; touch x").ShouldBeTrue();
        CommandRules.Matches(exact, "Bash", "ls; touch x ").ShouldBeFalse();
        CommandRules.Matches(exact, "Bash", "ls;  touch x").ShouldBeFalse();
        CommandRules.Matches(exact, "Bash", "ls; touch y").ShouldBeFalse();
    }

    [Theory]
    [InlineData("npm install --save-dev msw", "npm install")]
    [InlineData("cargo build --release", "cargo build")]
    [InlineData("dotnet test", "dotnet test")]
    public void A_plain_command_with_a_known_subcommand_offers_its_first_two_words(string command, string words)
    {
        CommandOffer offer = CommandRules.Offer(command);

        offer.Kind.ShouldBe(ApprovalOfferKind.Prefix);
        string.Join(' ', offer.Words!).ShouldBe(words);
    }

    [Theory]
    [InlineData("ls", "ls")]
    [InlineData("'ls'", "ls")]
    [InlineData("whoami", "whoami")]
    [InlineData("date", "date")]
    public void A_plain_one_word_command_offers_that_word(string command, string words)
    {
        CommandOffer offer = CommandRules.Offer(command);

        offer.Kind.ShouldBe(ApprovalOfferKind.Prefix);
        string.Join(' ', offer.Words!).ShouldBe(words);
    }

    [Theory]
    [InlineData("ls; touch x")]
    [InlineData("npm install && npm test")]
    [InlineData("date +%F > today.txt")]
    [InlineData("ls *.txt")]
    [InlineData("ls 'unclosed")]
    [InlineData("ls;rm x")]
    [InlineData("npm install 'a$b'")]
    [InlineData("npm install '`x`'")]
    // Review fixes A3: a one-word prefix only for a one-word command; two words only for a known subcommand.
    [InlineData("ls -la")]
    [InlineData("cat README.md")]
    [InlineData("make 2")]
    [InlineData("cargo build-std x")]
    [InlineData("npm exec x")]
    [InlineData("go generate")]
    // Review fixes A2: bash builtins and reserved words that evaluate quoted text (verified on bash 5.3.9).
    [InlineData("test -v 'a[$(cmd)]'")]
    [InlineData("printf -v 'b[$(cmd)]' x")]
    [InlineData("declare -a 'c[$(cmd)]=1'")]
    [InlineData("read 'd[$(cmd)]'")]
    [InlineData("trap 'cmd' EXIT")]
    [InlineData("let 'a[$(cmd)]=1'")]
    [InlineData("echo Hello")]
    [InlineData("cd x")]
    [InlineData("alias x=y")]
    // Review fixes A3: programs whose arguments can name a command to run.
    [InlineData("git status")]
    [InlineData("git -c alias.x='!cmd' x")]
    [InlineData("git rebase -x cmd main")]
    [InlineData("git fetch --upload-pack=cmd origin")]
    [InlineData("git grep -O cmd x")]
    [InlineData("make --eval=x")]
    [InlineData("tar --to-command=cmd -xf a.tar")]
    [InlineData("rsync -e cmd a b")]
    [InlineData("sort --compress-program=cmd x")]
    [InlineData("man -P cmd ls")]
    public void A_command_that_may_not_have_a_prefix_rule_offers_the_exact_text(string command)
    {
        CommandOffer offer = CommandRules.Offer(command);

        offer.Kind.ShouldBe(ApprovalOfferKind.Exact);
        offer.Words.ShouldBeNull();
    }

    [Theory]
    [InlineData("sh -c 'ls'")]
    [InlineData("bash script.sh")]
    [InlineData("env ls")]
    [InlineData("sudo ls")]
    [InlineData("xargs rm")]
    [InlineData("find . -delete")]
    [InlineData("python3 x.py")]
    [InlineData("node -e 1")]
    [InlineData("npx something")]
    [InlineData("timeout 5 ls")]
    [InlineData("nice ls")]
    [InlineData("eval ls")]
    [InlineData(". ./x")]
    [InlineData("'sh' -c x")]
    [InlineData("coproc ls")]
    [InlineData("sh -c 'ls' && x")]
    // Review fixes A2: interpreter, shell and launcher families by normalised name.
    [InlineData("python3.12 x.py")]
    [InlineData("pypy3 x.py")]
    [InlineData("nodejs x.js")]
    [InlineData("ts-node x.ts")]
    [InlineData("tsx x.ts")]
    [InlineData("mawk 1")]
    [InlineData("nawk 1")]
    [InlineData("R -e 1")]
    [InlineData("julia -e 1")]
    [InlineData("tclsh x")]
    [InlineData("expect x")]
    [InlineData("gdb -batch -ex x")]
    [InlineData("vim -c x")]
    [InlineData("nvim -c x")]
    [InlineData("ex -c x")]
    [InlineData("emacs --eval x")]
    [InlineData("parallel x ::: a")]
    [InlineData("prlimit ls")]
    [InlineData("setpriv ls")]
    [InlineData("runuser ls")]
    [InlineData("sg grp ls")]
    [InlineData("fakeroot ls")]
    [InlineData("torsocks ls")]
    [InlineData("proxychains4 ls")]
    [InlineData("mksh -c x")]
    [InlineData("zsh-5.9 -c x")]
    [InlineData("perl5.36 -e 1")]
    [InlineData("lua5.4 -e 1")]
    // Review fixes A4: syntax cuts the first word short, so the program is not known.
    [InlineData("b$x -c 'ls'")]
    [InlineData("l\"$x\" y")]
    [InlineData("ls$(x)")]
    [InlineData("l`x`s")]
    [InlineData("l\\s x")]
    [InlineData("'sh")]
    public void A_shell_wrapper_or_interpreter_gets_no_offer(string command)
    {
        CommandRules.Offer(command).Kind.ShouldBe(ApprovalOfferKind.None);
    }

    [Theory]
    [InlineData("/usr/bin/ls")]
    [InlineData("./build.sh")]
    [InlineData("bin/run x")]
    [InlineData("FOO=1 ls")]
    [InlineData("FOO=1 ls; x")]
    [InlineData("ls\nrm x")]
    [InlineData("ls \u202ex")]
    [InlineData("$(rm x)")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_path_an_assignment_a_control_character_or_no_program_gets_no_offer(string command)
    {
        CommandRules.Offer(command).Kind.ShouldBe(ApprovalOfferKind.None);
    }

    /// <summary>Review fixes A1: a dollar sign or a backtick anywhere, single quotes included, makes a command not plain.</summary>
    [Theory]
    [InlineData("npm install 'a$(cmd)'")]
    [InlineData("npm install '`cmd`'")]
    [InlineData("npm install a'$'b")]
    public void A_prefix_rule_never_matches_a_command_holding_a_dollar_or_a_backtick(string command)
    {
        CommandRules.Matches(NpmInstall, "Bash", command).ShouldBeFalse();
    }

    /// <summary>Review fixes A2 and A3: a stored prefix rule for these first words is checked again and never matches.</summary>
    [Theory]
    [InlineData("test", "test -v 'a[x]'")]
    [InlineData("printf", "printf x")]
    [InlineData("declare", "declare x")]
    [InlineData("read", "read x")]
    [InlineData("trap", "trap x EXIT")]
    [InlineData("let", "let x=1")]
    [InlineData("echo", "echo x")]
    [InlineData("git", "git -c alias.x=y x")]
    [InlineData("tar", "tar --to-command=cmd -xf a")]
    [InlineData("rsync", "rsync -e cmd a b")]
    [InlineData("make", "make --eval=x")]
    [InlineData("python3.12", "python3.12 x")]
    [InlineData("nodejs", "nodejs x")]
    public void A_prefix_rule_for_a_builtin_an_interpreter_or_a_command_naming_program_never_matches(string first, string command)
    {
        CommandRules.Matches(CommandRule.Prefix("rule-5", "Bash", [first]), "Bash", command).ShouldBeFalse();
    }

    [Fact]
    public void A_two_word_prefix_rule_whose_second_word_is_not_a_known_subcommand_never_matches()
    {
        CommandRules.Matches(CommandRule.Prefix("rule-6", "Bash", ["npm", "exec"]), "Bash", "npm exec x").ShouldBeFalse();
    }

    /// <summary>Review fixes A2: the constant is bash 5.3's whole list of builtins and reserved words.</summary>
    [Fact]
    public void The_builtin_list_is_what_bash_itself_lists()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists("/bin/bash"))
        {
            Assert.Skip("bash is not installed here.");
        }

        using System.Diagnostics.Process bash = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/bin/bash", ["-c", "compgen -b -k"]) { RedirectStandardOutput = true })!;
        string listed = bash.StandardOutput.ReadToEnd();
        bash.WaitForExit();

        listed.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal).SetEquals(CommandRules.BashBuiltinsAndReservedWords).ShouldBeTrue();
    }

    [Fact]
    public void A_prefix_rule_for_a_wrapper_still_never_matches()
    {
        // A rule can only be made from an offer, but a stored one is checked again at matching (adding a name only narrows).
        CommandRule wrapper = CommandRule.Prefix("rule-4", "Bash", ["sh"]);

        CommandRules.Matches(wrapper, "Bash", "sh -c ls").ShouldBeFalse();
    }

    [Theory]
    [InlineData("ls\u202erm", "ls\\u{202E}rm")]
    [InlineData("a\u0000b", "a\\u{0000}b")]
    [InlineData("a\rb", "a\\u{000D}b")]
    [InlineData("a\u2028b", "a\\u{2028}b")]
    [InlineData("a\u200bb", "a\\u{200B}b")]
    [InlineData("npm install\nnpm test", "npm install\nnpm test")]
    [InlineData("a\tb", "a\tb")]
    public void The_card_shows_control_and_bidirectional_characters_as_escapes(string command, string shown)
    {
        CommandRules.ForDisplay(command).ShouldBe(shown);
    }
}
