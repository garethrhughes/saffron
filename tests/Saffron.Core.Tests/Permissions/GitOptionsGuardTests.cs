using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0054, AC-6a: every word before <c>--</c> is read by the table of its own subcommand, so no word stands unread behind an option that
/// takes nothing there. Each form is refused alone and beside other commands.
/// </summary>
public sealed class GitOptionsGuardTests
{
    /// <summary>Forms whose option takes no value where it stands, so the word after it is an option of its own, and others the tables keep out.</summary>
    public static TheoryData<string> Refused { get; } =
    [
        // The word after an option that takes nothing in this subcommand.
        "git grep -n -O./x.sh pat",
        "git grep -L -O./x.sh pat",
        "git grep -n --open-files-in-pager=./x.sh pat",
        "git grep -L --open-files-in-pager=./x.sh pat",
        "git grep --line-number -O./x.sh pat",
        "git diff --abbrev --ext-diff",
        "git diff --abbrev --output=Makefile",
        "git diff --unified --output=Makefile",
        "git diff --abbrev --textconv",
        "git log --pretty --output=f",
        "git log --pretty --ext-diff -p",
        "git log --format --output=f",
        "git log --abbrev --show-signature",
        "git log -U --output=f",
        "git show --pretty --output=f",
        "git show --abbrev --ext-diff",
        "git diff-tree --abbrev --output=f HEAD",
        "git rev-list --pretty --show-signature HEAD",
        "git shortlog -n --output=f",
        "git blame -n --contents f a.txt",
        "git add -n --edit",
        "git status -n --made-up",

        // The word a needed value would take is an option, or the end of the options.
        "git log --grep --output=f",
        "git log -S --output=f",
        "git log --since --ext-diff -p",
        "git log --grep -- --output=f",
        "git log -n -- --output=f",
        "git diff --diff-filter --ext-diff",
        "git grep -e -O./x.sh pat",
        "git log --grep",

        // Clustered short options, each letter read for its own subcommand.
        "git grep -nO./x.sh pat",
        "git grep -nLO./x.sh pat",
        "git grep -inO pat",
        "git grep -coO./x.sh pat",
        "git grep -nOc pat",
        "git add -ne",

        // How many lines beside a match: a number, and nothing in its place.
        "git grep -A -O./x.sh pat",
        "git grep -B --open-files-in-pager=./x.sh pat",
        "git grep -C pat",
        "git grep -A pat pat",
        "git grep -A 1k pat",
        "git grep -A1O./x.sh pat",
        "git grep -nC-1 pat",
        "git grep -A",
        "git grep -c=3 pat",

        // Letters let in for one subcommand are not another's.
        "git log -c",
        "git log -o f",
        "git diff -A 3",
        "git diff -C 3",
        "git blame -S f a.txt",
        "git status -c",
        "git status -w",
        "git ls-files -w",
        "git ls-files -C",
        "git diff --ignore-blank-lines=1",
        "git diff --ignore-blank",
        "git diff -wO./x",
        "git add -np",
        "git checkout -qb x",
        "git switch -qc x",
        "git restore -qp a.txt",

        // Long options git takes shortened.
        "git diff --ext",
        "git diff --outp=f",
        "git log --output-directory=f",
        "git grep --open=./x.sh pat",
        "git grep --open-files=./x.sh pat",
        "git grep --textc pat",
        "git log --show-sig",
        "git log --form=%h",
        "git cat-file --textc HEAD:a.txt",
        "git cat-file --filt HEAD:a.txt",
        "git add --patc",
        "git add --inter",
        "git checkout --patc",
        "git fsck --lost",
        "git log --end-of-options --output=f",

        // An option that takes nothing, given something.
        "git log --oneline=f",
        "git diff --cached=f",

        // -m is ls-files's alone, and -o git grep's too.
        "git checkout -m main",
        "git grep -m 1 pat",
        "git switch -m main",
        "git diff -m",
        "git diff -o f",
        "git restore -m a.txt",
        "git branch -m x",

        // Another subcommand's option.
        "git status --source",
        "git diff --verify",
        "git log --exclude-standard",
        "git ls-files --name-rev",
        "git version --all",

        // A format that asks for a signature runs the program that checks it.
        "git log --format=%G?",
        "git log --format=%GS",
        "git log '--format=%h %+G?'",
        "git log '--format=%-GS'",
        "git log '--format=% GK'",
        "git log --pretty=format:%G?",
        "git log --pretty=tformat:%h%GG",
        "git log '--pretty=%<(20)%GS'",
        "git log --format=%\"G?\"",
        "git show -s --format=%GF HEAD",
        "git rev-list --format=%G? HEAD",
        "git diff-tree --pretty=%G? HEAD",
        "git shortlog --format=%G?",
        "git whatchanged --format=%G?",
        "git for-each-ref '--format=%(signature)'",
        "git for-each-ref --format '%(signature:grade)'",
        "git for-each-ref '--format=%(*signature:signer)'",
        "git for-each-ref --sort=signature",
        "git for-each-ref --sort=-signature:key",
    ];

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_word_that_no_table_of_its_subcommand_holds_is_unsure(string command)
    {
        foreach (string written in (string[])[command, "ls && " + command, command + "; git status", "git status; " + command, "(" + command + ")", command + " | head -5"])
        {
            GitGuard.Check(written).ShouldBe(GitGuardVerdict.Unsure, written);
        }
    }

