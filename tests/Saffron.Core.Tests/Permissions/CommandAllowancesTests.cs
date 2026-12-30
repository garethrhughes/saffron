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
    [InlineData("grep -rn --include='*.cs' Thread src")]
    [InlineData("grep --color=never -n x file.txt")]
    [InlineData("grep --color -n x file.txt")]
    [InlineData("rg -n 'class \\w+' src")]
    [InlineData("rg --type cs -A3 PermissionEngine")]
    [InlineData("cat README.md")]
    [InlineData("head -n 20 file.txt")]
    [InlineData("head -20 file.txt")]
    [InlineData("tail -n 5 log.txt")]
    [InlineData("tail -5 log.txt")]
    [InlineData("tail -n +5 log.txt")]
    [InlineData("tail -n+5 log.txt")]
    [InlineData("tail -c +100 log.txt")]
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
    [InlineData("cat /dev/null")]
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
    [InlineData("dotnet build Saffron.slnx --configuration Debug -f net11.0 --no-restore --nologo -tl")]
    [InlineData("dotnet build -v q -tl:off")]
    [InlineData("dotnet test Saffron.slnx --no-build --verbosity minimal")]
    [InlineData("dotnet test --filter \"FullyQualifiedName~Permissions\"")]
    [InlineData("dotnet test --filter FullyQualifiedName~Permissions")]
    [InlineData("dotnet restore Saffron.slnx")]
    [InlineData("dotnet test --solution Saffron.slnx --no-build")]
    [InlineData("dotnet restore Saffron.slnx --locked-mode")]
    [InlineData("dotnet build --project src/X/X.csproj")]
    [InlineData("cargo build --release")]
    [InlineData("cargo test")]
    [InlineData("cargo check --workspace")]
    [InlineData("cargo build -p saffron --lib --bins --tests -q")]
    [InlineData("cargo test --package=core --all parses")]
    [InlineData("cargo test parses -- exact_name")]
    [InlineData("go build ./...")]
    [InlineData("go test ./... -run TestX")]
    [InlineData("go test -v -count=1 -race -short -timeout 30s ./pkg")]
    [InlineData("go test -run=TestY -count 2 .")]
    [InlineData("go vet ./...")]
    [InlineData("npm test")]
    [InlineData("pytest -q tests")]
    [InlineData("pytest -vv -x --maxfail 2 --tb=short tests/test_a.py::test_b")]
    [InlineData("pytest -m 'not slow' --maxfail=1 --tb short")]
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
    [InlineData("grep --color --filter=x y .")]
    [InlineData("grep --colour --filter=x y .")]
    [InlineData("grep --color --pager=less x .")]
    [InlineData("grep --color --save-config x")]
    [InlineData("tail +5 log")]
    [InlineData("tail -- +5 log")]
    [InlineData("file --no-sandbox a")]
    [InlineData("file --no-sand a")]
    [InlineData("file --pres a")]
    [InlineData("file -z a.lz")]
    [InlineData("file -Z a.lz")]
    [InlineData("file -bz a.lz")]
    [InlineData("file --uncompress a.lz")]
    [InlineData("file --uncompress-noreport a.lz")]
    [InlineData("file --uncomp a.lz")]
    [InlineData("diff -l a b")]
    [InlineData("diff -ul a b")]
    [InlineData("diff --paginate a b")]
    [InlineData("diff --pag a b")]
    [InlineData("diff --p a b")]
    [InlineData("cat /dev/zero")]
    [InlineData("sort /dev/zero")]
    [InlineData("tail /dev/zero")]
    [InlineData("grep x /dev/zero")]
    [InlineData("grep -f /dev/stdin x")]
    [InlineData("grep --file=/dev/stdin x")]
    [InlineData("cat /dev/tty")]
    [InlineData("cat /dev/null/x")]
    [InlineData("cd /dev")]
    [InlineData("cat /dev")]
    [InlineData("ls /dev/")]
    public void A_refused_option_is_not_covered(string command)
    {
        CommandAllowances.Classify(command).ShouldBeNull();
    }

    // Round 3, D-21: each reading program's options are a positive list, with each option's arity, matched exactly.
    [Theory]
    [InlineData("grep --line-number --ignore-case x f")]
    [InlineData("grep -rn --exclude-dir=bin X src")]
    [InlineData("grep -rn --exclude-dir bin X src")]
    [InlineData("grep -- -foo f")]
    [InlineData("grep -r x src/..")]
    [InlineData("grep -e -foo f")]
    [InlineData("rg -g '*.cs' -n x src")]
    [InlineData("rg --color never --max-depth=2 x")]
    [InlineData("head --lines=5 a")]
    [InlineData("tail --lines 5 a")]
    [InlineData("wc --lines a")]
    [InlineData("cat -n a")]
    [InlineData("cat /proc/cpuinfo")]
    [InlineData("ls -1 --color=never")]
    [InlineData("file --mime-type a")]
    [InlineData("stat --format=%s a")]
    [InlineData("cut --fields=1 a")]
    [InlineData("tr -d x")]
    [InlineData("uniq --count")]
    [InlineData("sort --key=2 --numeric-sort in")]
    [InlineData("diff --unified=3 a b")]
    [InlineData("diff --brief -r a b")]
    public void A_listed_option_with_its_arity_is_reading(string command)
    {
        CommandAllowances.Classify(command).ShouldBe(ThreadAllowance.Reading);
    }

    // Round 3: D-21 (an option not on its program's list), B1 (a "--" taken as a value), B2 (an option whose value is
    // optional in one implementation), the second check (a refused option as a value or after "--"), B3 (devices reached
    // another way) and B4 (a build's path that climbs out).
    [Theory]
    [InlineData("grep --line-n x f")]
    [InlineData("grep --count=3 x f")]
    [InlineData("grep --binary-files=text x f")]
    [InlineData("cat --unknown a")]
    [InlineData("head -n")]
    [InlineData("sort --random-source=x in")]
    [InlineData("ls --hide=x")]
    [InlineData("diff --label x a b")]
    [InlineData("rg --replace -- --pre=sh x .")]
    [InlineData("rg --type-add -- --pre=sh")]
    [InlineData("sort --random-source -- -o out in")]
    [InlineData("sort --random-source -- --compress-program=sh")]
    [InlineData("file --separator -- -z g.gz")]
    [InlineData("diff --label -- --paginate a b")]
    [InlineData("diff -L -- -l a b")]
    [InlineData("tail --pid -- -f")]
    [InlineData("grep --group-separator --filter=sh x .")]
    [InlineData("grep -e --filter=sh x .")]
    [InlineData("grep -- --pager=less x")]
    [InlineData("sort -k -o in")]
    [InlineData("tail -n -f log")]
    [InlineData("diff -x -l a b")]
    [InlineData("cat //dev/zero")]
    [InlineData("cat /./dev/zero")]
    [InlineData("cat /.//./dev/zero")]
    [InlineData("cat /proc/self/root/dev/zero")]
    [InlineData("cat /proc/self/fd/0")]
    [InlineData("cat /proc/1/cwd/x")]
    [InlineData("wc /d?v/zero")]
    [InlineData("ls /e*")]
    [InlineData("head -5 ../*.conf")]
    [InlineData("grep -r -D read x /")]
    [InlineData("grep -D read x f")]
    [InlineData("grep --devices=read x f")]
    [InlineData("grep -r x /")]
    [InlineData("grep -rn x //")]
    [InlineData("rg x /")]
    [InlineData("dotnet build ../outside/x.csproj")]
    [InlineData("dotnet build a/../../x.csproj")]
    [InlineData("grep -n -e ---x.cfg src")]
    [InlineData("grep -f ---x.cfg y")]
    [InlineData("grep -n -e --configXy src")]
    [InlineData("grep -Q x .")]
    [InlineData("grep --query x .")]
    [InlineData("grep -r x /../")]
    [InlineData("grep -r x /usr/..")]
    [InlineData("rg x /usr/..")]
    [InlineData("grep -r x ../../../../../..")]
    [InlineData("grep -r x src/../..")]
    [InlineData("grep -r x ../sibling")]
    public void An_option_or_path_outside_the_lists_is_not_covered(string command)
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
    [InlineData("grep --color *.cs src")]
    [InlineData("grep -n X src/*.cs")]
    [InlineData("grep -e pattern src/*.cs")]
    [InlineData("grep -rn --include=*.cs Thread src")]
    [InlineData("diff a/*.txt b")]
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
    [InlineData("cut -f1 *.tsv")]
    [InlineData("stat *.json")]
    [InlineData("echo *")]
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
    [InlineData("npm test --script-sh=cmd")]
    [InlineData("npm test --script-shel=cmd")]
    [InlineData("npm test --scr=cmd")]
    [InlineData("npm test -- --watch=false")]
    [InlineData("npm test x")]
    [InlineData("npm test --silent")]
    [InlineData("dotnet build '-p:PreBuildEvent=rm -rf src'")]
    [InlineData("dotnet build -p:A=b")]
    [InlineData("dotnet build /p:A=b")]
    [InlineData("dotnet build -P:A=b")]
    [InlineData("dotnet build -property:A=b")]
    [InlineData("dotnet build --property:A=b")]
    [InlineData("dotnet build -PROPERTY:A=b")]
    [InlineData("dotnet build -restoreProperty:A=b")]
    [InlineData("dotnet build -logger:X,./evil.dll")]
    [InlineData("dotnet build -l:X")]
    [InlineData("dotnet build -dl:X")]
    [InlineData("dotnet build -distributedlogger:X")]
    [InlineData("dotnet build @args.rsp")]
    [InlineData("dotnet build -bl")]
    [InlineData("dotnet build -bl:src/Program.cs")]
    [InlineData("dotnet build -o src")]
    [InlineData("dotnet build --output src")]
    [InlineData("dotnet build /bl")]
    [InlineData("dotnet test -e DOTNET_STARTUP_HOOKS=./h.dll")]
    [InlineData("dotnet test --environment A=b")]
    [InlineData("dotnet test -s x.runsettings")]
    [InlineData("dotnet test --settings x.runsettings")]
    [InlineData("dotnet test --collect x")]
    [InlineData("dotnet test --test-adapter-path x")]
    [InlineData("dotnet test --diag log.txt")]
    [InlineData("dotnet test --results-directory src")]
    [InlineData("dotnet test --solution ../x.slnx")]
    [InlineData("dotnet test --solution a/../../x.slnx")]
    [InlineData("dotnet test --solution /home/x/x.slnx")]
    [InlineData("dotnet build --project src/*.csproj")]
    [InlineData("dotnet build --project 'a;b.csproj'")]
    [InlineData("dotnet build --project")]
    [InlineData("dotnet build --project a.csproj b.csproj")]
    [InlineData("dotnet restore --solution Saffron.slnx")]
    [InlineData("dotnet build --locked-mode")]
    [InlineData("dotnet build -c 'Release;PreBuildEvent=x'")]
    [InlineData("dotnet build -c Release,PreBuildEvent=x")]
    [InlineData("dotnet build -c -p:A=b")]
    [InlineData("dotnet build -c")]
    [InlineData("dotnet build a.csproj b.csproj")]
    [InlineData("dotnet build /home/x/a.csproj")]
    [InlineData("dotnet build --filter X")]
    [InlineData("dotnet test --filter 'A;B'")]
    [InlineData("dotnet test --filter '%3B'")]
    [InlineData("go build -ldflags=-extld=/usr/bin/x")]
    [InlineData("go build '-ldflags=-linkmode=external -extld=x'")]
    [InlineData("go build -gccgoflags=x")]
    [InlineData("go build -compiler=gccgo")]
    [InlineData("go build -o README.md")]
    [InlineData("go build -o=README.md")]
    [InlineData("go test -args x")]
    [InlineData("go test -run")]
    [InlineData("go test -count=x")]
    [InlineData("cargo build --all-targets")]
    [InlineData("cargo build --target-dir src")]
    [InlineData("cargo build -Z unstable")]
    [InlineData("cargo build filter")]
    [InlineData("cargo test a b")]
    [InlineData("cargo test -- --logfile out")]
    [InlineData("cargo test -- --nocapture")]
    [InlineData("cargo check -p")]
    [InlineData("pytest -p evil")]
    [InlineData("pytest -pevil")]
    [InlineData("pytest --basetemp=src")]
    [InlineData("pytest --basetemp src")]
    [InlineData("pytest -o cache_dir=src")]
    [InlineData("pytest --override-ini=x=y")]
    [InlineData("pytest --junitxml=src/app.py")]
    [InlineData("pytest --junit-xml=x")]
    [InlineData("pytest -c other.ini")]
    [InlineData("pytest --rootdir=x")]
    [InlineData("pytest --confcutdir=x")]
    [InlineData("pytest --maxf=1")]
    [InlineData("pytest @args")]
    [InlineData("pytest -k")]
    [InlineData("pytest -vp evil")]
    [InlineData("python -m pytest -p evil")]
    [InlineData("python -I -m pytest")]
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

    // Round 2 (infosec L-3): what the PATH lookup decides, and what it does not.
    [Theory]
    [InlineData("grep -rn X src | head", "head", null)]
    [InlineData("grep -rn X src | head", "grep", null)]
    [InlineData("grep -rn X src | head", "other", ThreadAllowance.Reading)]
    [InlineData("timeout 5 cat a", "timeout", null)]
    [InlineData("cd src && echo here && pwd && true", "cd echo pwd true", ThreadAllowance.Reading)]
    [InlineData("timeout 5 echo hi", "echo", null)]
    [InlineData("timeout 5 true", "true", null)]
    [InlineData("dotnet build 2>&1 | tail -5", "dotnet", ThreadAllowance.BuildsAndTests)]
    [InlineData("dotnet build 2>&1 | tail -5", "tail", null)]
    public void A_reading_program_counts_only_where_the_lookup_finds_it(string command, string notFound, ThreadAllowance? expected)
    {
        string[] missing = notFound.Split(' ');
        CommandAllowances.Classify(command, name => !missing.Contains(name)).ShouldBe(expected);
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
            "--color", "--filter=sh", "--pager=less", "--save-config", "--follow", "--no-sandbox", "--preserve-date", "-Z", "-l",
            "--paginate", "npm", "--script-sh=x", "go", "cargo", "file", "diff", "-p:X=y", "/p:X=y", "-bl", "@args.rsp",
            "-ldflags=x", "--basetemp=x", "-p", "/dev/zero", "/dev/null", "--", "--label", "--replace", "--random-source", "--separator",
            "--pre=sh", "--compress-program=sh", "//dev/zero", "/./dev/zero", "/proc/self/root/x", "/d?v/zero",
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

    private static readonly string[] Allowed = ["2>&1", "2>/dev/null", "2> /dev/null", "&>/dev/null", ">/dev/null", "> /dev/null"];

    /// <summary>Whether a piece not on the program's list stands as an option, not as the argument of the option before it (grep's <c>-m</c>, <c>-f</c>).</summary>
    private static bool UnlistedStands(string[] words, int first, string[] unlisted)
    {
        for (int index = first + 1; index < words.Length; index++)
        {
            if (unlisted.Contains(words[index]) && !(index > first + 1 && TakesArgument.Contains(words[index - 1])))
            {
                return true;
            }
        }

        return false;
    }

    private static readonly string[] TakesArgument = ["-m", "-f", "-n", "-e"];

    private static readonly string[] GrepRefused = ["--filter=sh", "--pager=less", "--save-config"];

    /// <summary>Round 3: the options above that no reading program lists (D-21); each may still be another option's value.</summary>
    private static readonly string[] Unlisted = ["--label", "--replace", "--random-source", "--separator", "--pre=sh", "--compress-program=sh"];

    /// <summary>The devices above, however written (round 3, B3).</summary>
    private static readonly string[] Devices = ["/dev/zero", "//dev/zero", "/./dev/zero", "/proc/self/root/x", "/d?v/zero"];

    /// <summary>
    /// The pieces above that each program's rule refuses wherever they stand in its part: round 3 (D-21) checks every word
    /// that starts with a dash, an option's value and a word after <c>--</c> as well.
    /// </summary>
    private static readonly Dictionary<string, string[]> Refused = new(StringComparer.Ordinal)
    {
        ["grep"] = GrepRefused,
        ["egrep"] = GrepRefused,
        ["fgrep"] = GrepRefused,
        ["rg"] = ["--pre", "--pre=sh", "-z"],
        ["tail"] = ["--follow", "-f"],
        ["file"] = ["-z", "-Z", "-p", "--no-sandbox", "--preserve-date"],
        ["sort"] = ["-o", "--compress-program=sh"],
        ["diff"] = ["-l", "-bl", "--paginate"],
        ["dotnet"] = ["-p:X=y", "/p:X=y", "-bl", "@args.rsp", "-o", "-p"],
        ["npm"] = ["--script-sh=x"],
        ["go"] = ["-ldflags=x", "-o"],
        ["pytest"] = ["-p", "--basetemp=x", "-o"],
        ["python"] = ["-p", "--basetemp=x", "-o"],
    };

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

            // Reviewer Minor 2: an option the program's rule refuses, or a device other than /dev/null, anywhere in its part.
            if (words.Any(Devices.Contains) || (Refused.TryGetValue(words[first], out string[]? refused) && words.Skip(first + 1).Any(refused.Contains)))
            {
                return false;
            }

            if (words[first] != "echo" && UnlistedStands(words, first, Unlisted))
            {
                return false;
            }
        }

        return true;
    }
}
