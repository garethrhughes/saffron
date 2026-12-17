using Saffron.Contracts.Threads;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0031, AC-1 and AC-2 (ADR 0072, points 2 to 4): the classifier that says which thread allowance covers a command.
/// It parses the command, accepts only the forms its tables list, and returns none for anything else.
/// </summary>
public sealed class CommandAllowancesTests
{
    // AC-1: one case per row of the brief's table of reading programs, alone.
    [Theory]
    [InlineData("grep -rn TODO src")]
    [InlineData("egrep -i 'a|b' file.txt")]
    [InlineData("fgrep -c needle notes.md")]
    [InlineData("grep -rn --include=*.cs Thread src")]
    [InlineData("grep -e pattern src/*.cs")]
    [InlineData("rg -n 'class \\w+' src")]
    [InlineData("rg --type cs -A3 PermissionEngine")]
    [InlineData("cat README.md")]
    [InlineData("head -n 20 file.txt")]
    [InlineData("head -20 file.txt")]
    [InlineData("tail -n 5 log.txt")]
    [InlineData("tail -5 log.txt")]
    [InlineData("wc -l src/a.cs src/b.cs")]
    [InlineData("ls -la")]
    [InlineData("stat -c '%s %n' file.txt")]
    [InlineData("pwd")]
    [InlineData("true")]
    [InlineData("echo done")]
    [InlineData("file -b image.png")]
    [InlineData("find . -name '*.cs' -type f")]
    [InlineData("find src tests -maxdepth 2 -name '*.csproj' -print")]
    [InlineData("find . -path ./bin -prune -o -name '*.md' -print0")]
    [InlineData("find . -newer a.txt -printf '%p\\n'")]
    [InlineData("find . -type d '(' -name bin -o -name obj ')' -ls")]
    [InlineData("sed -n '10,40p' file.cs")]
    [InlineData("sed -n '$p' file.cs")]
    [InlineData("sed -n -e '/^using/p' -e '5p' file.cs")]
    [InlineData("sed -nE '/a|b/,+3p;20p' file.cs")]
    [InlineData("sort -u names.txt")]
    [InlineData("sort -t: -k2,2n data.txt")]
    [InlineData("uniq -c sorted.txt")]
    [InlineData("uniq")]
    [InlineData("cut -d: -f1 data.txt")]
    [InlineData("tr a-z A-Z")]
    [InlineData("diff -u a.txt b.txt")]
    [InlineData("diff --to-file=b.txt a.txt")]
    [InlineData("which dotnet")]
    [InlineData("cd src")]
    public void A_reading_form_of_the_table_is_reading(string command)
    {
        CommandAllowances.Classify(command).ShouldBe(ThreadAllowance.Reading);
    }

    // AC-1: each build or test form of the brief, alone.
    [Theory]
    [InlineData("dotnet build")]
    [InlineData("dotnet build src/Saffron.Core -c Release")]
    [InlineData("dotnet test --solution Saffron.slnx --no-build")]
    [InlineData("dotnet test --filter \"FullyQualifiedName~Permissions\"")]
    [InlineData("dotnet test --filter FullyQualifiedName~Permissions")]
    [InlineData("dotnet restore Saffron.slnx --locked-mode")]
    [InlineData("cargo build --release")]
    [InlineData("cargo test")]
    [InlineData("cargo check --all-targets")]
    [InlineData("go build ./...")]
    [InlineData("go test ./... -run TestX")]
    [InlineData("go vet ./...")]
    [InlineData("npm test")]
    [InlineData("npm test -- --watch=false")]
    [InlineData("pytest -q tests")]
    [InlineData("python -m pytest -k slow")]
    [InlineData("python3 -m pytest")]
    public void A_build_or_test_form_is_builds_and_tests(string command)
    {
        CommandAllowances.Classify(command).ShouldBe(ThreadAllowance.BuildsAndTests);
    }