    [Theory]
    [InlineData("git grep -n pat")]
    [InlineData("git grep -L pat")]
    [InlineData("git grep -nE 'a|b' src")]
    [InlineData("git grep -e pat -- src")]
    [InlineData("git grep -epat")]
    [InlineData("git grep -5 pat")]
    [InlineData("git grep -A 3 pat")]
    [InlineData("git grep -A3 -B 2 -nC10 pat src")]
    [InlineData("git grep -c pat")]
    [InlineData("git grep -o pat")]
    [InlineData("git grep -nho pat")]
    [InlineData("git ls-files -c")]
    [InlineData("git ls-files -d")]
    [InlineData("git ls-files -t")]
    [InlineData("git ls-files -cdmot")]
    [InlineData("git diff -w")]
    [InlineData("git diff -wb --ignore-space-at-eol --ignore-blank-lines HEAD")]
    [InlineData("git log -p -w --ignore-blank-lines")]
    [InlineData("git show -b --ignore-space-at-eol HEAD")]
    [InlineData("git log -n 3")]
    [InlineData("git log -n3 --oneline")]
    [InlineData("git log --since '2 weeks ago' --stat=80")]
    [InlineData("git log --since=yesterday --pretty=format:'%h %s'")]
    [InlineData("git log --pretty --abbrev -p")]
    [InlineData("git log -L 1,5:a.txt")]
    [InlineData("git log -S word -U5")]
    [InlineData("git log --format='%h %an'")]
    [InlineData("git diff --abbrev --stat")]
    [InlineData("git diff --abbrev=8 HEAD")]
    [InlineData("git diff -U3 --word-diff=plain")]
    [InlineData("git diff --diff-filter=AM --name-only main...HEAD")]
    [InlineData("git diff --diff-filter AM")]
    [InlineData("git for-each-ref --sort=-committerdate --count 5 --format '%(refname:short)'")]
    [InlineData("git ls-files -m -o --exclude-standard")]
    [InlineData("git ls-files -mo --exclude-standard")]
    [InlineData("git ls-files --others --exclude-standard")]
    [InlineData("git ls-tree -r HEAD --name-only")]
    [InlineData("git status -uall")]
    [InlineData("git status -uno --porcelain=v2")]
    [InlineData("git rev-parse --abbrev-ref HEAD")]
    [InlineData("git rev-parse --short=8 HEAD")]
    [InlineData("git shortlog -sne")]
    [InlineData("git cat-file -p HEAD:a.txt")]
    [InlineData("git clean -n")]
    [InlineData("git apply -p1 --check x.patch")]
    [InlineData("git apply --stat x.patch")]
    [InlineData("git merge-base main HEAD")]
    [InlineData("git describe --tags --abbrev=0")]
    [InlineData("git log -- -O./x.sh")]
    public void A_form_in_its_table_goes_on_to_the_user(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);
}
