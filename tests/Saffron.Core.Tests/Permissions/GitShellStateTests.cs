using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0055 (infosec, M-1): what changes the shell for a git after it is seen behind a reserved word too, and by whichever command or expansion it is done.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class GitShellStateTests : IDisposable
{
    private readonly StandInFolder _folder = new();

    /// <summary>What changes the folder, a variable or the shell itself, to stand where a reserved word lets a command stand.</summary>
    private static readonly string[] Changes =
    [
        "unset GIT_CONFIG_GLOBAL", "unset HOME", "cd x", "PATH=./bin", "GIT_DIR=x/repo", "A=1 ls", "PATH+=:x", "pushd x", "popd", "export A=1", "declare A=1", "source f", ". f", "eval ls",
        "command cd x", "builtin cd x", "exec ls", "alias ls=cat", "hash -p x ls", "shopt -s extglob", "read HOME", "read -r PATH", "mapfile A", "readarray A", "getopts a PATH", "let PATH=1",
        "set -a", "set -- a", "trap 'cd x' DEBUG", "printf -v HOME x", "printf -vHOME x", "for HOME in x; do ls", "select HOME in x; do ls", "case x in x) cd x", "coproc ls",
        "{cd,x}", "$(echo cd) x", "$X x", "c? x", "'unset' HOME", "un\\set HOME", ">f unset HOME", "test -v 'a[PATH=1]'", "[ -v 'a[PATH=1]' ]", "[[ 'PATH=1' -eq 1 ]]", "wait -n -p HOME", "wait {-p,HOME}", "printf {-v,HOME} x", "jobs -x cd x", "fc -s", "history -s x",
        "compgen -V HOME", "{ cd x; }", "(cd x)", "function f { ls; }",
    ];

    public static TheoryData<string> Behind { get; } =
        [.. Changes.SelectMany(change => (string[])
        [
            "! " + change, "if " + change + "; then ls; fi", "if true; then " + change + "; fi", "if false; then ls; else " + change + "; fi", "if false; then ls; elif " + change + "; then ls; fi",
            "while " + change + "; do break; done", "until " + change + "; do break; done", "while true; do " + change + "; break; done", "time " + change, "time -p " + change, "time -- " + change,
            "! time " + change, "! ! " + change, "if ! " + change + "; then ls; fi", "if true; then\n" + change + "\nfi", "if true\nthen " + change + "\nfi", "true && ! " + change,
            "if true; then true && " + change + "; fi",
        ])];

    /// <summary>The same with no reserved word, and what an expansion or a redirect changes.</summary>
    public static TheoryData<string> Alone { get; } =
    [
        "read GIT_DIR < f", "read HOME < f", "ls | read HOME", "printf -v GIT_DIR x/repo", "printf -v HOME x", "printf '-v' HOME x", "mapfile HOME < f", "readarray -t HOME < f", "getopts a HOME", "let HOME=1",
        "for GIT_DIR in x/repo; do :; done", "for HOME in x; do ls; done", "select HOME in x; do break; done", "case x in x) ls;; esac", "coproc ls", "trap 'cd x' DEBUG", "trap ls EXIT",
        "set -a", "set", "set -- a", "set +a", "set +o posix", "set -e +a", "set -o posix", "set -eo posix", "set -o", "set -o pipefail a", "set -euo", "set -e a", "set -k", "set -ea", "set -e$X", "set -o pipefail -a",
        "wait -p HOME", "compgen -V HOME", "test -v 'a[PATH=1]'", "echo $((PATH=1))", "echo $(( ((1)), PATH=1 ))", "((x,PATH=1))", "echo $[PATH=1]", "echo ${XDG_CONFIG_HOME:=x}", "echo ${A=x}", "echo ${a[PATH=1]}",
        "echo \"${A:=x}\"", "echo ${ cd x; }", "echo \"${ unset HOME; }\"", "echo ${|cd x; }", "ls {PATH}>f", "ls {HOME}< f", "echo $\\\n((PATH=1))",

        // Infosec's re-check: a builtin that is given what a file or a variable holds, a test and arithmetic.
        "printf 'x%n' PATH", "printf '%n' $(cat f)", "printf '%s%n' a $A", "printf $A", "printf", "printf -- '%n' PATH", "printf '%s' \"$A\" && ./x", "wait $(cat f)", "wait $A", "jobs $(cat f)", "jobs $A",
        "exit $A", "shift $A", "umask $A", "ulimit $A", "kill $A", "type $A", "times $A", "help $A", "dirs {-c,}", "if [ $(cat f) ]; then ls; fi", "if [[ -f x || 1 -eq PATH=1 ]]; then ls; fi",
        "if [[ $(cat f) -eq 1 ]]; then ls; fi", "echo $(($(cat f)))", "echo $((1 + 2))", "echo $[1 + 2]", "[[ -f x ]]", "! [ -f x ]; ./x", "! test -f x; ./x", "test -f x && ./x", "[ -f x ] && ls", "if [ -f x ]; then ./x; fi", "((1))", "(\\\n(1))",
        "echo $(\\\n(1))", "echo \"$\\\n((HOME=1))\"", "echo ${x:1}", "echo ${x@P}", "echo ${!x}", "echo ${x[1]}", "echo ${x/a/b}", "cat <<E\n$((HOME=1))\nE", "cat <<E\n${HOME:=x}\nE",

        // In (b), with a loop beside git.
        "for f in a; do [ $f ]; done", "for f in a; do [ \"$f\" \"$g\" ]; done", "for f in a; do [[ $f -eq 1 ]]; done", "for f in a; do echo $((f)); done", "for f in a; do echo ${x:f}; done",
        "for f in a; do echo ${f@P}; done", "for f in a; do wait $f; done", "for f in a; do cd \"$f\"; done", "for f in a; do $f x; done", "for f in a; do git log \"$f\"; done", "for f in a; do ./x; done",
        "for f in a; do timeout 5 $f; done", "for f in a; do printf \"$f\"; done", "for f in a; do printf '%n' x; done", "for f in a; do x=1; done", "for f in a; do x=1 ls; done", "for f in a; do { ls; }; done",
        "for f in a; do time ls; done", "for f in a; do sh -c \"$f\"; done", "for f; do ls; done", "for f in a; do export f; done", "for f in a; do case $f in a) ls;; esac; done",
        "ls | while read -r f; do [ $f ]; done", "ls | while read -r f; do wait $f; done", "ls | while read -r f; do cd \"$f\"; done", "ls | while read -r f; do git diff \"$f\"; done", "ls | while read -r f; do $f; done",
        "ls | while read -r f; do echo $((f)); done", "ls | while read -r f; do ./x \"$f\"; done", "for PATH in a; do ls; done", "for IFS in a; do ls; done", "for http_proxy in a; do ls; done",
        "for npm_config_x in a; do ls; done", "for histchars in a; do ls; done", "for auto_resume in a; do ls; done", "for 'f' in a; do ls; done", "for _f in a; do ls; done", "for fA in a; do ls; done",
        "ls | while read -r PATH; do ls; done", "ls | while read -r IFS; do ls; done", "ls | while read -r a http_proxy; do ls; done", "ls | while read -r npm_config_x; do ls; done",
        "ls | while read -r histchars; do ls; done", "ls | while read -r 'a[1]'; do ls; done", "ls | while read -r a[1]; do ls; done", "ls | while read -r $f; do ls; done", "ls | while read -r; do ls; done",
        "ls | while read f; do ls; done", "ls | while read -r -a f; do ls; done", "ls | while read -r -d x f; do ls; done", "ls | while read -r -d '' ; do ls; done", "ls | while read -r -u 3 f; do ls; done",
        "ls | while IFS=x read -r f; do ls; done", "ls | while IFS= HOME=x read -r f; do ls; done", "ls | while x= read -r f; do ls; done", "IFS=", "IFS= ls", "IFS= read", "IFS= PATH=x read -r f",

        // What makes the end of a quote, a substitution or a text uncertain.
        "echo \"a$\"; cd x; echo \"b\"", "echo \"$'\"; cd x; echo \"'\"", "echo $'\\''; cd x; echo $'\\''", "ls $(echo \"\\\"\") ; cd x; echo \")\" \"\"", "ls $(echo a # '\n); cd x; echo ' )'",
        "ls $(cat <<E\n'\nE\n); cd x; echo ' )'", "ls $(echo \"$(echo \")\")\")", "ls $(case a in a) echo x;; esac)", "cat <<E\na\\\nE\ncat <<'X'\nE\ncd x\nX", "cat <<E\n\\\" '$((HOME=1))'\nE",

        "cat <\\\n<E\n'\nE\ncd x\necho '",

        "echo GIT_DIR", "ls GIT_DIR | sort", "echo $GH_TOKEN", "./x GIT_CONFIG_GLOBAL",
    ];

    [Theory]
    [MemberData(nameof(Behind))]
    [MemberData(nameof(Alone))]
    public void What_changes_the_shell_beside_git_is_refused(string change)
    {
        foreach (string command in (string[])[change + "; git diff", change + "\ngit status", "ls; " + change + "\ngit log --oneline"])
        {
            // One of them only reads: the list takes it (a name that is only text).
            if (change is "echo GIT_DIR" or "ls GIT_DIR | sort" && !command.Contains('\n', StringComparison.Ordinal))
            {
                GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain, command);
                continue;
            }

            GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure, command);
        }
    }

    /// <summary>In (b), <c>grep</c> and <c>sed</c> may be given the one file a loop is at, after <c>--</c>, when all else is written out and only reads.</summary>
    [Theory]
    [InlineData("for f in a b; do grep -n pat -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do grep -i -cE 'a b' -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do grep pat -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do sed -n 10p -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do sed -n '1,$p' -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do sed -n 10,20p -- \"$f\"; done; git status", GitGuardVerdict.Plain)]
    [InlineData("for f in a b; do grep -n pat \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do grep -n pat -- $f; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do grep -n \"$f\" -- a; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do grep -f a pat -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do grep -n -pat -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do grep -n pat -- \"$f\" \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do sed -n 1w -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do sed 1p -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do sed -n 1p \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do sed -n \"${f}p\" -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    [InlineData("for f in a b; do sed -i -n 1p -- \"$f\"; done; git status", GitGuardVerdict.Unsure)]
    public void Grep_and_sed_may_read_the_file_a_loop_is_at(string command, GitGuardVerdict verdict) => GitGuard.Check(command).ShouldBe(verdict);

    /// <summary>What was plain and stays so.</summary>
    [Theory]
    [InlineData("set -e; git status")]
    [InlineData("set -eux\ngit diff")]
    [InlineData("set -e -u -x; git log")]
    [InlineData("set -o pipefail; git log | head -5")]
    [InlineData("set -euo pipefail; npm test; git status")]
    [InlineData("set -eu -o pipefail; git status")]
    [InlineData("! ls x; git status")]
    [InlineData("if true; then ls; fi; git status")]
    [InlineData("set +e; npm test; git status")]
    [InlineData("set -o errexit; ./build.sh; git status")]
    [InlineData("set -euo pipefail +x -o nounset; ./build.sh; git status")]
    [InlineData("if true; then set +e; fi; git status")]
    [InlineData("./build.sh $A \"$(cat f)\"; git log")]
    [InlineData("./build.sh \"${A:-x}\" ${A%.*}; git log")]
    [InlineData("printf '%s\\n' a; ./build.sh; git log")]
    [InlineData("./serve & wait $!; git diff -- \"$FILE\"")]
    [InlineData("time ./build.sh; git status")]
    [InlineData("! ./build.sh; git status")]
    [InlineData("exit 1; ./x; git status")]
    [InlineData("echo \"it's $5\" 'a ((b' \"((c\"; ./x; git status")]
    [InlineData("for f in a b; do git log -- \"$f\"; done")]
    [InlineData("for f in a b\ndo\n  git log --oneline -- \"$f\"\ndone")]
    [InlineData("for f in *.cs; do wc -l $f; done; git status")]
    [InlineData("for f in a b; do echo \"== $f\"; if [ -f \"$f\" ]; then git diff -- \"$f\" | head -5; fi; done")]
    [InlineData("git ls-files | while read -r f; do cat \"$f\"; done")]
    [InlineData("git ls-files \\\n  | while read -r f name; do cat \"$f\"; done")]
    [InlineData("git ls-files | while IFS= read -r f; do cat \"$f\"; done")]
    [InlineData("git ls-files -z | while IFS= read -r -d '' f; do cat \"$f\"; done")]
    [InlineData("git ls-files -z | while read -r -d '' f; do printf '%s\\n' \"$f\"; done")]
    [InlineData("if git diff --quiet; then echo clean; else git status; fi")]
    [InlineData("if ! git diff --quiet; then git status; elif git rev-parse HEAD; then ls; fi")]
    [InlineData("while git diff --quiet; do sleep 1; done; until git status; do sleep 1; done")]
    [InlineData("! git diff --quiet")]
    [InlineData("test -f x && ls; git status")]
    [InlineData("if [ \"$A\" = b ]; then npm test; fi; git status")]
    [InlineData("if [ -f x ]; then ls; fi; git status")]
    [InlineData("if test -f x; then npm test; else ls; fi\ngit diff --stat")]
    [InlineData("while true; do break; done; git status")]
    [InlineData("time npm test; git status")]
    [InlineData("printf 'x %s' -v; git status")]
    [InlineData("make & wait; git status")]
    [InlineData("echo ${A:-x} \"${A#y}\"; git log --format=%h")]
    [InlineData("grep -rn GIT_DIR src; git status")]
    [InlineData("grep -rn '${A:=x}' src; git status")]
    [InlineData("git add GIT_NOTES.md && git status")]
    [InlineData("cat src/git_utils.py | tr a b; git diff src/git_utils.py")]
    [InlineData("./x git_utils; git status")]
    public void What_changes_nothing_goes_on_to_the_user(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

    /// <summary>In real bash each of these gives the git after it another folder or another environment.</summary>
    [Theory]
    [InlineData("! unset GIT_CONFIG_GLOBAL")]
    [InlineData("! unset GIT_DIR GIT_WORK_TREE GIT_CONFIG_COUNT; ! cd x")]
    [InlineData("if true; then cd x; fi")]
    [InlineData("while cd x; do break; done")]
    [InlineData("time cd x")]
    [InlineData("time -p cd x")]
    [InlineData("! PATH=./bin")]
    [InlineData("for GIT_DIR in x/repo; do :; done")]
    [InlineData("case x in x) cd x;; esac")]
    [InlineData("read GIT_DIR < f")]
    [InlineData("read HOME < f")]
    [InlineData("mapfile -t HOME < f")]
    [InlineData("getopts a HOME")]
    [InlineData("printf -v GIT_DIR x/repo")]
    [InlineData("let HOME=1")]
    [InlineData("set -a; for A in b; do :; done")]
    [InlineData("trap 'cd x' DEBUG")]
    [InlineData("! {cd,x}")]
    [InlineData("! $(echo cd) x")]
    [InlineData("echo $((HOME=1))")]
    [InlineData("((x,HOME=1))")]
    [InlineData("test -v 'a[HOME=1]'")]
    [InlineData("if [ -v 'a[HOME=1]' ]; then ls; fi")]
    [InlineData("if [[ 'HOME=1' -eq 1 ]]; then ls; fi")]
    [InlineData("echo ${a[HOME=1]}")]
    [InlineData("echo x {HOME}>g")]
    [InlineData("printf 'x%n' HOME")]
    [InlineData("printf '%n' $(cat v)")]
    [InlineData("wait -n $(cat p)")]
    [InlineData("jobs $(cat j)")]
    [InlineData("if [ $(cat t) ]; then ls; fi")]
    [InlineData("if [[ -f x || 1 -eq HOME=1 ]]; then ls; fi")]
    [InlineData("if [[ $(cat a) -eq 1 ]]; then ls; fi")]
    [InlineData("echo $(($(cat a)))")]
    [InlineData("for g in 'a[HOME=1]'; do test -v \"$g\"; done")]
    [InlineData("for g in x; do cd \"$g\"; done")]
    [InlineData("for g in HOME=1; do echo $((g)); done")]
    [InlineData("echo \"a$\"; cd x; echo \"b\"")]
    [InlineData("echo \"$'\"; cd x; echo \"'\"")]
    [InlineData("ls $(echo \"\\\"\") ; cd x; echo \")\" \"\"")]
    [InlineData("ls $(echo a # '\n); cd x; echo ' )'")]
    [InlineData("cat <<E\na\\\nE\ncat <<'X'\nE\ncd x\ncat <<'X'\nX")]
    [InlineData("cat <\\\n<E\n'\nE\ncd x\necho a # '")]
    [InlineData("echo <<E\n\\\" '$((HOME=1))'\nE")]
    public void Real_bash_gives_the_git_after_it_other_surroundings(string change)
    {
        _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, "x"));
        File.WriteAllText(Path.Combine(_folder.Repository, "f"), "x/repo\n");
        foreach ((string name, string text) in ((string, string)[])[("v", "HOME"), ("p", "-p HOME"), ("j", "-x cd x"), ("t", "-v a[HOME=1]"), ("a", "HOME=1")])
        {
            File.WriteAllText(Path.Combine(_folder.Repository, name), text + "\n");
        }

        foreach (string where in (string[])["programs", "r/bin"])
        {
            WriteStandIn(where, "git", "#!/bin/sh\necho SEEN; /bin/pwd; /usr/bin/env | /usr/bin/grep -v '^_=\\|^SHLVL=\\|^OLDPWD='\n");
        }

        string before = Seen("ls; git status");
        string command = change + (change.Contains("\nE", StringComparison.Ordinal) ? "\n" : "; ") + "git status";
        Seen(command).ShouldNotBe(before);
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);
    }

    /// <summary>
    /// Infosec's re-check of 79bfb784: whole commands in which bash ends a word, a quote or a text elsewhere than it looks. In real bash the git in each has another
    /// folder or another home, or git is told to publish.
    /// </summary>
    public static TheoryData<string> EndsElsewhere { get; } =
    [
        // A closed stream, and a word of its own right after it.
        ">&-cd x; git status", ">&-HOME=z; git status", ">& -cd x; git status", ">&\t -cd x; git status", "<&-cd x; git status", "<&-HOME=z; git status", "<& -cd x; git status", "ls 2>&-; >&-cd x; git status",
        ">& \\\n-cd x; git status", ">&-\\\ncd x; git status", ">&-\"cd\" x; git status",

        // A here-document whose word bash and the reader end differently.
        "cat <<$(a)\n$(a)\ncd x\n(a\ngit status)", "cat <<`a`\n`a`\ncd x\n(a\ngit status)", "cat <<\"$(a)\"\n$(a)\ncd x\n(a\ngit status)",

        // A bracket or a quote in ${ }, in a substitution.
        "ls \"$(echo ${x%)}\"'\" ) \"; cd x # '\ngit status",

        // A comment ends with its line, whatever it ends in.
        "ls # a\\\ngit push", "ls a\\\\\ngit push",
    ];

    /// <summary>A <c>#</c> right after what a word can go on from is part of the word, so what follows on the line runs.</summary>
    public static TheoryData<string> NoComment { get; } =
    [
        "echo $(ls)#; cd x\ngit status",
        "echo `ls`#; cd x\ngit status",
        "echo \"$(ls)\"#; cd x\ngit status",
        "echo \"`ls`\"#; cd x\ngit status",
        "cat <(ls)#; cd x\ngit status",
        "a=(b)#; cd x\ngit status",
        "echo $(ls)\\\n#; cd x\ngit status",
        "echo $((1))#; cd x\ngit status",
        "echo ''#; cd x\ngit status",
    ];

    /// <summary>The same kinds, refused whether or not this bash reads them in another way.</summary>
    public static TheoryData<string> MayEndElsewhere { get; } =
    [
        "ls \"$$(\" ; cd x # \")\"\ngit status", "ls \"$${\" ; cd x # \"}\"\ngit status", "ls $$(a); git status", "ls $$[1]; git status", "ls $$'a'; git status", "ls $$\"a\"; git status", "ls \"$$\\\n(a)\"; git status",
        "ls $(echo \"$$(\"); git status", "ls $(echo $[1)]); git status", "ls \"$(echo $[1])\"; git status", "ls $(echo ${x%)}); git status", "ls \"$(echo \"${x}\")\"; git status", "ls <(echo ${x%)}); git status",
        "ls $(echo >&-cd x); git status", "ls $(echo $(echo ${x%)})); git status",
        "cat <<'E O'\nE O\ngit status", "cat <<''\n\ngit status", "cat <<{E,F}\n{E,F}\ngit status", "cat <<$E\n$E\ngit status", "cat <<E*\nE*\ngit status", "cat <<~\n~\ngit status",
        "ls $(echo ${x%)} ' ) '; cd x # '\ngit status", "cat <<E; echo \"\nE\ncd x\n\"\nE\ngit status", "cat <<E; echo '\nE\ncd x\n'\nE\ngit status",
        "cat <<E; ls $(a\nb)\nE\ngit status", "cat <<E; ls `a\nb`\nE\ngit status", "cat <<E; ls ${x-\n}\nE\ngit status", "cat <<E 'a\nE\n'\nE\ngit status",
        "ls # a\\\ngit status; sh -c 'git push'", "./x a\\\\\ngit status; sh -c 'git push'", "ls # a\\\ngit status; sh -c 'gi\\\nt push'",
    ];

    [Theory]
    [MemberData(nameof(EndsElsewhere))]
    [MemberData(nameof(NoComment))]
    [MemberData(nameof(MayEndElsewhere))]
    public void A_text_that_bash_may_end_elsewhere_is_refused_beside_git(string command) =>
        GitGuard.Check(command).ShouldBeOneOf(command.EndsWith("git push", StringComparison.Ordinal) ? GitGuardVerdict.Publish : GitGuardVerdict.Unsure, GitGuardVerdict.Unsure);

    [Theory]
    [MemberData(nameof(EndsElsewhere))]
    [MemberData(nameof(NoComment))]
    public void Real_bash_ends_each_of_those_elsewhere(string command)
    {
        _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, "x"));
        WriteStandIn("programs", "git", "#!/bin/sh\n{ echo SEEN $1; /bin/pwd; echo $HOME; } >&7\n");
        WriteStandIn("programs", "a", "#!/bin/sh\n");

        // Bash tells of what it can't read further on, after it has run what stands before; the stand-in writes to a stream no text here closes.
        string Run(string text) => _folder.Run("/bin/bash", ["-c", "exec 7>&1; eval \"$1\"", "-", text], new Dictionary<string, string> { ["PATH"] = Path.Combine(_folder.Root, "programs") + ":/usr/bin:/bin" }).Said;
        string plain = Run("git status");
        plain.ShouldStartWith("SEEN status\n");
        string said = Run(command);
        said.ShouldContain("SEEN");
        said[said.IndexOf("SEEN", StringComparison.Ordinal)..].ShouldNotStartWith(plain);
    }

    /// <summary>After an even number of backslashes the line ends, so git stands at the start of the next one.</summary>
    [Fact]
    public void A_git_after_a_line_that_ends_in_a_written_backslash_is_seen() => GitGuard.Check("ls x\\\\\ngit status").ShouldBe(GitGuardVerdict.Plain);

    /// <summary>What looks like those and ends where it looks.</summary>
    [Theory]
    [InlineData("ls 2>&-; git status")]
    [InlineData("ls >&- 2>&1; git status")]
    [InlineData("ls x \\\n  -l; git status")]
    [InlineData("ls \"$(basename \"$x\")\"; git status")]
    [InlineData("ls $(dirname $(pwd)); git status")]
    [InlineData("wc -l <<'END-1'\na ${x%)} \"\nEND-1\ngit status")]
    [InlineData("echo $$; git status")]
    [InlineData("echo \"${x%.cs} $$ a\"; git status")]
    public void What_ends_where_it_looks_goes_on_to_the_user(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

    /// <summary>Text of an agent's own making can nest as deep as it is long.</summary>
    [Fact]
    public void Substitutions_nested_very_deep_are_refused_and_end() =>
        GitGuard.Check(string.Concat(Enumerable.Repeat("$(", 20_000)) + "ls" + new string(')', 20_000) + "; git status").ShouldBe(GitGuardVerdict.Unsure);

    public void Dispose() => _folder.Dispose();

    private void WriteStandIn(string where, string name, string text)
    {
        string program = Path.Combine(_folder.Root, where, name);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(program)!);
        File.WriteAllText(program, text);
        File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private string Seen(string command)
    {
        string said = _folder.Run("/bin/bash", ["-c", command], new Dictionary<string, string>
        {
            ["PATH"] = Path.Combine(_folder.Root, "programs") + ":/usr/bin:/bin",
            ["GIT_CONFIG_GLOBAL"] = "/dev/null",
            ["GIT_DIR"] = Path.Combine(_folder.Repository, ".git"),
            ["GIT_WORK_TREE"] = _folder.Repository,
            ["GIT_CONFIG_COUNT"] = "0",
        }).Said;
        said.ShouldContain("SEEN");
        return said[said.IndexOf("SEEN", StringComparison.Ordinal)..];
    }
}
