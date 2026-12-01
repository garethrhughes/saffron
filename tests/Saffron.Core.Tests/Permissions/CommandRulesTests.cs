using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// The matcher and the offer behind Always allow (feature 0003, section 4.3 as rewritten in the second review round;
/// O-2; R-030). Always allow stores the exact command only, and only for a plain command; every bypass the reviews
/// found is a case here.
/// </summary>
public sealed class CommandRulesTests
{
    private static CommandRule ExactRule(string text) => CommandRule.Exact("rule-1", "Bash", text);

    // Every bypass example from both review rounds that is plain text: the most it can get is its own exact text.
    [Theory]
    [InlineData("trap 'cmd' EXIT")]
    [InlineData("git -c alias.x='!cmd' x")]
    [InlineData("git rebase -x cmd main")]
    [InlineData("git fetch --upload-pack=cmd origin")]
    [InlineData("git grep -O cmd x")]
    [InlineData("make --eval=x")]
    [InlineData("tar --to-command=cmd -xf a.tar")]
    [InlineData("rsync -e cmd a b")]
    [InlineData("yarn")]
    [InlineData("npm")]
    [InlineData("yarn node -e 1")]
    [InlineData("npm exec x")]
    [InlineData("go run x.go")]
    [InlineData("go build -toolexec cmd")]
    [InlineData("go vet -vettool=cmd")]
    [InlineData("go test -exec cmd")]
    [InlineData("npm install --script-shell=cmd")]
    [InlineData("cargo build --config 'target.x.runner=\"cmd\"'")]
    [InlineData("dotnet build -p:PreBuildEvent=cmd")]
    [InlineData("vim.tiny -es -c '!cmd'")]
    [InlineData("vimdiff a b")]
    [InlineData("vim.basic -c x")]
    [InlineData("rvim -c x")]
    [InlineData("gvim -c x")]
    [InlineData("editor x")]
    [InlineData("sensible-editor x")]
    [InlineData("wget --use-askpass=cmd https://example.com")]
    [InlineData("run-parts dir")]
    [InlineData("sh -c 'ls'")]
    [InlineData("ls -la")]
    [InlineData("npm install --save-dev msw")]
    [InlineData("'npm' \"install\" x")]
    [InlineData("ls 'a b; c' \"d e\"")]
    [InlineData("FOO=1 ls")]
    [InlineData("./build.sh")]
    public void A_plain_command_offers_its_exact_text_and_never_a_prefix(string command)
    {
        CommandRules.Offer(command).ShouldBe(new CommandOffer(ApprovalOfferKind.Exact, null));
    }

    // Not plain: what runs can differ from run to run, so there is no Always allow at all.
    [Theory]
    [InlineData("test -v 'a[$(cmd)]'")]
    [InlineData("printf -v 'b[$(cmd)]' x")]
    [InlineData("declare -a 'c[$(cmd)]=1'")]
    [InlineData("read 'd[$(cmd)]'")]
    [InlineData("let 'a[$(cmd)]=1'")]
    [InlineData("b$x -c 'ls'")]
    [InlineData("npm install '`x`'")]
    [InlineData("npm install a'$'b")]
    [InlineData("ls && rm -rf ~")]
    [InlineData("ls || rm x")]
    [InlineData("ls; rm x")]
    [InlineData("ls | sh")]
    [InlineData("ls & rm x")]
    [InlineData("ls $(rm x)")]
    [InlineData("ls `rm x`")]
    [InlineData("ls > /etc/passwd")]
    [InlineData("ls < in")]
    [InlineData("ls 2>&1")]
    [InlineData("ls (x)")]
    [InlineData("ls {a,b}")]
    [InlineData("ls [ab]")]
    [InlineData("ls *")]
    [InlineData("ls ?")]
    [InlineData("ls ~")]
    [InlineData("ls !$")]
    [InlineData("ls # comment")]
    [InlineData("ls $HOME")]
    [InlineData("ls \\; rm x")]
    [InlineData("ls \"a\\\"b\"")]
    [InlineData("ls \"!!\"")]
    [InlineData("ls 'unclosed")]
    [InlineData("ls \"unclosed")]
    [InlineData("date +%F > today.txt")]
    [InlineData("")]
    [InlineData("   ")]
    public void A_command_with_shell_syntax_or_an_expansion_gets_no_offer(string command)
    {
        CommandRules.Offer(command).ShouldBe(new CommandOffer(ApprovalOfferKind.None, null));
    }

    [Theory]
    [InlineData("ls\nrm x")]
    [InlineData("ls\rrm x")]
    [InlineData("ls\u0000x")]
    [InlineData("ls\u001bx")]
    [InlineData("ls\u007fx")]
    [InlineData("ls\u0085x")]
    [InlineData("ls\u2028rm x")]
    [InlineData("ls \u202erm x")]
    [InlineData("ls \u2066x")]
    [InlineData("ls \u200bx")]
    [InlineData("ls '\nrm x'")]
    public void A_command_with_a_control_or_bidirectional_character_gets_no_offer(string command)
    {
        CommandRules.Offer(command).Kind.ShouldBe(ApprovalOfferKind.None);
    }

