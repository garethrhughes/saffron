using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>Feature 0054, AC-6 to AC-8 and AC-10: git beside a <c>cd</c>, reading commands and known builds, and what stays refused there.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("linux")]
public sealed class GitListTests : IDisposable
{
    private static readonly string[] Granted = ["Bash"];

    private readonly StandInFolder _folder = new();

    /// <summary>The forms AC-6 and AC-7 free, each with what git is asked for when it runs.</summary>
    public static TheoryData<string, string[]> Freed { get; } = new()
    {
        { "cd sub && ls | grep x; git status --short", ["status"] },
        { "cd sub && npm test; cd ..; git status", ["status"] },
        { "cd ./sub/ && cd ../sub; git log --oneline", ["log"] },
        { "cd \"sub\" && git diff -- *.txt", ["diff"] },
        { "grep -rIn \"check\" --exclude-dir=.git . | head -30; git log --oneline", ["log"] },
        { "find . -not -path './.git/*'; git log --oneline", ["log"] },
        { "git log --oneline && find . -name .gitattributes", ["log"] },
        { "echo \"== git status\"; git status", ["status"] },
        { "echo '== git push ==' && git diff --stat 2>/dev/null | tail -5", ["diff"] },
        { "grep -rn \"git\" docs", [] },
        { "grep -rn 'gh pr create' . 2>&1 | wc -l", [] },
        { "ls src/hub", [] },
        { "ls src/hub && git status >/dev/null 2>&1", ["status"] },
        { "dotnet test tests/Hub", [] },
        { "dotnet build src/gh -c Release; git status -s", ["status"] },
        { "timeout 60 dotnet test tests/hub | tail -3; git --no-pager diff --name-only", ["diff"] },
        { "echo a; git show HEAD; git ls-files -m -o --exclude-standard; git rev-parse HEAD; git blame a.txt; git grep -n pat; git branch --list; cd sub", ["show", "ls-files", "rev-parse", "blame", "grep", "branch"] },
        { "{ git diff --name-only HEAD; git ls-files --others --exclude-standard; } > /tmp/saffron-git-list-test/f", ["diff", "ls-files"] },
        { "{ git status --short && git log --oneline; }", ["status", "log"] },
        { "{ git status 2>/dev/null; }", ["status"] },
        { "(cd sub && git status --short)", ["status"] },
        { " ( cd sub; ls | head -3; git diff -- '*.txt' ) ", ["diff"] },
        { "git log --grep git", ["log"] },
        { "git log --grep='git push' --author hub -S gh -G glab", ["log"] },
        { "git diff -- src/hub", ["diff"] },
        { "git diff docs/git-guide.md | head -5", ["diff"] },
        { "cd sub; git grep -n git", ["grep"] },
        { "if git diff --quiet -- src/hub; then ls; fi", ["diff"] },
        { "cd src/hub && ls", [] },
        { "cd sub; git --version", ["--version"] },
        { "cd sub; git status > /dev/null 2>&1 && git diff 2> /dev/null | head -5; git branch --show-current", ["status", "diff", "branch"] },
    };

