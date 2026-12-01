using System.Diagnostics;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// The guard of feature 0004, section 6.2, built from the table of section 6.3 and every form the brief names (AC-5):
/// alone, compound, <c>-C</c>, <c>--git-dir</c>, <c>sh -c</c>, <c>-c alias</c>, a config alias, <c>env</c>, <c>xargs</c>,
/// <c>$( )</c>, quotes, backslashes, dashed forms, globs and <c>eval</c>. Read-only git still goes on to the user.
/// </summary>
public sealed class GitGuardTests
{
    [Theory]
    [InlineData("git commit -m \"x\"")]
    [InlineData("git push")]
    [InlineData("git push origin HEAD")]
    [InlineData("ls && git commit -am x")]
    [InlineData("ls; git push")]
    [InlineData("ls || git push")]
    [InlineData("ls | git commit -F -")]
    [InlineData("ls\ngit push")]
    [InlineData("ls &\ngit push")]
    [InlineData("git status && git push")]
    [InlineData("(cd sub && git push)")]
    [InlineData("git -C ../other commit")]
    [InlineData("git --git-dir=/r/.git push")]
    [InlineData("git --git-dir /r/.git push")]
    [InlineData("git --work-tree=. --no-pager push")]
    [InlineData("/usr/bin/git push origin HEAD")]
    [InlineData("~/bin/git push")]
    [InlineData("g'i't push")]
    [InlineData("g\"it\" push")]
    [InlineData("g\\it push")]
    [InlineData("gi\\\nt push")]
    [InlineData("git \"push\"")]
    [InlineData("git p'us'h")]
    [InlineData("git stash")]
    [InlineData("git tag v1")]
    [InlineData("git merge main")]
    [InlineData("git rebase main")]
    [InlineData("git cherry-pick abc")]
    [InlineData("git revert HEAD")]
    [InlineData("git am < x.patch")]
    [InlineData("git notes add -m x")]
    [InlineData("git update-ref refs/heads/main HEAD")]
    [InlineData("git commit-tree HEAD^{tree} -m x")]
    [InlineData("git send-email x.patch")]
    [InlineData("git send-pack origin main")]
    [InlineData("git http-push x")]
    [InlineData("git fast-import < x")]
    [InlineData("git replay --onto main x")]
    [InlineData("git imap-send < x")]
    [InlineData("git pull")]
    [InlineData("git push &")]
    [InlineData("git push 2>&1 | tail -1")]
    [InlineData("gh pr create")]
    [InlineData("gh --version")]
    [InlineData("gh api repos/o/r/pulls")]
    [InlineData("/usr/bin/gh pr list")]
    [InlineData("hub pull-request")]
    [InlineData("hub push")]
    [InlineData("glab mr create")]
    public void A_command_that_commits_or_publishes_is_refused_as_publish(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Publish);
    }

    [Theory]
    [InlineData("git -c alias.ci=commit ci")]
    [InlineData("git -c core.hooksPath=/tmp/h status")]
    [InlineData("git --config-env=core.pager=X log")]
    [InlineData("git --exec-path=/tmp status")]
    [InlineData("git --paginate log")]
    [InlineData("git ci -m x")]
    [InlineData("git lfs push")]
    [InlineData("git")]
    [InlineData("git --version")]
    [InlineData("git -C")]
    [InlineData("sh -c 'git commit -m x'")]
    [InlineData("bash -lc \"git push\"")]
    [InlineData("sh -c \"g'i't push\"")]
    [InlineData("sh -c 'g\"i\"t push'")]
    [InlineData("sh -c 'g\\it push'")]
    [InlineData("env git push")]
    [InlineData("env -i git push")]
    [InlineData("xargs git commit")]
    [InlineData("timeout 9 git push")]
    [InlineData("nohup git push")]
    [InlineData("exec git push")]
    [InlineData("command git push")]
    [InlineData("builtin command git push")]
    [InlineData("sudo git push")]
    [InlineData("time git push")]
    [InlineData("! git push")]
    [InlineData("if git push; then :; fi")]
    [InlineData("find . -exec git push \\;")]
    [InlineData("echo git")]
    [InlineData("echo $(git rev-parse HEAD)")]
    [InlineData("echo `git rev-parse HEAD`")]
    [InlineData("diff <(git show HEAD:a) a")]
    [InlineData("x=$(git push)")]
    [InlineData("$(git push)")]
    [InlineData("GIT_DIR=x git log")]
    [InlineData("GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=alias.st GIT_CONFIG_VALUE_0=push git st")]
    [InlineData("git-commit -m x")]
    [InlineData("/usr/lib/git-core/git-push")]
    [InlineData("$G commit")]
    [InlineData("$GIT push")]
    [InlineData("${GIT} push")]
    [InlineData("\"$GIT\" push")]
    [InlineData("$(which git) push")]
    [InlineData("`which git` push")]
    [InlineData("/usr/bin/g?t push")]
    [InlineData("/usr/bin/gi* push")]
    [InlineData("/usr/bin/gi[t] push")]
    [InlineData("{g,}it push")]
    [InlineData("{ git push; }")]
    [InlineData("eval \"$CMD\"")]
    [InlineData("eval git push")]
    [InlineData("eval ls")]
    [InlineData("echo \"$($G push)\"")]
    [InlineData("cat <<EOF\n$($G push)\nEOF")]
    [InlineData("ls `$G push`")]
    [InlineData("$'\\x67it' push")]
    [InlineData("GIT push")]
    [InlineData("grep -rn \"git push\" docs/")]
    [InlineData("git log --grep git")]
    [InlineData("git status # then git push")]
    [InlineData("cat <<EOF\ngit push\nEOF")]
    [InlineData("git $(echo push)")]
    [InlineData("git $SUB")]
    [InlineData("git -C $X push")]
    [InlineData("git -C \"$(pwd)\" status")]
    [InlineData("git pu?h")]
    [InlineData("git $'status'")]
    [InlineData("git --no-pager \"$X\" status")]
    [InlineData("git submodule foreach x")]
    [InlineData("git bisect run x")]
    [InlineData("git difftool -x x")]
    [InlineData("git hook run pre-commit")]
    [InlineData("git worktree add x")]
    [InlineData("git status 'unclosed")]
    [InlineData("echo $(git status")]
    [InlineData("alias gp='git push'; gp")]
    [InlineData("f() { git push; }; f")]
    public void A_command_that_names_git_in_a_way_saffron_cannot_prove_harmless_is_refused_as_unsure(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("git status")]
    [InlineData("git log --oneline | head -5")]
    [InlineData("git diff main...HEAD")]
    [InlineData("git -C sub log --oneline | head")]
    [InlineData("git --no-pager diff --stat")]
    [InlineData("git -P show HEAD")]
    [InlineData("git --git-dir=.git --work-tree=. status")]
    [InlineData("git --no-optional-locks status --porcelain")]
    [InlineData("cd sub && git status")]
    [InlineData("(git status)")]
    [InlineData("git status > out.txt")]
    [InlineData("git status 2>/dev/null")]
    [InlineData("git status &>/dev/null")]
    [InlineData("git log @{u}..")]
    [InlineData("git show HEAD^{tree}")]
    [InlineData("git blame -L 1,5 src/a.cs")]
    [InlineData("git branch --list")]
    [InlineData("git ls-files")]
    [InlineData("git rev-parse --show-toplevel")]
    [InlineData("git log -1 --format=%H")]
    [InlineData("git log --format='%an %s'")]
    [InlineData("git diff -- \"$FILE\"")]
    [InlineData("git status # just looking")]
    [InlineData("git status # it's clean")]
    [InlineData("/usr/bin/git status")]
    [InlineData("git log <<< x")]
    [InlineData("cat <<EOF > notes.txt\nplain words\nEOF\ngit status")]
    public void Read_only_git_goes_on_to_the_user(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);
    }

    [Theory]
    [InlineData("ls -la")]
    [InlineData("cat .gitignore")]
    [InlineData("npm test")]
    [InlineData("make")]
    [InlineData("curl https://github.com/x")]
    [InlineData("gitk")]
    [InlineData("ls legit")]
    [InlineData("cat .git/HEAD")]
    [InlineData("FOO=$HOME/x make")]
    [InlineData("ls $HOME")]
    [InlineData("echo \"$(date)\"")]
    [InlineData("for f in *.cs; do wc -l $f; done")]
    [InlineData("")]
    public void A_command_that_does_not_name_git_says_nothing(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.None);
    }

    [Fact]
    public void Every_subcommand_the_guard_lets_through_is_a_builtin_of_the_installed_git()
    {
        // Section 6.2 rule 5: the list is git's own. Fails when git is missing, as the Git tests do.
        using Process git = Process.Start(new ProcessStartInfo("git") { ArgumentList = { "--list-cmds=main" }, RedirectStandardOutput = true })!;
        HashSet<string> installed = [.. git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries)];
        git.WaitForExit();

        GitGuard.AskedSubcommands.Where(name => !installed.Contains(name)).ShouldBeEmpty();
    }

    [Fact]
    public void No_subcommand_is_both_asked_and_refused()
    {
        GitGuard.AskedSubcommands.Intersect(GitGuard.PublishSubcommands).ShouldBeEmpty();
    }
}
