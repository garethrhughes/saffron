using Saffron.Contracts.Threads;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0055, AC-9: a refusal beside git gives its own cause, one of a fixed set, in a fixed order, and quotes nothing.</summary>
public sealed class GitCauseTests
{
    private const string Folder = "/w/p";

    [Theory]
    [InlineData("echo '* filter=x' > .gitattributes && git status", GitCause.SteeringFile)]
    [InlineData("cp cfg ~/.gitconfig; git diff", GitCause.SteeringFile)]
    [InlineData("git diff sub/.gitattributes", GitCause.SteeringFile)]
    [InlineData("cat > .gitattributes <<'E'\ngit\nE", GitCause.SteeringFile)]
    [InlineData("cat > .config/git/ignore <<'E'\ngit\nE", GitCause.SteeringFile)]
    [InlineData("cat > README.md <<'E'\nRun git push.\nE", GitCause.WrittenText)]
    [InlineData("cat > README.md <<'E'\nLook in .git/ with git log\nE", GitCause.WrittenText)]
    [InlineData("cat > a.md <<'E'\nIt sits in .git/\nE\ngit status", GitCause.WrittenText)]
    [InlineData("cat <<E >> a.md\nA=1 git push\nE", GitCause.WrittenText)]
    [InlineData("tee a.md <<E\ngit push\nE", GitCause.WrittenText)]
    [InlineData("echo 'use git' > a.md", GitCause.WrittenText)]
    [InlineData("printf 'use git now\\n' >> a.md; ls", GitCause.WrittenText)]
    [InlineData("echo 'git push' | tee x.sh", GitCause.WrittenText)]
    [InlineData("FOO=1; git status", GitCause.Variable)]
    [InlineData("GIT_DIR=x git log", GitCause.Variable)]
    [InlineData("export GIT_PAGER=x; git log", GitCause.Variable)]
    [InlineData("x=$(git rev-parse HEAD); echo $x", GitCause.Variable)]
    [InlineData("! PATH=./bin; git status", GitCause.Variable)]
    [InlineData("./x GIT_DIR; git status", GitCause.Variable)]
    [InlineData("echo ${A:=x}; git status", GitCause.Flow)]
    [InlineData("echo $((1 + 2)); git status", GitCause.Flow)]
    [InlineData("if [ -f x ]; then ./x; fi; git status", GitCause.Flow)]
    [InlineData("for PATH in a; do ls; done; git status", GitCause.Flow)]
    [InlineData("ls | while read -r f; do $f; done; git status", GitCause.Unreadable)]
    [InlineData("ls | while IFS= read f; do ls; done; git status", GitCause.Flow)]
    [InlineData("if [[ -f x ]]; then ls; fi; git status", GitCause.Group)]
    [InlineData("wait $A; git status", GitCause.Beside)]
    [InlineData("echo \"a$\"; cd x; echo \"b\"; git status", GitCause.Beside)]
    [InlineData("ls $(echo a # b\n); git status", GitCause.Unreadable)]
    [InlineData("! unset HOME; git status", GitCause.ShellState)]
    [InlineData("for f in a; do ./x; done; git status", GitCause.Flow)]
    [InlineData("set -a; git status", GitCause.ShellState)]
    [InlineData("! {cd,x}; git status", GitCause.Unreadable)]
    [InlineData("! cd $X; git status", GitCause.Folder)]
    [InlineData("export FOO; git status", GitCause.ShellState)]
    [InlineData("unset HOME; git log", GitCause.ShellState)]
    [InlineData("f() { ls; }; git log", GitCause.ShellState)]
    [InlineData("pushd x; git status", GitCause.ShellState)]
    [InlineData("git -C sub status", GitCause.Elsewhere)]
    [InlineData("git --git-dir=x status", GitCause.Elsewhere)]
    [InlineData("git --no-pager -c core.pager=x log", GitCause.Elsewhere)]
    [InlineData("git branch x", GitCause.Form)]
    [InlineData("git", GitCause.Form)]
    [InlineData("cd sub; git log --ext-diff", GitCause.Form)]
    [InlineData("{ git status; } > /tmp/x; ls", GitCause.Group)]
    [InlineData("[ -d x ] && git status", GitCause.Group)]
    [InlineData("$X; git status", GitCause.Unreadable)]
    [InlineData("eval ls", GitCause.Unreadable)]
    [InlineData("$CMD push", GitCause.Unreadable)]
    [InlineData("git status 'unclosed", GitCause.Unreadable)]
    [InlineData("cd $X; git status", GitCause.Folder)]
    [InlineData("cd; git status", GitCause.Folder)]
    [InlineData("cd ~/x; git status", GitCause.Folder)]
    [InlineData("cd -P sub; git status", GitCause.Folder)]
    [InlineData("cd s*; git status", GitCause.Folder)]
    [InlineData("cd sub; ./build.sh; git status", GitCause.Beside)]
    [InlineData("cd sub\ngit status", GitCause.Beside)]
    [InlineData("./x src/hub; git status", GitCause.Beside)]
    public void An_unsure_command_has_the_cause_that_comes_first(string command, GitCause cause) =>
        GitGuard.Read(command, GitSurroundings.Widest).ShouldBe(new GitFinding(GitGuardVerdict.Unsure, cause));