    /// <summary>What stays refused beside git, or with a mention of it.</summary>
    public static TheoryData<string> Refused { get; } =
    [
        // A cd that isn't one written-out folder.
        "cd - ; git status", "cd; git status", "cd ''; git status", "cd \"\" && git status", "cd ~; git status", "cd ~/x; git status", "cd s*; git status", "cd su[b]; git status",
        "cd $X; git status", "cd \"$X\"; git status", "cd {sub,x}; git status", "cd -P sub; git status", "cd -- sub; git status", "cd sub sub; git status", "\"cd\" sub; git status",
        "cd sub; timeout 5 cd x; git status", "cd .git; git status", "cd sub/.git; git log", "cd src/git; git status", "cd hub; git status", "cd .config/git; git status",
        "CDPATH=/ cd sub; git status", "CDPATH=/; cd sub; git status", "export CDPATH=/; cd sub; git status", "pushd sub; git status", "popd; git status", "builtin cd sub; git status",
        "{ cd sub; git status; }", "cd sub &\ngit status", "cd sub\ngit status", "cd sub & git status",

        // Quoting, option-like names and globs.
        "cd sub; \"git\" status", "cd sub; g'i't status", "cd sub; g\\it status", "cd sub; git $'status'", "cd sub; git diff *", "cd sub; git diff --s*", "cd sub; git log --ext-dif",
        "cd sub; git --paginate log", "cd sub; git -p log", "cd sub; git --paginate diff", "cd sub; git log --output=x", "cd sub; git log --format=%G?", "cd sub; git diff --ext-diff",
        "cd sub; ./git status", "cd sub; /usr/bin/git status", "cd sub; GIT status", "cd sub; git -C x status", "cd sub; git --git-dir=x status", "cd sub; git -c core.pager=x log",
        "cd sub; git config --list", "cd sub; git checkout main", "cd sub; git add .", "cd sub; git remote -v", "cd sub; git", "cd sub; git --version x", "git --version --build-options", "(cd sub; git status); ls", "(cd sub; git status) > x", "((cd sub; git status))", "(cd sub; ./x; git status)", "(cd sub\ngit status)",
        "(cd sub; git status) | sh", "(cd $X; git status)", "(cd .git; git status)", "(cd sub; git add a)", "git diff > hub", "git diff -- \"$(git push)\"", "git diff -- src/hub; ./x git", "git log --grep git | sh git", "git diff -- .git",
        "git log --grep .gitattributes", "timeout 5 command -v git", "command -v git > x; sh x", "cd sub; command -v .gitconfig; git status",
        "cd sub; timeout 5 git status", "timeout 5 git status; ls", "nice git status; ls", "cd sub; time git status",

        // A mention that isn't only text.
        "echo 'git push' | sh", "echo 'git push' | bash -s", "echo 'git push' | tee x.sh", "echo 'git push' | tee x.sh && sh x.sh", "echo 'git push' > x.sh", "echo 'git push' > x.sh; sh x.sh",
        "echo 'git push' >> x.sh", "echo push | xargs git", "echo 'git push' | xargs -I{} sh -c {}", "env git status", "env git push; ls", "find . -exec git push ';'", "find . -name x -exec git status '{}' '+'",
        "printf 'git push' | sh", "sh -c 'git status'; ls", "grep -rn git . ; ./x.sh", "grep -rn git . | sh", "ls src/hub; ./x.sh", "ls src/hub | xargs rm", "make git", "npm run git", "npm test git",
        "dotnet test tests/Hub --logger git", "sort -o git a.txt", "sed -i 's/ git /x/' a.txt", "echo 'git push' | dotnet run", "echo git &", "echo git\nls", "echo git; ls >x", "echo $X git", "echo git # x",
        "awk '{print}' git", "cat <<EOF\ngit push\nEOF", "cat > x.sh <<'EOF'\ngit push\nEOF", "sh <<'EOF'\ngit push\nEOF", "cat > x.sh <<'EOF'\ngit push\nEOF\nsh x.sh",

        // Beside git: what changes the shell, a program that isn't known, a name that steers git.
        "A=1; cd sub; git status", "cd sub; export A=1; git status", "cd sub; unset HOME; git status", "f() { ls; }; cd sub; git status", "cd $(pwd); git status", "cd sub; git log $(echo x)", "cd `pwd`; git status",
        "cd sub; ./build.sh; git status", "cd sub; cp x y; git status", "cd sub; touch x && git status", "cd sub; git status > x", "cd sub; git status >> /dev/null", "cd sub; git status > /dev/null/../x", "cd sub; git status > \"/dev/null\"", "cd sub; source x; git status",
        "dotnet build .git/x; git status", "cp x .gitattributes; git status", "cat x > .gitattributes; git status", "tee .gitattributes; git status", "cp cfg ~/.gitconfig; git status", "cd sub; git diff .gitattributes",
        "cd sub; git log -- .gitmodules", "mkdir -p .config/git; git status",

        // AC-7: anything but the one group.
        "{ git status; } > /tmp/x; ls", "{ git status; } > /tmp/x && sh /tmp/x", "ls; { git status; }", "{ git status; } | sh", "{ git status; } > x", "{ git status; } > /tmp/../x", "{ git status; } > /tmp/a/../../x",
        "{ git status; } > /tmp/..", "{ git status; } > /tmp/", "{ git status; } > /tmp", "{ git status; } > /tmp/a/", "{ git status; } > /tmp/$X", "{ git status; } > /tmp/*", "{ git status; } > ~/tmp/x", "{ git status; } >> /tmp/x", "{ git status; } 2> /tmp/x",
        "{ git status; } > /tmp/x > /tmp/y", "{ git status > /tmp/y; } > /tmp/x", "{ git status 2>/dev/null; } > /tmp/x", "{ git status; } > /tmp/.gitconfig", "{ git status; } > /tmp/.config/git/config", "{ git status; } > /tmp/x/.git/config", "{ git status; } > /tmp/git",
        "{ git push; } > /tmp/x", "{ git -C x status; } > /tmp/x", "{ ls; git status; } > /tmp/x", "{ echo git; } > /tmp/x", "{ git status } > /tmp/x", "{git status; } > /tmp/x", "{ git status; }> /tmp/x </dev/null", "{ { git status; }; } > /tmp/x",
        "{ git status; } > /tmp/x &", "( git status; ls ) > /tmp/x; echo git", "{ git remote; } > /tmp/x", "{ git status; } > \"/tmp/x\"", "{ git diff *; } > /tmp/x", "{ git status\n} > /tmp/x", "{ timeout 5 git status; }",
    ];