    // AC-1: joined, piped, redirected and under timeout.
    [Theory]
    [InlineData("grep -rn X src | head -20", ThreadAllowance.Reading)]
    [InlineData("sed -n '10,40p' file", ThreadAllowance.Reading)]
    [InlineData("ls dir/*.cs", ThreadAllowance.Reading)]
    [InlineData("dotnet build path 2>&1 | tail -5", ThreadAllowance.BuildsAndTests)]
    [InlineData("cat a.txt; cat b.txt", ThreadAllowance.Reading)]
    [InlineData("cd src && grep -rn X .", ThreadAllowance.Reading)]
    [InlineData("ls missing || echo none", ThreadAllowance.Reading)]
    [InlineData("grep -rn X src 2>/dev/null | sort | uniq -c | sort -rn | head", ThreadAllowance.Reading)]
    [InlineData("ls >/dev/null", ThreadAllowance.Reading)]
    [InlineData("ls &>/dev/null && echo yes", ThreadAllowance.Reading)]
    [InlineData("timeout 60 dotnet test 2>&1 | tail -20", ThreadAllowance.BuildsAndTests)]
    [InlineData("timeout 5s grep -rn X .", ThreadAllowance.Reading)]
    [InlineData("dotnet build && echo built", ThreadAllowance.BuildsAndTests)]
    [InlineData("dotnet test; echo $?", null)]
    [InlineData("ls -la\n", ThreadAllowance.Reading)]
    public void A_joined_command_takes_the_allowance_of_its_parts(string command, ThreadAllowance? expected)
    {
        CommandAllowances.Classify(command).ShouldBe(expected);
    }

