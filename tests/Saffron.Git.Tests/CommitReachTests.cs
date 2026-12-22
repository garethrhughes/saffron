using System.Text;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Issue #47 (infosec over feature 0035, R-086): the commit runs the user's signing program and filters as the user, so what the push
/// refuses the commit refuses too: a program, or a configuration file, inside the work tree, which an agent can write. The user's own
/// signing program, git-lfs and git-crypt, outside the tree, still run: each is a stand-in here.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class CommitReachTests : IDisposable
{
    private const string Pointer = "stand-in pointer\n";

    private readonly GitSandbox _sandbox = new();

    public CommitReachTests() =>
        File.WriteAllText(UserConfigFile, "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Token => GitSandbox.Token;

    private string UserConfigFile => Path.Combine(_sandbox.Home, ".gitconfig");

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), Branch: null);

    private string Head(string repository) => _sandbox.Git(repository, "rev-parse", "HEAD").Trim();

    private string Changed()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "a.dat"), "one\n");
        return repository;
    }

    private static Task<GitCommitOutcome> CommitAsync(GitTool tool, string repository, params string[] paths) => tool.CommitAsync(
        Checkout(repository), [.. paths.Select(path => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(path))], "Change", new CommitOptions(RunHooks: false), Token);

    /// <summary>The commit refused with <paramref name="code"/>: no commit, nothing staged, no program run.</summary>
    private async Task RefusedAsync(string repository, string code)
    {
        string before = Head(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await CommitAsync(tool, repository, "a.dat");

        GitCommitRefused refused = outcome.ShouldBeOfType<GitCommitRefused>();
        (refused.Code, refused.Reason, refused.Setting is not null).ShouldBe((code, null, code == CommitCodes.ProgramInTree));
        (Head(repository), _sandbox.Git(repository, "diff", "--cached", "--name-only"), string.Join(',', _sandbox.MarkersLeft())).ShouldBe((before, "", ""));
    }

    [Theory]
    [InlineData("[gpg]\n\tprogram = PROGRAM\n")]
    [InlineData("[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tprogram = PROGRAM\n[user]\n\tsigningKey = key::ssh-ed25519 AAAA\n")]
    [InlineData("[gpg]\n\tformat = ssh\n[gpg \"ssh\"]\n\tdefaultKeyCommand = PROGRAM\n")]
    public async Task A_signing_program_in_the_tree_refuses_a_signed_commit(string signing)
    {
        string repository = Changed();
        string program = _sandbox.MarkerScript("signer", Path.Combine(repository, "tools", "sign.sh"));
        File.AppendAllText(UserConfigFile, "[commit]\n\tgpgSign = true\n" + signing.Replace("PROGRAM", program, StringComparison.Ordinal));

        await RefusedAsync(repository, CommitCodes.ProgramInTree);
    }

    [Theory]
    [InlineData("clean")]
    [InlineData("smudge")]
    [InlineData("process")]
    public async Task A_filter_of_the_users_whose_program_is_in_the_tree_refuses_the_commit(string variable)
    {
        string repository = Changed();
        _sandbox.MarkerScript("filter-tree", Path.Combine(repository, "tools", "filter.sh"));
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        File.AppendAllText(UserConfigFile, $"[filter \"mine\"]\n\t{variable} = ./tools/filter.sh %f\n");

        await RefusedAsync(repository, CommitCodes.ProgramInTree);
    }

    [Theory]
    [InlineData("/usr/bin/python3 -m tidy")]
    [InlineData("python3 -c 'import tidy'")]
    public async Task A_filter_python_takes_from_the_folder_it_runs_in_refuses_the_commit(string clean)
    {
        // Python puts the folder it runs in, the tree's top, first on its import path for -m and -c.
        string repository = Changed();
        PlantModule(repository);
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        _sandbox.Git(repository, "config", "--global", "filter.mine.clean", clean);

        await RefusedAsync(repository, CommitCodes.ProgramInTree);
    }

    [Theory]
    [InlineData("-P")]
    [InlineData("-I")]
    public async Task A_filter_python_does_not_take_from_there_never_loads_the_trees_module(string isolated)
    {
        // `tokenize` is in the standard library, and reads what it is given: an agent's module of that name is not loaded.
        string repository = Changed();
        PlantModule(repository, "tokenize.py");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        _sandbox.Git(repository, "config", "--global", "filter.mine.clean", $"/usr/bin/python3 {isolated} -m tokenize");
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBeEmpty();
        _sandbox.Git(repository, "cat-file", "blob", "HEAD:a.dat").ShouldContain("ENDMARKER");
    }

    [Fact]
    public async Task A_filter_wrapped_in_a_script_of_the_users_own_loads_no_module_from_the_tree_either()
    {
        // The words do not say python, so nothing is refused: PYTHONSAFEPATH, which git's children are given, keeps the folder out.
        string repository = Changed();
        PlantModule(repository, "tokenize.py");
        string wrapper = _sandbox.Combine("bin", "tidy");
        Directory.CreateDirectory(Path.GetDirectoryName(wrapper)!);
        GitSandbox.WriteExecutable(wrapper, "#!/bin/sh\nexec /usr/bin/python3 -m tokenize\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        _sandbox.Git(repository, "config", "--global", "filter.mine.clean", wrapper);
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_users_hooks_run_python_as_in_their_terminal()
    {
        // A project's hook may well be `python -m tools.check`: with the user's yes, it finds the project's own module.
        string repository = Changed();
        PlantModule(repository, "check.py");
        GitSandbox.WriteExecutable(Path.Combine(repository, ".git", "hooks", "pre-commit"), "#!/bin/sh\nexec /usr/bin/python3 -m check < /dev/null\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.CommitAsync(Checkout(repository), [Encoding.UTF8.GetBytes("a.dat")], "Change", new CommitOptions(RunHooks: true), Token)).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBe(["module"]);
    }

    /// <summary>A Python module at the tree's top that leaves a marker when it is loaded, then copies its input.</summary>
    private void PlantModule(string repository, string name = "tidy.py")
    {
        Assert.SkipUnless(File.Exists("/usr/bin/python3"), "python3 is not here.");
        string marker = _sandbox.MarkerScript("module");
        File.WriteAllText(Path.Combine(repository, name), $"import subprocess, sys\nsubprocess.run([\"{marker}\"], stdin=subprocess.DEVNULL)\nsys.stdout.write(sys.stdin.read())\n");
    }

    [Fact]
    public async Task A_filter_that_is_one_sed_substitution_cleans_the_file_and_the_commit_goes()
    {
        string repository = Changed();
        File.WriteAllText(Path.Combine(repository, "a.dat"), "secret one\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        _sandbox.Git(repository, "config", "--global", "filter.mine.clean", "sed 's/secret/hidden/g'");
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.Git(repository, "cat-file", "blob", "HEAD:a.dat").ShouldBe("hidden one\n");
    }

    [Fact]
    public async Task A_refusal_for_a_program_names_its_setting_and_never_its_value()
    {
        string repository = Changed();
        _sandbox.Git(repository, "config", "--global", "credential.https://ada:pw@example.invalid.helper", "./hush/helper");
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitRefused refused = (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitRefused>();
        PushDestinationUnavailable unavailable = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationUnavailable>();

        refused.ShouldBe(new GitCommitRefused(CommitCodes.ProgramInTree, Reason: null) { Setting = "credential.https://example.invalid.helper" });
        unavailable.ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.ProgramInTree) { Setting = "credential.https://example.invalid.helper" });
        _sandbox.Logger.Lines.ShouldContain(line => line.Text.Contains("credential.https://example.invalid.helper", StringComparison.Ordinal));
        _sandbox.Logger.Lines.ShouldAllBe(line => !line.Text.Contains("hush", StringComparison.Ordinal) && !line.Text.Contains("pw", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_filter_from_a_file_of_the_tree_the_user_includes_refuses_the_commit_and_says_the_configuration_is_there()
    {
        // The program itself is outside: an agent need only name it in the included file, and pick it in .gitattributes.
        string repository = Changed();
        File.WriteAllText(Path.Combine(repository, "team.gitconfig"), $"[filter \"mine\"]\n\tclean = {_sandbox.MarkerScript("filter-outside")}\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        File.AppendAllText(UserConfigFile, $"[include]\n\tpath = {Path.Combine(repository, "team.gitconfig")}\n");

        await RefusedAsync(repository, CommitCodes.ConfigurationInTree);
    }

    [Fact]
    public async Task A_project_that_is_the_home_folder_refuses_the_commit_and_the_push_for_the_configuration_in_it()
    {
        _sandbox.Git(_sandbox.Home, "init", "-q", "-b", "main");
        _sandbox.Git(_sandbox.Home, "commit", "-q", "--allow-empty", "-m", "first");
        _sandbox.Git(_sandbox.Home, "remote", "add", "origin", "https://example.invalid/a.git");
        File.WriteAllText(Path.Combine(_sandbox.Home, "a.dat"), "one\n");

        await RefusedAsync(_sandbox.Home, CommitCodes.ConfigurationInTree);
        GitTool tool = await _sandbox.ToolAsync();
        (await tool.ReadPushDestinationAsync(Checkout(_sandbox.Home), Token)).ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.ConfigurationInTree));
    }

    // The user's own, outside the tree.

    [Fact]
    public async Task A_signed_commit_with_the_users_own_program_is_made_and_signed()
    {
        string repository = Changed();
        string signer = _sandbox.Combine("bin", "gpg-stand-in");
        Directory.CreateDirectory(Path.GetDirectoryName(signer)!);
        GitSandbox.WriteExecutable(signer, "#!/bin/sh\ncat > /dev/null\nprintf '\\n[GNUPG:] SIG_CREATED D\\n' >&2\nprintf -- '-----BEGIN PGP SIGNATURE-----\\nstand-in\\n-----END PGP SIGNATURE-----\\n'\n");
        File.AppendAllText(UserConfigFile, $"[commit]\n\tgpgSign = true\n[gpg]\n\tprogram = {signer}\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.Git(repository, "cat-file", "commit", "HEAD").ShouldContain("gpgsig -----BEGIN PGP SIGNATURE-----");
    }

    [Theory]
    [InlineData("git-lfs", "git-lfs clean -- %f", "git-lfs smudge -- %f")]
    [InlineData("git-crypt", "\"git-crypt\" clean --key-name=clean", "\"git-crypt\" smudge --key-name=clean")]
    [InlineData("git-crypt", "\"BIN/git-crypt\" clean", "\"BIN/git-crypt\" smudge")]
    public async Task Git_lfs_and_git_crypt_of_the_users_run_even_with_a_file_named_as_their_subcommand(string program, string clean, string smudge)
    {
        string repository = Changed();
        string bin = _sandbox.Combine("tools");
        Directory.CreateDirectory(bin);
        GitSandbox.WriteExecutable(Path.Combine(bin, program), "#!/bin/sh\ncat > /dev/null\nprintf 'stand-in pointer\\n'\n");
        // A project's own cleaning script, say: an argument of git-lfs, never a file it opens.
        File.WriteAllText(Path.Combine(repository, "clean"), "#!/bin/sh\n");
        File.WriteAllText(Path.Combine(repository, "smudge"), "#!/bin/sh\n");
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=big\n");
        _sandbox.Git(repository, "config", "--global", "filter.big.clean", clean.Replace("BIN", bin, StringComparison.Ordinal));
        _sandbox.Git(repository, "config", "--global", "filter.big.smudge", smudge.Replace("BIN", bin, StringComparison.Ordinal));
        _sandbox.Git(repository, "config", "--global", "filter.big.required", "true");
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = bin + ":" + _sandbox.PathValue, ["HOME"] = _sandbox.Home },
        });

        (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitMade>();

        _sandbox.Git(repository, "cat-file", "blob", "HEAD:a.dat").ShouldBe(Pointer);
    }

    [Theory]
    [InlineData("git-lfs filter-process", false)]
    [InlineData("git-lfs smudge --skip -- %f", false)]
    [InlineData("/usr/bin/git-lfs clean -- %f", false)]
    // One substitution by sed names no file, though it has slashes in it.
    [InlineData("sed s/a/b/", false)]
    [InlineData("sed -e s/a/b/", false)]
    [InlineData("sed -E 's/[0-9]+ */N/g'", false)]
    [InlineData("/usr/bin/sed -u -r \"s/a\\/b/c d/2I\"", false)]
    [InlineData("sed -Ee 's|/home/ada|~|g'", false)]
    [InlineData("sed 's/; npx /x/'", false)]
    [InlineData("TREE/bin/sed s/a/b/", true)]
    [InlineData("./sed s/a/b/", true)]
    [InlineData("sed s/a/b/w", true)]
    [InlineData("sed 's/a/b/w out/x'", true)]
    [InlineData("sed s/a/b/e", true)]
    [InlineData("sed 's/a/b/;s/c/d/w x/y'", true)]
    [InlineData("sed s/a/b/ x/y", true)]
    [InlineData("sed s/a/b/ clean", true)]
    [InlineData("sed -e s/a/b/ -e s/c/d/", true)]
    [InlineData("sed -f x/y.sed", true)]
    [InlineData("sed 's/%f/x/'", true)]
    [InlineData("sed s/a/%f/", true)]
    [InlineData("sed 's/%%f/x/'", true)]
    [InlineData("sed 's/one/%f/'", true)]
    [InlineData("sed s/one/%f/", true)]
    [InlineData("sed s/%/x/", true)]
    [InlineData("sh -c 'tidy %f'", true)]
    [InlineData("sh -c \"tidy '%f'\"", true)]
    [InlineData("tidy \"%f\"", true)]
    [InlineData("tidy --name=\\%f", true)]
    [InlineData("sh -c %f", true)]
    [InlineData("eval tidy %f", true)]
    [InlineData("%f", true)]
    [InlineData("./%f x", true)]
    [InlineData("timeout 5 %f", true)]
    [InlineData("env A=1 %f", true)]
    [InlineData("nice -n 5 %f", true)]
    [InlineData("cat x | %f", true)]
    [InlineData("sh %f", true)]
    [InlineData("sh -e %f", true)]
    [InlineData("bash -o pipefail %f", true)]
    [InlineData("/bin/sh < %f", true)]
    [InlineData(". %f", true)]
    [InlineData("source %f", true)]
    [InlineData("sh -c -- %f", true)]
    [InlineData("bash -c -x %f", true)]
    [InlineData("sh -xc %f", true)]
    [InlineData("perl -e %f", true)]
    [InlineData("perl -pe %f", true)]
    [InlineData("perl -E %f", true)]
    [InlineData("perl -e 1 -e %f", true)]
    [InlineData("perl -e -- %f", true)]
    [InlineData("perl %f", true)]
    [InlineData("ruby -e %f", true)]
    [InlineData("ruby -E UTF-8 %f", true)]
    [InlineData("node -e %f", true)]
    [InlineData("node -p -- %f", true)]
    [InlineData("node --eval=%f", true)]
    [InlineData("node -r %f /opt/a.js", true)]
    [InlineData("python3 -I -c %f", true)]
    [InlineData("python -I -W ignore -c %f", true)]
    [InlineData("python -E %f", true)]
    [InlineData("sudo python %f", true)]
    [InlineData("awk %f", true)]
    [InlineData("gawk -F : %f", true)]
    [InlineData("awk -f %f", true)]
    [InlineData("env -u A awk -F: %f", true)]
    [InlineData("tidy . %f", false)]
    [InlineData("tidy < %f", false)]
    [InlineData("< %f tidy", false)]
    [InlineData("tidy -c %f", true)]
    [InlineData("nbstripout --mode python %f", false)]
    [InlineData("sh -c 'tidy \"$1\"' sh %f", false)]
    [InlineData("sh /opt/a.sh %f", false)]
    [InlineData("bash -e -o pipefail /opt/a.sh -x %f", false)]
    [InlineData("perl -pe s,a,b, %f", false)]
    [InlineData("perl -i.bak -lane 1 -- %f", false)]
    [InlineData("ruby -E UTF-8 /opt/a.rb %f", false)]
    [InlineData("node -r /opt/s.js /opt/a.js -e %f", false)]
    [InlineData("python -u /opt/tidy.py -x %f", false)]
    [InlineData("python -I -m tidy %f", false)]
    [InlineData("awk -v name=%f 1", false)]
    [InlineData("awk -F: '{print $1}' %f", false)]
    [InlineData("awk -f /opt/a.awk %f", false)]
    [InlineData("tidy 2>&1 %f", false)]
    [InlineData("tidy --name=%f 'a b' -- %f", false)]
    [InlineData("sh -c 'tidy \"$1\"' _ %f", false)]
    [InlineData("tidy it\\'s %f", false)]
    [InlineData("sed -i s/a/b/", true)]
    [InlineData("sed -n s/a/b/", true)]
    [InlineData("sed \"s/a/$(cat x/y)/\"", true)]
    [InlineData("sed \"s/a/`cat x/y`/\"", true)]
    [InlineData("sed \"s/a\\\\\\/b/w x/g\"", true)]
    [InlineData("sed s/a*/b/", true)]
    [InlineData("sed s/a/b/;sh clean", true)]
    [InlineData("sed s/a/b/\nsh clean", true)]
    [InlineData("perl -pe s/a/b/", true)]
    [InlineData("sh clean", true)]
    [InlineData("git-lfs clean; sh clean", true)]
    [InlineData("git-lfs clean\nsh clean", true)]
    [InlineData("./git-lfs clean -- %f", true)]
    [InlineData("TREE/bin/git-crypt clean", true)]
    [InlineData("git-lfs clean ./x", true)]
    [InlineData("not-git-lfs clean", true)]
    public void A_filters_program_reaches_the_tree_by_what_it_runs_and_not_by_the_word_clean(string command, bool reaches)
    {
        string repository = Changed();
        File.WriteAllText(Path.Combine(repository, "clean"), "#!/bin/sh\n");

        TreeReach found = GitTool.ConfigReachesTree(
            [new ConfigEntry("global", "file:" + UserConfigFile, "filter.lfs.clean", command.Replace("TREE", repository, StringComparison.Ordinal))], AgentTrees.Of(Checkout(repository)));

        found.ShouldBe(reaches ? TreeReach.Program : TreeReach.None);
    }

    [Theory]
    [InlineData("filter.x.clean", "\"/home/ada/my venv/bin/python3\" -m nbstripout", true)]
    [InlineData("filter.x.clean", "python3.12 -um nbstripout", true)]
    [InlineData("filter.x.clean", "python -W ignore -mnbstripout", true)]
    [InlineData("filter.x.clean", "env A=1 pypy3 -c 'import x'", true)]
    [InlineData("filter.x.clean", "sh -c 'python -m x'", true)]
    [InlineData("filter.x.clean", "python -E -m x", true)]
    [InlineData("filter.x.clean", "python -", true)]
    [InlineData("filter.x.clean", "python -P -m nbstripout", false)]
    [InlineData("filter.x.clean", "python -Im nbstripout", false)]
    [InlineData("filter.x.clean", "python -u /opt/tidy.py -m x", false)]
    [InlineData("filter.x.clean", "nbstripout --mode python", false)]
    [InlineData("filter.x.clean", "node -r evil /opt/a.js", true)]
    [InlineData("filter.x.clean", "node --require=evil /opt/a.js", true)]
    [InlineData("filter.x.clean", "node -e 'require(\"evil\")'", true)]
    [InlineData("filter.x.clean", "node -r /opt/safe.js /opt/a.js", false)]
    [InlineData("filter.x.clean", "node /opt/a.js -r evil", false)]
    [InlineData("filter.x.clean", "perl -I. -MX -pe 1", true)]
    [InlineData("filter.x.clean", "perl -I lib /opt/a.pl", true)]
    [InlineData("filter.x.clean", "perl -Mlib=lib /opt/a.pl", true)]
    [InlineData("filter.x.clean", "perl -pe s,a,b,", false)]
    [InlineData("filter.x.clean", "ruby -Ilib -rx /opt/a.rb", true)]
    [InlineData("filter.x.clean", "ruby -rjson -e 1", false)]
    [InlineData("filter.x.clean", "PYTHONPATH=. tidy", true)]
    [InlineData("filter.x.clean", "PATH=node_modules/.bin:$PATH prettier", true)]
    [InlineData("filter.x.clean", "npx prettier --stdin-filepath x", true)]
    [InlineData("filter.x.clean", "LC_ALL=C exec yarn -s fmt", true)]
    [InlineData("filter.x.clean", "tee | bundle exec rubocop", true)]
    [InlineData("filter.x.clean", "tidy --path=/opt/a:TREE/b", true)]
    [InlineData("filter.x.clean", "tidy --path=/opt/a,TREE/b", true)]
    [InlineData("filter.x.clean", "tidy \"--path=/opt/a;TREE/b\"", true)]
    [InlineData("filter.x.clean", "tidy -cp /opt/a:TREE/b", true)]
    [InlineData("filter.x.clean", "tidy --path=/opt/a:/opt/b,/opt/c", false)]
    [InlineData("filter.x.clean", "HOME=. tidy", true)]
    [InlineData("filter.x.clean", "HOME=/home/ada tidy", false)]
    [InlineData("filter.x.clean", "env HOME=conf tidy", true)]
    [InlineData("filter.x.clean", "XDG_CONFIG_HOME=conf tidy", true)]
    [InlineData("filter.x.clean", "GNUPGHOME=keys tidy", true)]
    [InlineData("filter.x.clean", "ENV=rc sh /opt/a.sh", true)]
    [InlineData("filter.x.clean", "GIT_CONFIG_SYSTEM=conf tidy", true)]
    [InlineData("filter.x.clean", "DOTNET_STARTUP_HOOKS=/opt/a.dll:b.dll tidy", true)]
    [InlineData("filter.x.clean", "LUA_PATH=?.lua tidy", true)]
    [InlineData("filter.x.clean", "LUA_PATH='/opt/?.lua;?.lua' tidy", true)]
    [InlineData("filter.x.clean", "LUA_PATH='/opt/?.lua' tidy", false)]
    [InlineData("filter.x.clean", "JDK_JAVA_OPTIONS=-javaagent:a.jar tidy", true)]
    [InlineData("filter.x.clean", "JDK_JAVA_OPTIONS='-Xmx1g -cp /opt/a:lib' tidy", true)]
    [InlineData("filter.x.clean", "JDK_JAVA_OPTIONS=@opts tidy", true)]
    [InlineData("filter.x.clean", "JDK_JAVA_OPTIONS=-Xmx1g tidy", false)]
    [InlineData("filter.x.clean", "GIT_SSH=tools/ssh tidy", true)]
    [InlineData("filter.x.clean", "GIT_SSH=ssh tidy", false)]
    [InlineData("filter.x.clean", "GIT_SSH_COMMAND='python -m x' tidy", true)]
    [InlineData("filter.x.clean", "GIT_SSH_COMMAND='ssh -i /home/ada/key' tidy", false)]
    [InlineData("filter.x.clean", "tidy --with npx", false)]
    [InlineData("credential.helper", "!python3 -m helper", true)]
    [InlineData("credential.helper", "!gh auth git-credential", false)]
    [InlineData("credential.helper", "cache --timeout=3600", false)]
    [InlineData("credential.helper", "!make creds", true)]
    [InlineData("credential.helper", "make", false)]
    [InlineData("core.sshCommand", "ssh -i /home/ada/key -m x", false)]
    [InlineData("gpg.program", "/home/ada/bin/gpg", false)]
    public void A_program_that_takes_its_code_from_the_folder_it_runs_in_reaches_the_tree(string key, string command, bool reaches)
    {
        string repository = Changed();

        TreeReach found = GitTool.ConfigReachesTree([new ConfigEntry("global", "file:" + UserConfigFile, key, command.Replace("TREE", repository, StringComparison.Ordinal))], AgentTrees.Of(Checkout(repository)));

        found.ShouldBe(reaches ? TreeReach.Program : TreeReach.None);
    }

    // The nit: where the push goes, looked at again.

    [Theory]
    [InlineData("https://other.invalid/a/b.git")]
    [InlineData("https://host.invalid/other/b.git")]
    public async Task A_push_whose_address_changed_since_the_destination_was_read_is_refused_before_git_runs(string changed)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://host.invalid/a/b.git");
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        PushDestination destination = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        _sandbox.Git(repository, "config", "remote.origin.pushurl", changed);

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), destination, new PushOptions(RunHooks: false), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.DestinationChanged, Reason: null));
        started.ShouldNotContain("push");
    }

    [Theory]
    [InlineData("host")]
    [InlineData("folder")]
    [InlineData("several")]
    [InlineData("address")]
    public async Task Each_part_of_where_a_push_goes_is_compared_alone(string part)
    {
        string repository = _sandbox.Repository();
        _sandbox.Git(repository, "remote", "add", "origin", "https://host.invalid/a/b.git");
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        PushDestination now = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationFound>().Destination;
        PushDestination shown = part switch
        {
            "host" => now with { Host = "other.invalid" },
            "folder" => now with { LocalFolder = true },
            "several" => now with { SeveralPushUrls = true },
            _ => now with { Address = null },
        };

        GitPushOutcome outcome = await tool.PushAsync(Checkout(repository), shown, new PushOptions(RunHooks: false), Token);

        outcome.ShouldBe(new GitPushRefused(PushCodes.DestinationChanged, Reason: null));
        started.ShouldNotContain("push");
    }
}
