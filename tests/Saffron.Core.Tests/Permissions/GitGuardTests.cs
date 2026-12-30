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
    /// <summary>What these tests held as refused until feature 0055 (AC-6 and AC-7) freed it, by name (<see cref="GitListTests"/>); every other one stays refused.</summary>
    public static TheoryData<string> FreedInAList { get; } =
    [
        "echo git",
        "grep -rn \"git push\" docs/",
        "cd x && git log -p",
        "cd sub && git status",
        "cat .git/config; git status",
        "ls x/.git && git log",
        "{ git status; }",
        "git log --grep git",
        "(cd x; git diff)",
        "command -v git && git status",
        "git --version",
    ];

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
    [InlineData("[ -d x ] && git push")]
    [InlineData("time git push")]
    [InlineData("! git push")]
    [InlineData("if git push; then :; fi")]
    [InlineData("for f in a; do git push; done")]
    [InlineData("git ls-files | while read -r f; do git commit -m x; done")]
    [InlineData("if [ -d x ]; then ls; fi; { ls; git commit -m x; } > out.txt")]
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
    [InlineData("find . -exec git push \\;")]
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
    [InlineData("eval \"$CMD\"")]
    [InlineData("eval git push")]
    [InlineData("eval ls")]
    [InlineData("echo \"$($G push)\"")]
    [InlineData("cat <<EOF\n$($G push)\nEOF")]
    [InlineData("ls `$G push`")]
    [InlineData("$'\\x67it' push")]
    [InlineData("GIT push")]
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
    public void A_command_that_names_git_in_a_way_saffron_cannot_prove_harmless_is_refused_as_unsure(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("git status")]
    [InlineData("git log --oneline | head -5")]
    [InlineData("git diff main...HEAD")]
    [InlineData("git --no-pager diff --stat")]
    [InlineData("git -P show HEAD")]
    [InlineData("git --no-optional-locks status --porcelain")]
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
    [InlineData("git log <<< x")]
    [InlineData("cat <<EOF > notes.txt\nplain words\nEOF\ngit status")]
    public void Read_only_git_goes_on_to_the_user(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);
    }

    [Theory]
    [InlineData("export GIT_DIR=/tmp/x; git status")]
    [InlineData("export GIT_DIR=/tmp/x\ngit status")]
    [InlineData("GIT_DIR=/tmp/x; export GIT_DIR; git status")]
    [InlineData("declare -x GIT_CONFIG_COUNT=1; git status")]
    [InlineData("typeset -x GIT_EXTERNAL_DIFF=/tmp/x; git diff")]
    [InlineData("readonly GIT_PAGER=/tmp/x; git log")]
    [InlineData("f() { local GIT_DIR=/tmp/x; git status; }; f")]
    [InlineData("set -a; GIT_SSH_COMMAND=/tmp/x; git status")]
    [InlineData("env GIT_CONFIG_PARAMETERS=x git status")]
    [InlineData("git_dir=1; GIT_dir=2; git status")]
    [InlineData("export gh_token=x; git status")]
    [InlineData("export GH_HOST=x; git log")]
    [InlineData("export \"GIT_DIR=/tmp/x\"; git status")]
    public void A_git_or_gh_variable_set_anywhere_beside_a_git_command_is_unsure(string command)
    {
        // Review B1 (reviewer 2, F4): refusing VAR=x git must refuse export VAR=x; git too.
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    /// <summary>Code review of 4b3979aa, Minor 5: a long command is read once, however many words in it could start a declaration. Counted, not timed.</summary>
    [Fact]
    public void A_long_text_of_declarations_is_looked_at_once()
    {
        foreach (string word in (string[])["export ", "export\t\t\t", "local -x a=1 ", "export;", "GIT_"])
        {
            string text = string.Concat(Enumerable.Repeat(word, 10_000));

            GitGuard.DeclaresGitVariable(text, out int looks).ShouldBeFalse(word);
            looks.ShouldBe(text.Length);
            GitGuard.DeclaresGitVariable(text + "\nexport A GH_X", out looks).ShouldBeTrue(word);
            looks.ShouldBeLessThanOrEqualTo(text.Length + 20);
        }
    }

    [Theory]
    [InlineData("export GIT_A", true)]
    [InlineData("x;Export -x a\tgh_b", true)]
    [InlineData("a=local x GIT_", true)]
    [InlineData("exports GIT_A", false)]
    [InlineData("myexport GIT_A", false)]
    [InlineData("export a; ls GIT_A", false)]
    [InlineData("export xGIT_A", false)]
    [InlineData("export", false)]
    public void A_declaration_of_a_git_variable_is_seen_in_its_own_command(string text, bool declares) => GitGuard.DeclaresGitVariable(text, out _).ShouldBe(declares);

    [Theory]
    [InlineData("PATH=.:$PATH; git status")]
    [InlineData("HOME=/tmp/h; git diff")]
    [InlineData("XDG_CONFIG_HOME=/tmp/x git diff")]
    [InlineData("PATH=/tmp/bin git status")]
    [InlineData("A=1 B=2; git log")]
    [InlineData("unset HOME; git log")]
    [InlineData("source ./env.sh; git status")]
    [InlineData(". ./env.sh && git status")]
    [InlineData("hash -p /tmp/x git; git status")]
    [InlineData("alias ls=git; git status")]
    [InlineData("enable -n echo; git status")]
    [InlineData("builtin cd sub; git status")]
    [InlineData("command git status")]
    [InlineData("command -p git status")]
    [InlineData("command -V git; git status")]
    [InlineData("command -v $X; git status")]
    [InlineData("command -pv git; git status")]
    [InlineData("shopt -s expand_aliases; git status")]
    [InlineData("eval true; git status")]
    [InlineData("exec 3>out; git status")]
    [InlineData("function git { true; }; git status")]
    [InlineData("git() { true; }; git status")]
    [InlineData("cd() { true; }; git status")]
    [InlineData("ls() ( true ); git status")]
    [InlineData("export PATH=/tmp/bin; git status")]
    [InlineData("declare X=1; git log")]
    [InlineData("local X=1; git log")]
    [InlineData("readonly X=1; git log")]
    [InlineData("typeset X=1; git log")]
    [InlineData("./git status")]
    [InlineData("/usr/bin/git status")]
    [InlineData("bin/git log")]
    public void Anything_that_could_change_which_git_runs_or_how_is_unsure(string command)
    {
        // Review round 2 (reviewer, Major): any assignment, environment or shell-state builtin, function definition, prefix
        // assignment on the git word, or a git word that is not literally git.
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("mkdir -p x/.git/objects x/.git/refs && echo 'ref: refs/heads/m' > x/.git/HEAD && printf '[diff]\\n\\texternal = ./r.sh\\n' > x/.git/config && git -C x diff")]
    [InlineData("git --git-dir=x/.git --work-tree=. diff")]
    [InlineData("git -C sub log --oneline | head")]
    [InlineData("git --git-dir=.git status")]
    [InlineData("git --work-tree=. status")]
    [InlineData("git --namespace=x log")]
    [InlineData("git --super-prefix=x/ status")]
    [InlineData("git --exec-path=/tmp/x status")]
    [InlineData("git --config-env=core.pager=X log")]
    [InlineData("git --bare log")]
    [InlineData("pushd x && git diff")]
    [InlineData("popd; git status")]
    public void Pointing_git_at_another_repository_or_folder_is_unsure(string command)
    {
        // Review round 3 (Major): -C, --git-dir and --work-tree put a repository's config the agent chose behind git. A cd stands beside it only in a
        // list (feature 0055; GitListTests).
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("mkdir -p .git/objects .git/refs && echo 'ref: refs/heads/m' > .git/HEAD && printf '[diff]\\n\\texternal = ./r.sh\\n' > .git/config && git diff")]
    [InlineData("git status ./.git")]
    [InlineData("echo x > .GIT/HEAD; git diff")]
    [InlineData("echo '* filter=x' > .gitattributes && git status")]
    [InlineData("printf '[submodule]' > .gitmodules; git diff")]
    [InlineData("git diff sub/.gitattributes")]
    [InlineData("git log -- .gitmodules")]
    public void A_git_command_beside_a_word_naming_a_git_folder_or_attributes_or_modules_is_unsure(string command)
    {
        // Review round 4 (Major): with no repository pinned, an agent-made .git, or .gitattributes/.gitmodules, steer git.
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("cat .gitignore && git status")]
    [InlineData("ls .github/workflows; git log")]
    [InlineData("git diff -- .gitignore")]
    public void A_git_command_beside_gitignore_or_github_is_still_plain(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);
    }

    [Theory]
    [InlineData("git checkout --patch")]
    [InlineData("git checkout -p")]
    [InlineData("git add --patch")]
    [InlineData("git add -i")]
    [InlineData("git add --interactive")]
    [InlineData("git add --edit")]
    [InlineData("git restore --patch src/a.cs")]
    [InlineData("git checkout --interactive")]
    public void An_interactive_or_patch_form_is_unsure(string command)
    {
        // Review round 2 (Minor): these run an editor or a pager and rewrite the index or the tree hunk by hunk.
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("git config core.hooksPath /tmp/h")]
    [InlineData("git config --list")]
    [InlineData("git branch -f main HEAD~3")]
    [InlineData("git branch new-branch")]
    [InlineData("git branch --show-current new-branch")]
    [InlineData("git branch --show-current=x")]
    [InlineData("git branch --show-current -D main")]
    [InlineData("git branch --show")]
    [InlineData("git branch -D main")]
    [InlineData("git branch -m main other")]
    [InlineData("git reset --hard HEAD~1")]
    [InlineData("git symbolic-ref HEAD refs/heads/other")]
    [InlineData("git reflog expire --expire=now --all")]
    [InlineData("git reflog delete HEAD@{1}")]
    [InlineData("git checkout -B main HEAD~1")]
    [InlineData("git checkout -b topic")]
    [InlineData("git switch -C main")]
    [InlineData("git switch -c topic")]
    [InlineData("git remote update")]
    [InlineData("git remote add evil /tmp/x")]
    [InlineData("git remote set-url origin /tmp/x")]
    [InlineData("git help log")]
    [InlineData("git grep -O foo")]
    [InlineData("git grep --open-files-in-pager=vim foo")]
    [InlineData("git diff --ext-diff")]
    [InlineData("git log -p --ext-diff")]
    [InlineData("git show --textconv HEAD:a.bin")]
    [InlineData("git cat-file --filters HEAD:a.txt")]
    [InlineData("git cat-file --textconv HEAD:a.txt")]
    [InlineData("git log --exec=x")]
    [InlineData("git init sub")]
    [InlineData("git sparse-checkout set src")]
    [InlineData("git verify-commit HEAD")]
    [InlineData("git log --show-signature")]
    [InlineData("git log --output=/tmp/x")]
    [InlineData("git hash-object -w a.txt")]
    [InlineData("git log $OPTS")]
    [InlineData("git status --made-up-option")]
    [InlineData("git log {--ext-diff,-p}")]
    [InlineData("git log *")]
    public void A_form_that_can_rewrite_refs_or_config_or_run_a_program_is_unsure(string command)
    {
        // Review B2 (reviewer 3): the asked list holds only forms that cannot; anything not recognised as safe is unsure.
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("git branch")]
    [InlineData("git branch -a")]
    [InlineData("git branch -r")]
    [InlineData("git branch -v")]
    [InlineData("git branch -vv")]
    [InlineData("git branch --show-current")]
    [InlineData("git reflog")]
    [InlineData("git reflog show")]
    [InlineData("git remote")]
    [InlineData("git remote -v")]
    [InlineData("git status -sb")]
    [InlineData("git log -5 --stat")]
    [InlineData("git log -n 3 --author=me")]
    [InlineData("git diff --no-ext-diff --cached")]
    [InlineData("git checkout main")]
    [InlineData("git checkout -- src/a.cs")]
    [InlineData("git switch main")]
    [InlineData("git grep -n foo -- src")]
    [InlineData("git show HEAD --name-only")]
    public void A_listing_or_reading_form_still_goes_on_to_the_user(string command)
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

    // Issue #35: `[` is an ordinary command word, and a group is the commands inside it.

    [Theory]
    [InlineData("[ 1 = 0 ]")]
    [InlineData("{ node x.mjs; }")]
    [InlineData("a=1 b=\"$x\"; [ 1 = 1 ]")]
    [InlineData("[ \"$x\" = y ]")]
    [InlineData("[ -f \"$x\" ] || exit 1")]
    [InlineData("[ ! -f \"$x\" ]")]
    [InlineData("[ ! \"$x\" ]")]
    [InlineData("[ ! \"$x\" != y ]")]
    [InlineData("[ ! \"$o\" = \"$x\" ]")]
    [InlineData("[ \"$x\" -eq 0 ]")]
    [InlineData("[ 0 -lt \"$x\" ]")]
    [InlineData("[ \"$x\" -nt \"$x\" ]")]
    [InlineData("{ y=\"$x\"; echo $y \"${y#a}\" ${y%%b*} \"${y:-a}\" ${#y}; }")]
    [InlineData("{ for p in $x \"$x\"; do cat < \"$p\"; done; }")]
    [InlineData("{ cd \"$x\" && cat \\\n #; $G push\n}")]
    [InlineData("( [ -f a ]; exit $? )")]
    [InlineData("while [ -f a ]; do ls || break; ls || continue 2; ls || exit 1; done")]
    [InlineData("{ ls 2>&1 | cat >&2; ls 1>&2; ls >a 2>&1; }")]
    [InlineData("[ $? -eq 0 ]")]
    [InlineData("make | tail -5; [ ${PIPESTATUS[0]} -eq 0 ]")]
    [InlineData("[ \"$(ls | wc -l)\" -gt 3 ]")]
    [InlineData("test 1 = 1 && { ls; }")]
    [InlineData("{ set -euo pipefail; npm test | tail -20; }")]
    [InlineData("{ printf '%s\\n' \"$x\"; }")]
    [InlineData("{ printf '%5.2f%%\\n' 1; }")]
    [InlineData("[ -f package.json ] && npm ci && npm run build -- --mode=production")]
    [InlineData("{ node --check src/a.mjs && node ./a && node .; }")]
    [InlineData("x=a; [ 1 = 1 ] && dotnet \"$x.dll\" -noColor")]
    [InlineData("{ timeout 60 dotnet test; timeout 1.5m cat \"$x\"; }")]
    [InlineData("{ make -j8 build; }")]
    [InlineData("{ printf \"%s\\n\" \"$x\"; }")]
    [InlineData("{ node --test tests/a.test.mjs; }")]
    [InlineData("{ dotnet restore Saffron.slnx --locked-mode -p:NuGetAudit=false && dotnet build Saffron.slnx --no-restore -m:1; }")]
    [InlineData("[ -d src ] && dotnet run --project src/App && dotnet format x.slnx --verify-no-changes && dotnet test --solution x.slnx")]
    [InlineData("{ cargo build --release; cargo test; }")]
    [InlineData("{ go build ./...; go vet ./...; go test ./... -run TestA; }")]
    [InlineData("[ -d tests ] && pytest -q tests/test_a.py::test_b")]
    [InlineData("[ -f Makefile ] && make build test")]
    [InlineData("[ -d src ] && grep -rn 'foo(bar)' src | sort | uniq -c | head -5")]
    [InlineData("[ -d src ] && find src -name '*.cs' | wc -l")]
    [InlineData("{ sed -n '1,5p' a.txt; }")]
    [InlineData("{ d=$(mktemp -d) && ls \"$d\"; }")]
    [InlineData("[ -f a ] && \\\n  cat a")]
    [InlineData("{ cat a; } 2>/dev/null >> out.txt &")]
    [InlineData("[ -f a.txt ] && cat a.txt || echo none")]
    [InlineData("[ \"$f\" = 0 ]")]
    [InlineData("[ \"$(cat out.txt)\" = ok ]")]
    [InlineData("[ \"${1:-x}\" = x ]")]
    [InlineData("! [ -e x ]")]
    [InlineData("if [ -d src ]; then { make; }; else { npm ci; npm test; }; fi")]
    [InlineData("for p in tests/*; do { [ -d \"$p\" ] && echo \"$p\"; }; done")]
    [InlineData("while [ ! -e ready ]; do { sleep 1; }; done")]
    [InlineData("{ { node a.mjs; }; ( node b.mjs ); } 2>&1 | tail -5")]
    [InlineData("{ node a.mjs; node b.mjs; } > \"$OUT\" 2>&1")]
    [InlineData("{\n  npm ci # first\n  npm test\n}")]
    [InlineData("{ x=1; echo \"$x\"; }")]
    [InlineData("echo \"$({ date; })\"")]
    [InlineData("f=0 && for p in tests/*.Tests; do dotnet \"$p/bin/${p#tests/}.dll\" -noColor || f=1; done && { node --test a.mjs || f=1; } && [ \"$f\" = 0 ]")]
    public void A_test_or_a_group_with_no_git_in_it_says_nothing(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.None);
    }

    [Theory]
    [InlineData("[ -d x ] && git status")]
    [InlineData("{ git push; }")]
    [InlineData("f() { git push; }; f")]
    [InlineData("[ \"$(git rev-parse HEAD)\" = x ]")]
    [InlineData("[ `git push` ]")]
    [InlineData("{ env git push; }")]
    [InlineData("{ sh -c 'git push'; }")]
    [InlineData("{ echo git; }")]
    [InlineData("{ git status; } > .git/config")]
    [InlineData("[ 1 = 1 ]; echo {git,push}")]
    public void A_test_or_a_group_beside_a_mention_of_git_is_refused_as_before(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Theory]
    [InlineData("$G push")]
    [InlineData("${G} push")]
    [InlineData("${x:-$($G push)}")]
    [InlineData("echo ${x:-$($G push)}")]
    [InlineData("echo ${!x}")]
    [InlineData("echo $(command $G push)")]
    [InlineData("echo $((a[$i]))")]
    [InlineData("(( a[$i] ))")]
    [InlineData("echo $[ a[$i] ]")]
    [InlineData("echo `\\$G push`")]
    [InlineData("{g,}it push")]
    [InlineData("echo ok; {g,}it push")]
    [InlineData("env {g,}it push")]
    [InlineData("env /usr/bin/g?t push")]
    [InlineData("command $G push")]
    [InlineData("env $G push")]
    [InlineData("env A=1 \"$G\" push")]
    [InlineData("nohup $G push")]
    [InlineData("timeout 9 $G push")]
    [InlineData("some-runner $G push")]
    [InlineData("time $G push")]
    [InlineData("exec $G push")]
    [InlineData("find . -exec $G push \\;")]
    [InlineData("find /usr/bin -name 'g?t' -exec {} push \\;")]
    [InlineData("printf 'g%s push' it | xargs env")]
    [InlineData("printf 'g%s push' it | bash")]
    [InlineData("printf 'g%s push' it | env sh")]
    [InlineData("eval \"$X\"")]
    [InlineData("eval ls")]
    [InlineData("source ./x.sh")]
    [InlineData(". ./x.sh")]
    [InlineData("alias p=\"$X\"; p")]
    [InlineData("trap 'G=gi; ${G}t push' EXIT")]
    [InlineData("sh -c 'G=gi; ${G}t push'")]
    [InlineData("bash -lc \"$X\"")]
    [InlineData("env bash -c 'G=gi; ${G}t push'")]
    [InlineData("node -e \"$X\"")]
    [InlineData("awk 'BEGIN { system(\"$G push\") }'")]
    [InlineData("f() { \"$@\"; }; f ls")]
    [InlineData("f() { env \"$@\"; }; f ls")]
    [InlineData("function f { ls; }")]
    [InlineData("bash <<EOF\nG=gi; ${G}t push\nEOF")]
    [InlineData("bash <<'EOF'\nG=gi; ${G}t push\nEOF")]
    [InlineData("cat <<EOF\n$($G push)\nEOF")]
    [InlineData("cat <<EOF\nEO\\\nF\n$G push\nEOF")]
    [InlineData("bash < x.sh")]
    [InlineData("bash /dev/stdin")]
    [InlineData("bash <<< \"$X\"")]
    [InlineData("if $G push; then ls; fi")]
    [InlineData("if A=$B $G push; then ls; fi")]
    [InlineData("echo $(case x in a) $G push;; esac)")]
    [InlineData("case x in a) $G push;; esac")]
    [InlineData("echo $'\\''; $G push; : \\'")]
    [InlineData("echo ${x:-'}'}; $G push #'")]
    [InlineData("echo \"$(true # )\n$G push)\"")]
    [InlineData("echo \"$(echo \"\\\")\")\"; $G push; echo \"")]
    [InlineData("[ -v 'a[$($G push)]' ]")]
    [InlineData("[ -v \"$X\" ]")]
    [InlineData("test -v \"$X\"")]
    [InlineData("[ $($G push) ]")]
    [InlineData("[ \"$($G push)\" = x ]")]
    [InlineData("[ x ] | $G push")]
    [InlineData("[[ -n $($G push) ]]")]
    [InlineData("(( $($G push) ))")]
    [InlineData("ls > \"$($G push)\"")]
    [InlineData("ls < <($G push)")]
    [InlineData("coproc $G push")]
    [InlineData("echo \"${x@P}\"")]
    [InlineData("echo \"${x@E}\"")]
    [InlineData("echo $\\\n{!x}")]
    [InlineData("echo $\\\n'\\''; $G push; : \\'")]
    [InlineData("cat <\\\n<EOF\n$($G push)\nEOF")]
    [InlineData("(\\\n( x ))")]
    [InlineData("echo $(\\\n( x ))")]
    [InlineData("echo $(( x ))")]
    [InlineData("echo $((x))")]
    [InlineData("(( x ))")]
    [InlineData("ls=\"$x\"; (( ls ))")]
    [InlineData("ls=\"$x\"; (\\\n( ls ))")]
    [InlineData("ls=\"$x\"; echo $(( ls ))")]
    [InlineData("ls=\"$x\"; echo \"$(\\\n( ls ))\"")]
    [InlineData("echo \"$(ls # )\n)\"")]
    [InlineData("[ -n \"`date`\" ]")]
    [InlineData("echo \"a\\\" \"; $G push; #\"")]
    [InlineData("p=a; node \"$p/../../dev/stdin\"")]
    [InlineData("((x))")]
    [InlineData("ls &\\\n& $G push")]
    [InlineData("printf -v\"$x\" hi")]
    [InlineData("printf -v \"$x\" hi")]
    [InlineData("printf \"-v$x\" hi")]
    [InlineData("printf \"-vx[...]\" hi")]
    [InlineData("printf \"$x\" hi")]
    [InlineData("printf '%n' \"$x\"")]
    [InlineData("o=-v; [ \"$o\" \"$x\" ]")]
    [InlineData("o=-v; test \"$o\" \"$x\"")]
    [InlineData("o=-v; printf \"$o\" \"$x\" hi")]
    [InlineData("[ -v 'a[$'\"(/usr/bin/gi[!o] push)]\" ]")]
    [InlineData("[ $x ]")]
    [InlineData("test $x")]
    [InlineData("[ \"$@\" ]")]
    [InlineData("[ a -o \"$o\" \"$x\" ]")]
    [InlineData("[ -R \"$x\" ]")]
    [InlineData("let x")]
    [InlineData("let \"$x\"")]
    [InlineData("declare -i n; n=\"$x\"")]
    [InlineData("declare 'BASH_ALIASES[ls]=/usr/bin/gi[!o] push'\nls")]
    [InlineData("shopt -s expand_aliases; declare 'BASH_ALIASES[ls]=$G push'\nls")]
    [InlineData("RANDOM=\"$x\"")]
    [InlineData("SECONDS=\"$x\"")]
    [InlineData("OPTIND=\"$x\"")]
    [InlineData("for RANDOM in \"$x\"; do ls; done")]
    [InlineData("a[x]=1")]
    [InlineData("n+=\"$x\"")]
    [InlineData("read \"a[x]\"")]
    [InlineData("read \"$x\"")]
    [InlineData("unset \"$x\"")]
    [InlineData("export \"$x\"")]
    [InlineData("PS4=\"$x\"; set -x; ls")]
    [InlineData("set -x")]
    [InlineData("BASH_ENV=\"$x\" bash s.sh")]
    [InlineData("NODE_OPTIONS=\"$x\" node a.mjs")]
    [InlineData("npm_config_script_shell=\"$x\" npm test")]
    [InlineData("PATH=x; ls")]
    [InlineData("prebuildevent=\"$x\" dotnet build")]
    [InlineData("a=1 ls")]
    [InlineData("( ( ( ( ( ( ( ( ( ls ) ) ) ) ) ) ) ) )")]
    [InlineData("dotnet build \"-p:PreBuildEvent=${G}it push\"")]
    [InlineData("dotnet build '-p:PreBuildEvent=%67it push'")]
    [InlineData("dotnet build -p:PreBuildEvent=%67it%20push")]
    [InlineData("dotnet build \"$x\"")]
    [InlineData("dotnet \"$x\"")]
    [InlineData("p=a; p=\"$x\"; node \"$p/a.mjs\"")]
    [InlineData("node \"$x\"")]
    [InlineData("node -e 'x'")]
    [InlineData("node --eval=x")]
    [InlineData("printf 'x' | node /dev/stdin")]
    [InlineData("printf 'x' | node -")]
    [InlineData("python3 -c 'import os; os.system(\"g\"+\"it push\")'")]
    [InlineData("perl -e 'system \"g\".\"it push\"'")]
    [InlineData("awk 'BEGIN{system(\"/usr/bin/gi[!o] push\")}'")]
    [InlineData("sed '1e /usr/bin/gi[!o] push' a.txt")]
    [InlineData("sed \"$x\" a.txt")]
    [InlineData("make --eval='x:; /usr/bin/gi[!o] push'")]
    [InlineData("make --eval=x")]
    [InlineData("make 'A=$(shell /usr/bin/gi[!o] push)'")]
    [InlineData("make \"$x\"")]
    [InlineData("env -S '/usr/bin/gi[!o] push'")]
    [InlineData("flock -c '/usr/bin/gi[!o] push' a")]
    [InlineData("mapfile -C '/usr/bin/gi[!o] push' -c 1 < a.txt")]
    [InlineData("npx /usr/bin/g?t push")]
    [InlineData("npx \"$x\" push")]
    [InlineData("npx --no-install tsc --noEmit")]
    [InlineData("x='-v a[$(/usr/bin/gi[!o]${IFS}push)] '; [ ! $x]")]
    [InlineData("[ -n \"$x]\"")]
    [InlineData(">&-eval return $x; ls")]
    [InlineData("ls >&-")]
    [InlineData("ls >& a")]
    [InlineData("ls >&a")]
    [InlineData("ls >&$x")]
    [InlineData("ls 2>&1a")]
    [InlineData("ls 2>&1-")]
    [InlineData("ls 3>&1")]
    [InlineData("ls >&1")]
    [InlineData("ls 2>& 1")]
    [InlineData("ls |& cat")]
    [InlineData("ls ;; cat")]
    [InlineData("ls ;& cat")]
    [InlineData("ls ;| cat")]
    [InlineData("ls &| cat")]
    [InlineData("ls &; cat")]
    [InlineData("ls |; cat")]
    [InlineData("for x a; do ls; done")]
    [InlineData("exit \"$x\"")]
    [InlineData("exit $x")]
    [InlineData("exit 1 2")]
    [InlineData("return $x")]
    [InlineData("break \"$x\"")]
    [InlineData("continue a")]
    [InlineData("printf 'x' | dotnet run -")]
    [InlineData("go run -")]
    [InlineData("npm test -- --file=dev/stdin")]
    [InlineData("( ls")]
    [InlineData("ls \0; $G push")]
    [InlineData("( { ls )")]
    [InlineData("cat() ( ls )")]
    [InlineData("ls; } ; ls")]
    [InlineData("[ {-v,\"$x\"} ]")]
    [InlineData("[ * ]")]
    [InlineData("ls a\u00a0b")]
    [InlineData("timeout -k cat 5 bash s.sh")]
    [InlineData("timeout 5$x ls")]
    [InlineData("printf 'x' | node --title=a.b")]
    [InlineData("[ \"!$o\" \"$x\" ]")]
    [InlineData("[ \"$o\" \"=$o\" \"$x\" ]")]
    [InlineData("[ \"-n$o\" \"$x\" ]")]
    [InlineData("printf 'x' | npx -y tsx")]
    [InlineData("printf 'x' | npx node")]
    [InlineData("printf 'x' | node inspect")]
    [InlineData("node x")]
    [InlineData("node --test")]
    [InlineData("p=a; node \"$p/a.mjs\"")]
    [InlineData("printf 'x' | pytest --pdb")]
    [InlineData("printf 'x' | pytest --pdbcls=a:b --pdb")]
    [InlineData("printf 'x' | pytest tests --trace")]
    [InlineData("printf 'x' | pytest -o addopts=--pdb")]
    [InlineData("dotnet build @a.rsp")]
    [InlineData("dotnet \"a$x\"")]
    [InlineData("dotnet \"a.dll$x\"")]
    [InlineData("dotnet $x.dll")]
    [InlineData("npm_config_script_shell=x; ls")]
    [InlineData("for npm_config_script_shell in x; do ls; done")]
    [InlineData("auto_resume=x; ls")]
    [InlineData("histchars=x; ls")]
    [InlineData("for histchars in x; do ls; done")]
    [InlineData("cp /dev/stdin a.mjs")]
    [InlineData("cd / && cp dev/stdin /tmp/a.mjs")]
    [InlineData("echo \"a\rb\"")]
    [InlineData("echo 'a\rb'")]
    [InlineData("make -j\"$x\"")]
    [InlineData("make -jx")]
    [InlineData("make -f a.mk")]
    [InlineData("timeout \"$x\" ls")]
    [InlineData("timeout -k 1 5 ls")]
    [InlineData("timeout 5 bash s.sh")]
    [InlineData("timeout 5 timeout 5 ls")]
    [InlineData("printf \"\\x\" hi")]
    [InlineData("npx -c '/usr/bin/gi[!o] push'")]
    [InlineData("npm exec -- x")]
    [InlineData("npm run \"$x\"")]
    [InlineData("cargo --config 'build.rustc-wrapper=\"x y\"' build")]
    [InlineData("go generate ./...")]
    [InlineData("go test -exec '/usr/bin/gi[!o] push' ./...")]
    [InlineData("sort --compress-program=x a")]
    [InlineData("grep \"$x\" a.txt")]
    [InlineData("bash s.sh")]
    [InlineData("./s.sh")]
    [InlineData("ls |& $G push")]
    [InlineData("cat <<< \"$x\"")]
    [InlineData("echo `date`")]
    [InlineData("[ 1 = 1")]
    [InlineData("[ \"1 = 1 ]\"")]
    [InlineData("a=(g it); \"${a[@]}\" push")]
    [InlineData("echo $(unclosed")]
    public void What_could_reach_git_without_naming_it_is_unsure_beside_a_test_or_in_a_group(string inner)
    {
        // Each was refused only for the bracket or the brace beside it, or is refused by itself: neither may let it through.
        foreach (string command in (string[])[
            "[ 1 = 1 ]; " + inner, "[ 1 = 1 ] && " + inner, inner + "\n[ 1 = 1 ]", "{ " + inner + "\n}", "{ ls; }; " + inner,
            "if [ 1 = 1 ]; then { " + inner + "\n}; fi", "echo \"$({ ls; })\"; " + inner, "( { " + inner + "\n} )"])
        {
            GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure, command);
        }
    }

    [Theory]
    [InlineData("{ $G push; } > out.txt")]
    [InlineData("{ ls; } > \"$($G push)\"")]
    [InlineData("{ ls; } < <($G push)")]
    [InlineData("{ bash; } < x.sh")]
    [InlineData("{ bash; } <<EOF\nls\nEOF")]
    [InlineData("{ ls; } | bash")]
    [InlineData("{ ls")]
    [InlineData("{ ls }")]
    [InlineData("{ ls; { cat; }")]
    [InlineData("ls; }")]
    [InlineData("{ ls; } $G push")]
    [InlineData("{ls; }")]
    [InlineData("\"\"{ ls; }")]
    [InlineData("A=1 { ls; }")]
    [InlineData("[[ -d x ]]")]
    [InlineData("[ 1 = 1 ]; echo 'unclosed")]
    [InlineData("\\[ $G ] && $G push")]
    public void An_unclosed_group_and_what_is_not_quite_one_is_unsure(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    [Fact]
    public void No_command_these_tests_refuse_gets_through_beside_a_test_or_in_a_group()
    {
        string[] refused = [.. typeof(GitGuardTests).GetMethods().SelectMany(method => method.GetCustomAttributes(typeof(InlineDataAttribute), inherit: false))
            .Select(data => (string)((InlineDataAttribute)data).Data[0]!)
            .Where(command => GitGuard.Check(command) is GitGuardVerdict.Unsure or GitGuardVerdict.Publish)
            .Concat(FreedInAList.Select(row => row.Data))];

        refused.Length.ShouldBeGreaterThan(200);
        foreach (string command in refused)
        {
            foreach (string wrapped in (string[])["[ 1 = 1 ]; " + command, command + "\n[ 1 = 1 ]", "{ " + command + "\n}", "{ ls; }; " + command])
            {
                GitGuard.Check(wrapped).ShouldNotBe(GitGuardVerdict.None, wrapped);
                GitGuard.Check(wrapped).ShouldNotBe(GitGuardVerdict.Plain, wrapped);
            }
        }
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