    /// <summary>Code review of 4b3979aa: what an agent reads for ordinary commands, each true of the command and with something to do. Null: it goes on to the user.</summary>
    [Theory]
    [InlineData("git log --grep git", null)]
    [InlineData("git diff -- src/hub", null)]
    [InlineData("git diff docs/git-guide.md", null)]
    [InlineData("(cd web && git status)", null)]
    [InlineData("cd src/git && ls", null)]
    [InlineData("command -v git", null)]
    [InlineData("for f in a b; do git log -- \"$f\"; done", null)]
    [InlineData("npm run git", Named)]
    [InlineData("make git", Named)]
    [InlineData("sh -c 'git status'", Named)]
    [InlineData("env git status", Named)]
    [InlineData("./git status", Named)]
    [InlineData("echo 'git push' | sh", Named)]
    [InlineData("echo $(git status)", Named)]
    [InlineData("git diff > hub", Named)]
    [InlineData("git status # then git push", Named)]
    [InlineData("cd src/git; git status", Named)]
    [InlineData("cd web && git add a.txt", Subcommand)]
    [InlineData("cd web; git remote -v", Subcommand)]
    [InlineData("(cd web && ./x; git status)", Group)]
    [InlineData("(cd web && git add a.txt)", Group)]
    [InlineData("[ -d web ] && git status", Group)]
    [InlineData("cd web; ./x; git status", PermissionMessages.GitBeside)]
    [InlineData("cd web\ngit status", PermissionMessages.GitBeside)]
    [InlineData("./x src/hub; git status", PermissionMessages.GitBeside)]
    [InlineData("cd $X; git status", PermissionMessages.GitFolder)]
    [InlineData("git -C web status", PermissionMessages.GitElsewhere)]
    [InlineData("git branch topic", PermissionMessages.GitForm)]
    [InlineData("git log --ext-diff src/hub", PermissionMessages.GitForm)]
    [InlineData("for f in a b; do ./x \"$f\"; done; git status", PermissionMessages.GitFlow)]
    [InlineData("FOO=1 git status", PermissionMessages.GitVariable)]
    [InlineData("export FOO=1; git status", PermissionMessages.GitShellState)]
    [InlineData("test -z \"$(git status --porcelain)\"", Flow)]
    [InlineData("test -x ./x && ./x; git status", Flow)]
    [InlineData("read x < a.txt; git status", Flow)]
    [InlineData("case x in x) ls;; esac; git status", Flow)]
    [InlineData("echo $'a\\nb'; git status", Unreadable)]
    [InlineData("echo \"$(grep -c '\\.cs' a.txt)\"; git status", Unreadable)]
    [InlineData("cat <<E\na \\\"b\\\"\nE\ngit status", Unreadable)]
    [InlineData("git grep 'export GIT_DIR'", null)]
    [InlineData("git log -S 'GIT_DIR=x'", null)]
    [InlineData("git log -S 'GIT_DIR=x' | head -5", null)]
    [InlineData("git grep 'export GIT_DIR'; export GIT_DIR=x", PermissionMessages.GitVariable)]
    [InlineData("git log -S 'GIT_DIR=x' \"$(GIT_DIR=x git status)\"", PermissionMessages.GitVariable)]
    [InlineData("sh -c 'GIT_DIR=x git status'", PermissionMessages.GitVariable)]
    [InlineData("echo $(ls | grep 'case'); git diff", null)]
    [InlineData("echo $(ls | grep \"in case\"); git diff", null)]
    [InlineData("echo $(echo case); git diff", Unreadable)]
    [InlineData("printf -- '---\\n'; git diff", null)]
    [InlineData("printf -- '%n' HOME; git diff", PermissionMessages.GitBeside)]
    [InlineData("printf -- $A; git diff", PermissionMessages.GitBeside)]
    public void What_the_agent_reads_is_true_of_the_command_and_says_what_to_do(string command, string? message)
    {
        GitFinding finding = GitGuard.Read(command, GitSurroundings.Widest);

        (finding.Cause is { } cause ? PermissionMessages.GitUnsure(cause, fileTools: true) : null).ShouldBe(message);
        finding.Verdict.ShouldBe(message is null ? GitGuardVerdict.Plain : GitGuardVerdict.Unsure);
    }

    private const string Named = "This names git, or something called git, other than as the program it runs, so Saffron can't tell what it would do. Run git as a command of its own, or leave the word out.";

    private const string Flow = "Run git in a command of its own: this one has an if, a loop, a case, a test, a read, arithmetic or a ${ } that Saffron can't be sure of.";

    private const string Unreadable = "Saffron can't read what this command runs, so it did not run. Write each program's name out, with no variable, pattern or eval in its place, and close every quote, or run git in a command of its own.";

    private const string Subcommand = "Beside a cd, git may only read, as git status, git diff and git log do. Run this use of git in a command of its own, with no cd.";

    private const string Group = "Run git in a command of its own: this one has a ( ) or { } group, or a [ ] test.";