    [Theory]
    [MemberData(nameof(Freed))]
    public void Git_beside_a_cd_reading_commands_and_known_builds_goes_on_to_the_user(string command, string[] asked)
    {
        _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, "sub"));
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

        // Plain never means allowed: with git in it, it asks, whatever the thread allows, and nothing is offered for it that covers another.
        PermissionEvaluation evaluation = Evaluate(command, [ThreadAllowance.Reading, ThreadAllowance.BuildsAndTests]);
        evaluation.Outcome.ShouldBe(asked.Length > 0 ? PermissionOutcome.Ask : PermissionOutcome.Allow, command);
    }

    [Theory]
    [MemberData(nameof(GitGuardTests.FreedInAList), MemberType = typeof(GitGuardTests))]
    public void The_refused_forms_that_are_freed_are_these(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);

    [Theory]
    [MemberData(nameof(Refused))]
    public void Every_other_form_beside_git_stays_refused(string command)
    {
        GitGuard.Check(command).ShouldBeOneOf(GitGuardVerdict.Unsure, GitGuardVerdict.Publish);

        // Nor does it get through with a freed form around it.
        foreach (string wrapped in (string[])["cd sub; " + command, "echo git; " + command, "git status; " + command, "ls src/hub | " + command, "{ git status; }; " + command])
        {
            GitGuard.Check(wrapped).ShouldBeOneOf(GitGuardVerdict.Unsure, GitGuardVerdict.Publish);
        }
    }

    [Theory]
    [InlineData("echo git; git push")]
    [InlineData("cd sub && git commit -m x")]
    [InlineData("grep -rn git . ; gh pr create")]
    [InlineData("echo git status | git push")]
    public void A_command_that_publishes_is_still_told_so(string command) => GitGuard.Check(command).ShouldBe(GitGuardVerdict.Publish);

    [Fact]
    public void A_cd_must_stay_in_the_working_folder_and_not_go_through_a_link_out_of_it()
    {
        _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, "sub"));
        _ = Directory.CreateDirectory(Path.Combine(_folder.Root, "other", "in"));
        _ = File.CreateSymbolicLink(Path.Combine(_folder.Repository, "out"), Path.Combine(_folder.Root, "other", "in"));
        _ = File.CreateSymbolicLink(Path.Combine(_folder.Repository, "within"), "sub");

        foreach (string kept in (string[])["cd sub; git status", "cd within && cd ..; git status", "cd " + _folder.Repository + "/sub && git log", "cd sub; cd ../within; git status"])
        {
            Evaluate(kept).Outcome.ShouldBe(PermissionOutcome.Ask, kept);
        }

        // Code review of 4b3979aa, Minor 3: a cd that may not be taken leaves the ".." after it a folder higher.
        foreach (string kept in (string[])["ls; cd sub && ls; cd ..; git status", "cd sub && cd ../within && cd ..; git status", "ls && cd sub; git status", "cd sub || ls; cd ..; git status", "cd nosuch; git status"])
        {
            Evaluate(kept).Outcome.ShouldBe(PermissionOutcome.Ask, kept);
        }

        foreach (string higher in (string[])["cd nosuch || cd ..; git status", "cd nosuch; cd ..; git status", "ls && cd sub; cd ..; git status", "ls || cd sub; cd ..; git status", "ls | cd sub; cd ..; git status",
            "cd sub | ls; cd ..; git status", "cd nosuch && cd sub; cd ..; git status", "(cd nosuch || cd ..; git status)", "ls && cd sub && cd ../sub && cd ..; git status"])
        {
            PermissionEvaluation evaluation = Evaluate(higher);
            (evaluation.Rule, evaluation.GitCause).ShouldBe((PermissionRules.GitUnsure, higher[0] == '(' ? GitCause.Group : GitCause.Folder), higher);
        }

        foreach (string link in (string[])["cd out; git status", "cd sub; cd ../out; git status", "cd out/..; git status", "cd within; cd ../out && git diff"])
        {
            Evaluate(link).Rule.ShouldBe(PermissionRules.GitUnsure, link);
        }

        foreach (string left in (string[])["cd ..; git status", "cd sub; cd ../..; git status", "cd /tmp; git status", "cd -; git status", "CDPATH=/ cd sub; git status"])
        {
            Evaluate(left).Rule.ShouldBe(PermissionRules.LeavesWorkingFolder, left);
        }
    }

    /// <summary>It prints where a program is, and runs none.</summary>
    [Theory]
    [InlineData("command -v git")]
    [InlineData("command -v git gh && git status")]
    [InlineData("command -v node; ./build.sh; git status")]
    public void Asking_where_a_program_is_goes_on_to_the_user(string command)
    {
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Plain);
        Evaluate(command, [ThreadAllowance.Reading]).Outcome.ShouldBe(PermissionOutcome.Ask);
    }

    [Fact]
    public void A_cd_the_folder_check_has_not_read_is_refused()
    {
        PermissionRequest request = new("c1", "Bash", ToolEffect.Runs, "cd sub; git status", "{}", ToolVerdict.Allowed, "cd sub; git status", null, PermissionFlags.None);

        PermissionEngine.Evaluate(request, Granted, [], gitSettingsPinned: true).Rule.ShouldBe(PermissionRules.GitUnsure);
    }

    [Theory]
    [InlineData("npm test; git status", true)]
    [InlineData("cp -r cfg ~; git diff", true)]
    [InlineData("./build.sh && git log", true)]
    [InlineData("git status; git remote -v; mkdir x", true)]
    [InlineData("git diff -- \"$(./x)\"", true)]
    [InlineData("cd sub; dotnet test; git status", true)]
    [InlineData("git status", false)]
    [InlineData("git remote -v", false)]
    [InlineData("git diff -- \"$FILE\"", false)]
    [InlineData("cd sub; git log | head -5", false)]
    [InlineData("echo git; git status", false)]
    [InlineData("{ git status; } > /tmp/x", false)]
    [InlineData("dotnet test tests/Hub", false)]
    [InlineData("npm test", false)]
    public void Where_gits_settings_cannot_be_pinned_only_reading_and_a_cd_may_stand_beside_it(string command, bool refused)
    {
        Evaluate(command).Outcome.ShouldBe(PermissionOutcome.Ask);
        PermissionEvaluation evaluation = Evaluate(command, pinned: false);
        (evaluation.Outcome, evaluation.Rule == PermissionRules.GitUnsure).ShouldBe(refused ? (PermissionOutcome.Deny, true) : (PermissionOutcome.Ask, false));
    }

    /// <summary>AC-10, both ways: real bash, and a stand-in for git and the forges that says what it was asked for.</summary>
    [Fact]
    public void Real_bash_asks_git_only_for_what_the_guard_read()
    {
        Prepare();
        foreach (TheoryDataRow<string, string[]> row in Freed)
        {
            (string command, string[] asked) = row.Data;
            Asked(command.Replace("/tmp/saffron-git-list-test", _folder.Root, StringComparison.Ordinal)).ShouldBe(asked, command);
        }

        foreach (string command in GitGuardTests.FreedInAList.Select(row => row.Data))
        {
            Asked(command).ShouldAllBe(subcommand => subcommand == "status" || subcommand == "log" || subcommand == "diff" || subcommand == "--version");
        }
    }

    [Theory]
    [InlineData("echo 'git push' | sh", "push")]
    [InlineData("echo 'git push' > x.sh; sh x.sh", "push")]
    [InlineData("echo 'git push' | tee x.sh && sh x.sh", "push")]
    [InlineData("echo push | xargs git", "push")]
    [InlineData("env git push; ls", "push")]
    [InlineData("find . -name a.txt -exec git push ';'", "push")]
    [InlineData("cat > x.sh <<'EOF'\ngit push\nEOF\nsh x.sh", "push")]
    [InlineData("cd sub; g'i't status", "status")]
    [InlineData("{ git push; } > /dev/null", "push")]
    public void Real_bash_shows_why_the_others_stay_refused(string command, string asked)
    {
        Prepare();
        GitGuard.Check(command).ShouldBe(GitGuardVerdict.Unsure);

        Asked(command).ShouldBe([asked]);
    }

    public void Dispose() => _folder.Dispose();

    private PermissionEvaluation Evaluate(string command, IReadOnlyCollection<ThreadAllowance>? allowances = null, bool pinned = true) => PermissionEngine.Evaluate(
        new PermissionRequest("c1", "Bash", ToolEffect.Runs, command, "{}", ToolVerdict.Allowed, command, null, PermissionFlags.None), Granted, [],
        folders: new CommandFolders(_folder.Repository, _folder.Repository), allowances: allowances, systemProgram: static _ => true, gitSettingsPinned: pinned);

    private void Prepare()
    {
        string programs = Path.Combine(_folder.Root, "programs");
        _ = Directory.CreateDirectory(programs);
        foreach (string folder in (string[])["sub", "x", "docs", "src/hub", "src/gh", "tests/Hub", "tests/hub"])
        {
            _ = Directory.CreateDirectory(Path.Combine(_folder.Repository, folder));
        }

        foreach (string name in (string[])["git", "gh", "hub", "glab"])
        {
            Program(name, "[ \"$1\" = --no-pager ] && shift; echo \"$1\" >> \"$HOME/asked\"");
        }

        foreach (string name in (string[])["npm", "dotnet"])
        {
            Program(name, "exit 0");
        }

        void Program(string name, string does)
        {
            string path = Path.Combine(programs, name);
            File.WriteAllText(path, "#!/bin/sh\n" + does + "\n");
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>What real bash asked the stand-ins for as it ran <paramref name="command"/>, in order.</summary>
    private string[] Asked(string command)
    {
        string said = Path.Combine(_folder.Home, "asked");
        File.Delete(said);
        _ = _folder.Run("/bin/bash", ["-c", command], new Dictionary<string, string> { ["PATH"] = Path.Combine(_folder.Root, "programs") + ":/usr/bin:/bin" });
        return File.Exists(said) ? File.ReadAllLines(said) : [];
    }
}