    // AC-2: every construct of "Not allowed anywhere".
    [Theory]
    [InlineData("cat $HOME/x")]
    [InlineData("cat ${HOME}")]
    [InlineData("echo \"$PATH\"")]
    [InlineData("cat `ls`")]
    [InlineData("cat $(ls)")]
    [InlineData("diff <(ls a) <(ls b)")]
    [InlineData("tee >(cat)")]
    [InlineData("A=b ls")]
    [InlineData("export A=b")]
    [InlineData("cat <<EOF")]
    [InlineData("cat <<< text")]
    [InlineData("(ls)")]
    [InlineData("{ ls; }")]
    [InlineData("ls &")]
    [InlineData("! ls")]
    [InlineData("[[ -f a ]]")]
    [InlineData("[ -f a ]")]
    [InlineData("ls > out.txt")]
    [InlineData("ls >> out.txt")]
    [InlineData("ls 2>err.txt")]
    [InlineData("ls 1>/dev/null")]
    [InlineData("ls 3>&1")]
    [InlineData("cat < in.txt")]
    [InlineData("ls |& cat")]
    [InlineData("./run.sh")]
    [InlineData("/usr/bin/cat a")]
    [InlineData("bin/grep x")]
    [InlineData("eval ls")]
    [InlineData("exec ls")]
    [InlineData("source x")]
    [InlineData(". x")]
    [InlineData("sudo ls")]
    [InlineData("env ls")]
    [InlineData("xargs cat")]
    [InlineData("ls | xargs cat")]
    [InlineData("command ls")]
    [InlineData("builtin echo x")]
    [InlineData("nohup ls")]
    [InlineData("ls\nrm -rf x")]
    [InlineData("ls\r")]
    [InlineData("cat a\\ b")]
    [InlineData("echo \"a\\b\"")]
    [InlineData("echo \"wow!\"")]
    [InlineData("cat ~/x")]
    [InlineData("grep --include=~/x y .")]
    [InlineData("ls # comment")]
    [InlineData("echo {a,b}")]
    [InlineData("ls ;; ls")]
    [InlineData("ls ; ")]
    [InlineData("| ls")]
    [InlineData("ls |")]
    [InlineData("ls && && ls")]
    [InlineData("'ls'")]
    [InlineData("cat 'unclosed")]
    [InlineData("cat \"unclosed")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("cat a‮b")]
    [InlineData("cat a​b")]
    [InlineData("timeout -s KILL 5 ls")]
    [InlineData("timeout 5")]
    [InlineData("timeout x ls")]
    [InlineData("timeout 5 timeout 5 ls")]
    public void A_construct_that_is_not_allowed_anywhere_is_not_covered(string command)
    {
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    // AC-2: each refused option in the table, including GNU long-option abbreviations and short clusters.
    [Theory]
    [InlineData("rg --pre cat x")]
    [InlineData("rg --pre=cat x")]
    [InlineData("rg --pre-glob '*.gz' x")]
    [InlineData("rg -z x")]
    [InlineData("rg -nz x")]
    [InlineData("rg --search-zip x")]
    [InlineData("rg --hostname-bin=cmd x")]
    [InlineData("tail -f log")]
    [InlineData("tail -F log")]
    [InlineData("tail --follow log")]
    [InlineData("tail --follow=name log")]
    [InlineData("tail --fol log")]
    [InlineData("tail -20f log")]
    [InlineData("tail +5f log")]
    [InlineData("file -C -m magic")]
    [InlineData("file --compile -m magic")]
    [InlineData("file -p a")]
    [InlineData("file --preserve-date a")]
    [InlineData("file -S a")]
    [InlineData("find . -exec rm {} ';'")]
    [InlineData("find . -exec rm '{}' ';'")]
    [InlineData("find . -execdir ls ';'")]
    [InlineData("find . -ok rm ';'")]
    [InlineData("find . -okdir rm ';'")]
    [InlineData("find . -delete")]
    [InlineData("find . -fprint out")]
    [InlineData("find . -fprint0 out")]
    [InlineData("find . -fprintf out '%p'")]
    [InlineData("find . -fls out")]
    [InlineData("find . -D tree")]
    [InlineData("find . -name x stray")]
    [InlineData("sed -i 's/a/b/' f")]
    [InlineData("sed -ni '1p' f")]
    [InlineData("sed --in-place '1p' f")]
    [InlineData("sed -n '1w out' f")]
    [InlineData("sed -n '1W out' f")]
    [InlineData("sed -n '1e ls' f")]
    [InlineData("sed -n '1r other' f")]
    [InlineData("sed -n '1R other' f")]
    [InlineData("sed -n 's/a/b/w out' f")]
    [InlineData("sed -n 's/a/b/e' f")]
    [InlineData("sed -n 's/a/b/p' f")]
    [InlineData("sed -n '1!p' f")]
    [InlineData("sed -n '1{p}' f")]
    [InlineData("sed -f script.sed f")]
    [InlineData("sed -n '' f")]
    [InlineData("sed -n '1p;;2p' f")]
    [InlineData("sed -n")]
    [InlineData("sort -o out in")]
    [InlineData("sort -ro out in")]
    [InlineData("sort -rnoout in")]
    [InlineData("sort --output=out in")]
    [InlineData("sort --out=out in")]
    [InlineData("sort --compress-program=gzip in")]
    [InlineData("sort --comp=gzip in")]
    [InlineData("sort -T /tmp in")]
    [InlineData("sort --temporary-directory=/tmp in")]
    [InlineData("uniq in out")]
    [InlineData("uniq -c in out")]
    [InlineData("which -x name")]
    [InlineData("which ./a")]
    [InlineData("cd -")]
    [InlineData("cd")]
    [InlineData("cd a b")]
    [InlineData("cd -P a")]
    [InlineData("grep --filter=sh x .")]
    [InlineData("grep --pager=less x .")]
    [InlineData("grep --save-config x")]
    [InlineData("grep --config=x y .")]
    public void A_refused_option_is_not_covered(string command)
    {
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    // AC-2 and D-3: a glob only in a glob-safe program's operands, and never in grep's pattern.
    [Theory]
    [InlineData("rg x src/*.cs")]
    [InlineData("file *.png")]
    [InlineData("find src -name *.cs")]
    [InlineData("sed -n 1p *.cs")]
    [InlineData("sort *.txt")]
    [InlineData("uniq *.txt")]
    [InlineData("tr '[:lower:]' [:upper:]")]
    [InlineData("which dot*")]
    [InlineData("cd sr*")]
    [InlineData("tail -5 *.log")]
    [InlineData("grep *.cs src")]
    [InlineData("grep -e *.cs src")]
    [InlineData("dotnet build *.csproj")]
    [InlineData("timeout 5* ls")]
    [InlineData("l? -la")]
    public void A_glob_outside_a_glob_safe_operand_is_not_covered(string command)
    {
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    [Theory]
    [InlineData("ls src/[ab]*.cs")]
    [InlineData("cat docs/*.md")]
    [InlineData("head -5 src/?.cs")]
    [InlineData("wc -l src/*.cs")]
    [InlineData("diff a/*.txt b")]
    [InlineData("cut -f1 *.tsv")]
    [InlineData("stat *.json")]
    [InlineData("echo *")]
    [InlineData("grep -n X src/*.cs")]
    public void A_glob_in_a_glob_safe_operand_is_reading(string command)
    {
        CommandAllowances.Classify(command).ShouldBe(ThreadAllowance.Reading);
    }

    // AC-2: programs not listed, git anywhere (D-1), a build anywhere but the first part (D-2).
    [Theory]
    [InlineData("rm -rf bin")]
    [InlineData("curl https://example.com")]
    [InlineData("tee out.txt")]
    [InlineData("awk '{print $1}' f")]
    [InlineData("python script.py")]
    [InlineData("python -m http.server")]
    [InlineData("python -c 'print(1)'")]
    [InlineData("node -e 1")]
    [InlineData("make")]
    [InlineData("npm install")]
    [InlineData("npm run build")]
    [InlineData("dotnet run")]
    [InlineData("dotnet tool run x")]
    [InlineData("dotnet")]
    [InlineData("cargo run")]
    [InlineData("go run .")]
    [InlineData("go generate ./...")]
    [InlineData("go test -exec cmd ./...")]
    [InlineData("go build -toolexec=cmd")]
    [InlineData("go vet -vettool=cmd")]
    [InlineData("cargo build --config 'target.x.runner=\"cmd\"'")]
    [InlineData("npm test --script-shell=cmd")]
    [InlineData("git status")]
    [InlineData("git log --oneline | head")]
    [InlineData("ls && git diff")]
    [InlineData("grep x . | git apply")]
    [InlineData("ls && dotnet build")]
    [InlineData("cat a | dotnet test")]
    [InlineData("dotnet build && dotnet test")]
    [InlineData("time ls")]
    [InlineData("if true; then ls; fi")]
    [InlineData("for f in a; do cat $f; done")]
    [InlineData("LS -la")]
    public void A_program_or_place_not_listed_is_not_covered(string command)
    {
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    // AC-2: random shell text never earns an allowance unless every part is a listed program and nothing in it expands or
    // redirects but the listed redirects. The oracle below splits the text without the classifier's parser; the generated
    // text has no quotes, so splitting on the operators is exact. A fixed seed: the same texts on every run.
    [Fact]
    public void Random_shell_text_is_covered_only_when_every_part_is_listed()
    {
        string[] pieces =
        [
            "ls", "cat", "grep", "sed", "find", "sort", "uniq", "tail", "head", "dotnet", "build", "test", "git", "rm", "sh", "bash",
            "curl", "python", "-m", "pytest", "timeout", "5", "-n", "-f", "-i", "-o", "-exec", "-delete", "--pre", "-z", "out",
            "src", "a.txt", "*", "?", "[a]", "'1p'", "'x y'", "|", "||", "&&", ";", "&", ">", ">>", "<", "2>&1", "2>/dev/null",
            ">/dev/null", "$", "$(", ")", "(", "`", "{", "}", "!", "~", "#", "\\", "=", "A=b", "\n", "./x", "/bin/ls", "xargs", "eval",
        ];
        Random random = new(31_072);
        int covered = 0;
        for (int run = 0; run < 20_000; run++)
        {
            int count = random.Next(1, 9);
            string text = string.Join(random.Next(4) == 0 ? string.Empty : " ", Enumerable.Range(0, count).Select(_ => pieces[random.Next(pieces.Length)]));
            if (CommandAllowances.Classify(text) is null)
            {
                continue;
            }

            covered++;
            EveryPartIsListed(text).ShouldBeTrue(text);
        }

        covered.ShouldBeGreaterThan(0);
    }

    private static readonly HashSet<string> Listed = new(StringComparer.Ordinal)
    {
        "grep", "egrep", "fgrep", "rg", "cat", "head", "tail", "wc", "ls", "stat", "pwd", "true", "echo", "file", "find", "sed", "sort",
        "uniq", "cut", "tr", "diff", "which", "cd", "dotnet", "cargo", "go", "npm", "pytest", "python", "python3",
    };

    private static readonly string[] Allowed = ["2>&1", "2>/dev/null", "&>/dev/null", ">/dev/null"];

    private static bool EveryPartIsListed(string text)
    {
        string body = text.TrimEnd(' ', '\t', '\n');
        if (body.IndexOfAny(['$', '`', '(', ')', '{', '}', '<', '!', '\\', '\n']) >= 0)
        {
            return false;
        }

        string stripped = body.Replace("'1p'", "q", StringComparison.Ordinal).Replace("'x y'", "q", StringComparison.Ordinal);
        foreach (string redirect in Allowed)
        {
            stripped = stripped.Replace(redirect, " ", StringComparison.Ordinal);
        }

        if (stripped.Contains('>', StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = stripped.Split(["&&", "||", "|", ";"], StringSplitOptions.None);
        foreach (string part in parts)
        {
            string[] words = part.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words.Any(word => word.Contains('&', StringComparison.Ordinal)))
            {
                return false;
            }

            int first = words[0] == "timeout" && words.Length > 1 ? 2 : 0;
            if (first >= words.Length || !Listed.Contains(words[first]))
            {
                return false;
            }
        }

        return true;
    }
}