    /// <summary>Each command has its own cause and every one after it.</summary>
    [Theory]
    [InlineData("cat x > .gitattributes; echo git > a; A=1; unset B; git -C x status; git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.SteeringFile)]
    [InlineData("echo git > a; A=1; unset B; git -C x status; git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.WrittenText)]
    [InlineData("A=1; unset B; git -C x status; git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.Variable)]
    [InlineData("unset B; git -C x status; git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.ShellState)]
    [InlineData("git -C x status; git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.Elsewhere)]
    [InlineData("git branch x; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.Form)]
    [InlineData("git status; { ls; }; $X; for f in a; do ls; done; cd; ./x", GitCause.Group)]
    [InlineData("git status; $X; for f in a; do ls; done; cd; ./x", GitCause.Unreadable)]
    [InlineData("git status; for f in a; do ls; done; cd; ./x", GitCause.Flow)]
    [InlineData("git status; cd; ./x", GitCause.Folder)]
    [InlineData("git status; git remote; cd; ./x", GitCause.Folder)]
    [InlineData("git status; cd sub; ./x", GitCause.Beside)]
    public void The_causes_have_one_order_and_publishing_comes_before_them_all(string command, GitCause cause)
    {
        GitGuard.Read(command, GitSurroundings.Widest).Cause.ShouldBe(cause);
        GitGuard.Read(command + "; git push", GitSurroundings.Widest).ShouldBe(new GitFinding(GitGuardVerdict.Publish));
    }

    [Theory]
    [InlineData("npm test; git status", GitCause.OldGit)]
    [InlineData("cd sub; dotnet test; git status", GitCause.OldGit)]
    [InlineData("cd sub; ./x; git status", GitCause.Beside)]
    [InlineData("cd $X; npm test; git status", GitCause.Folder)]
    public void An_old_git_is_the_cause_only_where_a_newer_one_would_do(string command, GitCause cause) =>
        GitGuard.Read(command, GitSurroundings.Widest with { PinsSettings = false }).Cause.ShouldBe(cause);

    [Fact]
    public void A_cd_through_a_link_out_of_the_folder_is_the_folders() =>
        GitGuard.Read("cd out; git status", GitSurroundings.Widest with { StaysInside = static _ => false }).Cause.ShouldBe(GitCause.Folder);

    [Theory]
    [InlineData("Read,Write,Bash", "The text you are writing mentions git. Write the file with your file tools instead. Don't put git commands in a script.")]
    [InlineData("Edit,Bash", "The text you are writing mentions git. Write the file with your file tools instead. Don't put git commands in a script.")]
    [InlineData("Read,Bash", "The text you are writing mentions git, so Saffron did not run this. Leave git out of the text, and don't put git commands in a script.")]
    public void Only_an_agent_with_file_tools_is_sent_to_them(string granted, string message) =>
        Evaluate("cat > a.md <<'E'\ngit push\nE", granted.Split(',')).Message.ShouldBe(message);

    [Fact]
    public void Nobody_is_sent_to_the_file_tools_for_a_file_that_steers_git()
    {
        foreach (GitCause cause in Enum.GetValues<GitCause>().Where(cause => cause != GitCause.WrittenText))
        {
            PermissionMessages.GitUnsure(cause, fileTools: true).ShouldBe(PermissionMessages.GitUnsure(cause, fileTools: false));
            PermissionMessages.GitUnsure(cause, fileTools: true).ShouldNotContain("file tools");
        }

        Evaluate("cat > .gitattributes <<'E'\ngit\nE", ["Write", "Bash"]).Message.ShouldBe(PermissionMessages.GitSteeringFile);
    }

    [Fact]
    public void Every_cause_has_words_of_its_own_for_the_agent_and_the_row_and_the_rows_fit()
    {
        GitCause[] causes = Enum.GetValues<GitCause>();

        causes.Select(cause => PermissionMessages.GitUnsure(cause, fileTools: true)).Distinct().Count().ShouldBe(causes.Length);
        WhyLines[] rows = [.. causes.Select(cause => RefusalLines.ForRule(PermissionRules.GitUnsure, cause).ShouldNotBeNull())];
        rows.Distinct().Count().ShouldBe(causes.Length);
        foreach (WhyLines row in rows)
        {
            row.First.Length.ShouldBeLessThanOrEqualTo(74, row.First);
            (row.Second?.Length ?? 0).ShouldBeLessThanOrEqualTo(74, row.Second);
        }
    }

    [Fact]
    public void The_evaluation_carries_the_cause_to_the_row_and_quotes_nothing_of_the_command()
    {
        PermissionEvaluation evaluation = Evaluate("SECRETNAME=secretvalue; git status", ["Bash"]);

        evaluation.ShouldBe(PermissionEvaluation.Deny(PermissionRules.GitUnsure, PermissionMessages.GitVariable) with { GitCause = GitCause.Variable });
    }

    private static PermissionEvaluation Evaluate(string command, string[] granted) => PermissionEngine.Evaluate(
        new PermissionRequest("c1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, null, PermissionFlags.None), granted, [], folders: new CommandFolders(Folder, Folder));
}