    [Fact]
    public void A_tab_separates_words_and_keeps_a_command_plain()
    {
        CommandRules.Offer("ls\t-la").Kind.ShouldBe(ApprovalOfferKind.Exact);
    }

    // An exact rule made from what a user once allowed never covers a longer or different command: every stretch of both reviews.
    [Theory]
    [InlineData("yarn", "yarn node -e 1")]
    [InlineData("npm", "npm exec x")]
    [InlineData("go", "go run x.go")]
    [InlineData("go build", "go build -toolexec cmd")]
    [InlineData("go vet", "go vet -vettool=cmd")]
    [InlineData("go test", "go test -exec cmd")]
    [InlineData("npm install", "npm install --script-shell=cmd")]
    [InlineData("cargo build", "cargo build --config 'target.x.runner=\"cmd\"'")]
    [InlineData("dotnet build", "dotnet build -p:PreBuildEvent=cmd")]
    [InlineData("git status", "git -c alias.x='!cmd' x")]
    [InlineData("git fetch", "git fetch --upload-pack=cmd origin")]
    [InlineData("vim.tiny", "vim.tiny -es -c '!cmd'")]
    [InlineData("wget https://example.com", "wget --use-askpass=cmd https://example.com")]
    [InlineData("ls", "ls -la")]
    [InlineData("ls", "ls && rm -rf ~")]
    [InlineData("ls", "ls\nrm x")]
    [InlineData("ls; touch x", "ls; touch x ")]
    [InlineData("ls; touch x", "ls;  touch x")]
    [InlineData("ls; touch x", "ls; touch y")]
    [InlineData("npm install", "NPM install")]
    [InlineData("npm install", "/usr/bin/npm install")]
    public void An_exact_rule_does_not_match_a_longer_or_different_command(string allowed, string command)
    {
        CommandRules.Matches(ExactRule(allowed), "Bash", command).ShouldBeFalse();
    }

    [Theory]
    [InlineData("npm install")]
    [InlineData("ls; touch x")]
    [InlineData("vim.tiny -es -c '!cmd'")]
    public void An_exact_rule_matches_the_identical_text(string command)
    {
        CommandRules.Matches(ExactRule(command), "Bash", command).ShouldBeTrue();
    }

    [Fact]
    public void A_rule_for_another_tool_does_not_match()
    {
        CommandRules.Matches(ExactRule("ls"), "Write", "ls").ShouldBeFalse();
    }

    /// <summary>A prefix rule can only come from a database written before the second review round; it never matches, not even its own words.</summary>
    [Theory]
    [InlineData("npm")]
    [InlineData("npm install")]
    [InlineData("npm install lodash")]
    public void A_stored_prefix_rule_never_matches(string command)
    {
        CommandRules.Matches(CommandRule.Prefix("rule-2", "Bash", ["npm", "install"]), "Bash", command).ShouldBeFalse();
        CommandRules.Matches(CommandRule.Prefix("rule-3", "Bash", ["npm"]), "Bash", command).ShouldBeFalse();
    }

    [Theory]
    [InlineData("ls\u202erm", "ls\\u{202E}rm")]
    [InlineData("a\u0000b", "a\\u{0000}b")]
    [InlineData("a\rb", "a\\u{000D}b")]
    [InlineData("a\u2028b", "a\\u{2028}b")]
    [InlineData("a\u200bb", "a\\u{200B}b")]
    [InlineData("npm install\nnpm test", "npm install\nnpm test")]
    [InlineData("a\tb", "a\tb")]
    // Round 3: invisible characters that drew as nothing, so two commands could look the same.
    [InlineData("rm\u00adx", "rm\\u{00AD}x")]
    [InlineData("a\u2060b", "a\\u{2060}b")]
    [InlineData("a\u2064b", "a\\u{2064}b")]
    [InlineData("a\u180eb", "a\\u{180E}b")]
    [InlineData("a\ufe0fb", "a\\u{FE0F}b")]
    [InlineData("a\ufe00b", "a\\u{FE00}b")]
    [InlineData("a\U000E0100b", "a\\u{E0100}b")]
    [InlineData("a\U000E01EFb", "a\\u{E01EF}b")]
    [InlineData("a\U000E0041b", "a\\u{E0041}b")]
    [InlineData("a\U000E007Fb", "a\\u{E007F}b")]
    [InlineData("a\u200db", "a\\u{200D}b")]
    [InlineData("a \u0301b", "a \\u{0301}b")]
    [InlineData("\u0301a", "\\u{0301}a")]
    [InlineData("caf\u00e9 e\u0301", "caf\u00e9 e\u0301")]
    [InlineData("ls \U0001F600", "ls \U0001F600")]
    public void The_card_shows_control_and_bidirectional_characters_as_escapes(string command, string shown)
    {
        CommandRules.ForDisplay(command).ShouldBe(shown);
    }

    /// <summary>Round 3: a lone surrogate (which a theory's data cannot carry) is drawn as its code unit.</summary>
    [Fact]
    public void The_card_shows_a_lone_surrogate_as_an_escape()
    {
        CommandRules.ForDisplay("a" + (char)0xD800 + "b").ShouldBe("a\\u{D800}b");
    }
}
