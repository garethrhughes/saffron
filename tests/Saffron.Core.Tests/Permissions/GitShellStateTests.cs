using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0054 (infosec, M-1): what changes the shell for a git after it is seen behind a reserved word too, and by whichever command or expansion it is done.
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
        "set -a", "set", "set -- a", "set +e", "set -o posix", "set -eo posix", "set -o", "set -o pipefail a", "set -euo", "set -e a", "set -k", "set -ea", "set -e$X", "set -o pipefail -a",
        "wait -p HOME", "compgen -V HOME", "test -v 'a[PATH=1]'", "echo $((PATH=1))", "echo $(( ((1)), PATH=1 ))", "((x,PATH=1))", "echo $[PATH=1]", "echo ${XDG_CONFIG_HOME:=x}", "echo ${A=x}", "echo ${a[PATH=1]}",
        "echo \"${A:=x}\"", "echo ${ cd x; }", "echo \"${ unset HOME; }\"", "echo ${|cd x; }", "ls {PATH}>f", "ls {HOME}< f", "echo $\\\n((PATH=1))",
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
    [InlineData("if [ -f x ]; then ls; fi; git status")]
    [InlineData("if [[ -f x ]]; then ls; elif [ \"$A\" = b ]; then cat x; fi; git status")]
    [InlineData("if test -f x; then npm test; else ls; fi\ngit diff --stat")]
    [InlineData("while true; do break; done; git status")]
    [InlineData("time npm test; git status")]
    [InlineData("printf 'x %s' -v; git status")]
    [InlineData("make & wait; git status")]
    [InlineData("echo $((1 + 2)) ${A:-x} \"${A#y}\"; git log --format=%h")]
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
    public void Real_bash_gives_the_git_after_it_other_surroundings(string change)
    {
        _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, "x"));
        File.WriteAllText(Path.Combine(_folder.Repository, "f"), "x/repo\n");
        foreach (string where in (string[])["programs", "r/bin"])
        {
            string program = Path.Combine(_folder.Root, where, "git");
            _ = Directory.CreateDirectory(Path.GetDirectoryName(program)!);
            File.WriteAllText(program, "#!/bin/sh\necho SEEN; /bin/pwd; /usr/bin/env | /usr/bin/grep -v '^_=\\|^SHLVL=\\|^OLDPWD='\n");
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string before = Seen("ls; git status");
        Seen(change + "; git status").ShouldNotBe(before);
        GitGuard.Check(change + "; git status").ShouldBe(GitGuardVerdict.Unsure);
    }

    public void Dispose() => _folder.Dispose();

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
