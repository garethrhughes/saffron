using System.Text;
using Saffron.Contracts.Commits;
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
    public async Task Staging_with_the_users_hooks_on_still_keeps_the_tree_from_python_in_a_filter()
    {
        string repository = Changed();
        PlantModule(repository, "tokenize.py");
        string wrapper = _sandbox.Combine("bin", "wrapper");
        Directory.CreateDirectory(Path.GetDirectoryName(wrapper)!);
        GitSandbox.WriteExecutable(wrapper, "#!/bin/sh\nexec /usr/bin/python3 -m tokenize\n");
        _sandbox.MarkerScript("hook", Path.Combine(repository, ".git", "hooks", "pre-commit"));
        File.WriteAllText(Path.Combine(repository, ".gitattributes"), "*.dat filter=mine\n");
        _sandbox.Git(repository, "config", "--global", "filter.mine.clean", wrapper);

        // Older than the index, or `git commit` runs the filter again to be sure of the file, and there as the hooks run (risk R-086).
        File.SetLastWriteTimeUtc(Path.Combine(repository, "a.dat"), DateTime.UnixEpoch.AddDays(1));
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.CommitAsync(Checkout(repository), [Encoding.UTF8.GetBytes("a.dat")], "Change", new CommitOptions(RunHooks: true), Token)).ShouldBeOfType<GitCommitMade>();

        _sandbox.MarkersLeft().ShouldBe(["hook"]);
    }

    [Theory]
    [InlineData("filter.x.clean", "\"/usr/bin/python3\" -m nbstripout", ProgramCause.PythonModule)]
    [InlineData("credential.helper", "!python3 -m helper", ProgramCause.PythonModule)]
    [InlineData("filter.x.clean", "python3 -m nbstripout ./x", ProgramCause.InTree)]
    [InlineData("filter.x.clean", "python3 -m nbstripout '%f'", ProgramCause.QuotedFileName)]
    [InlineData("filter.x.clean", "python3 -m nbstripout %f", ProgramCause.InTree)]
    [InlineData("filter.x.clean", "npx tidy", ProgramCause.InTree)]
    [InlineData("filter.x.clean", "./tidy", ProgramCause.InTree)]
    [InlineData("filter.x.clean", "tidy \"%f\"", ProgramCause.QuotedFileName)]
    public void Why_a_program_is_refused_is_told_apart(string key, string command, ProgramCause cause)
    {
        (_, ProgramSetting? program) = GitTool.FindReach([new ConfigEntry("global", "file:" + UserConfigFile, key, command)], AgentTrees.Of(Checkout(Changed())));

        program.ShouldBe(new ProgramSetting(key, cause));
    }

    [Fact]
    public async Task A_refused_python_filter_says_so_to_the_commit_and_the_push()
    {
        string repository = Changed();
        _sandbox.Git(repository, "config", "--global", "filter.x.clean", "\"/usr/bin/python3\" -m nbstripout");
        GitTool tool = await _sandbox.ToolAsync();

        (await CommitAsync(tool, repository, "a.dat")).ShouldBe(new GitCommitRefused(CommitCodes.ProgramInTree, Reason: null) { Setting = "filter.x.clean", Cause = ProgramCause.PythonModule });
        (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.ProgramInTree) { Setting = "filter.x.clean", Cause = ProgramCause.PythonModule });
    }

    /// <summary>A file of the tree, by each setting that only a call to a server uses, each leaving a marker when it is run.</summary>
    private void SetServerPrograms(string repository)
    {
        foreach (string key in new[] { "core.sshCommand", "core.askPass", "credential.helper" })
        {
            _sandbox.Git(repository, "config", "--global", key, _sandbox.MarkerScript(key, Path.Combine(repository, "tools", key)));
        }
    }

    [Fact]
    public async Task A_commit_runs_no_ssh_or_credential_program_so_one_in_the_tree_does_not_refuse_it()
    {
        // A partial clone whose blob is not here: `git add` reads it to compare line ends, and would fetch it over ssh.
        string source = _sandbox.Repository("source");
        _sandbox.Git(source, "rm", "-q", "-r", ".");
        File.WriteAllText(Path.Combine(source, "a.dat"), "one\n");
        _sandbox.Git(source, "add", "a.dat");
        _sandbox.Commit(source, "a file");
        _sandbox.Git(source, "config", "uploadpack.allowFilter", "true");
        string repository = _sandbox.Combine("partial");
        _sandbox.Git(_sandbox.Root, "clone", "-q", "--no-checkout", "--filter=blob:none", "file://" + source, repository);
        _sandbox.Git(repository, "reset", "-q");
        _sandbox.Git(repository, "remote", "set-url", "origin", "ssh://git@example.invalid/a.git");
        File.WriteAllText(Path.Combine(repository, ".git", "info", "attributes"), "*.dat text=auto\n");
        File.WriteAllText(Path.Combine(repository, "a.dat"), "two\r\n");
        SetServerPrograms(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await CommitAsync(tool, repository, "a.dat");

        outcome.ShouldBeOfType<GitCommitMade>();
        _sandbox.MarkersLeft().ShouldBeEmpty();

        // As a terminal does it, to show that the stand-in is what git would have run.
        _sandbox.PlainGit(repository, "cat-file", "blob", "HEAD~1:a.dat").Exit.ShouldNotBe(0);
        _sandbox.MarkersLeft().ShouldBe(["core.sshCommand"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hook_of_the_commit_could_run_them_so_with_one_they_are_still_checked(bool hasHook)
    {
        string repository = Changed();
        if (hasHook)
        {
            _sandbox.MarkerScript("hook", Path.Combine(repository, ".git", "hooks", "pre-commit"));
        }

        SetServerPrograms(repository);
        GitTool tool = await _sandbox.ToolAsync();

        GitCommitOutcome outcome = await tool.CommitAsync(Checkout(repository), [Encoding.UTF8.GetBytes("a.dat")], "Change", new CommitOptions(RunHooks: true), Token);

        (outcome is GitCommitMade, (outcome as GitCommitRefused)?.Code).ShouldBe((!hasHook, hasHook ? CommitCodes.ProgramInTree : null));
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_gitconfig_linked_into_the_project_refuses_the_commit_and_a_real_file_does_not(bool isLink)
    {
        string repository = Changed();
        string dotfile = Path.Combine(repository, "gitconfig");
        File.Copy(UserConfigFile, dotfile);
        if (isLink)
        {
            File.Delete(UserConfigFile);
            File.CreateSymbolicLink(UserConfigFile, dotfile);
        }

        GitCommitOutcome outcome = await CommitAsync(await _sandbox.ToolAsync(), repository, "a.dat");

        (outcome is GitCommitMade, (outcome as GitCommitRefused)?.Code).ShouldBe((!isLink, isLink ? CommitCodes.ConfigurationInTree : null));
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
        GitTool tool = await _sandbox.ToolAsync();
        _sandbox.Git(repository, "config", "--global", "filter.x.clean", "./hush/filter");
        GitCommitRefused refused = (await CommitAsync(tool, repository, "a.dat")).ShouldBeOfType<GitCommitRefused>();
        _sandbox.Git(repository, "config", "--global", "--unset", "filter.x.clean");
        _sandbox.Git(repository, "config", "--global", "credential.https://ada:pw@example.invalid.helper", "./hush/helper");
        PushDestinationUnavailable unavailable = (await tool.ReadPushDestinationAsync(Checkout(repository), Token)).ShouldBeOfType<PushDestinationUnavailable>();

        refused.ShouldBe(new GitCommitRefused(CommitCodes.ProgramInTree, Reason: null) { Setting = "filter.x.clean" });
        unavailable.ShouldBe(new PushDestinationUnavailable(PushUnavailableCodes.ProgramInTree) { Setting = "credential.https://example.invalid.helper" });
        // Which servers the user signs in to is for the panel alone.
        _sandbox.Logger.Lines.ShouldContain(line => line.Text.Contains("credential.*.helper", StringComparison.Ordinal));
        _sandbox.Logger.Lines.ShouldNotContain(line => line.Text.Contains("example.invalid", StringComparison.Ordinal));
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
    [InlineData("sed %f", true)]
    [InlineData("sed -e %f", true)]
    [InlineData("sed -n -f %f", true)]
    [InlineData("sed --expression=%f", true)]
    [InlineData("php -r %f", true)]
    [InlineData("php %f", true)]
    [InlineData("php -d a=1 -f %f", true)]
    [InlineData("lua -e %f", true)]
    [InlineData("lua5.4 -e 1 %f", true)]
    [InlineData("luajit %f", true)]
    [InlineData("php -r 1 %f", true)]
    [InlineData("php /opt/a.php %f", false)]
    [InlineData("lua /opt/a.lua %f", false)]
    [InlineData("lua -e 1 /opt/a.lua %f", true)]
    [InlineData("perl -ne print -- %f", true)]
    [InlineData("sed -e s,a,b, %f", true)]
    [InlineData("sed -- %f", true)]
    [InlineData("sed -f -- %f", true)]
    [InlineData("sed -n -- %f", true)]
    [InlineData("sed -l 5 -- %f", true)]
    [InlineData("perl /opt/a.pl < x; perl -ne print %f", true)]
    [InlineData("env -u A %f", true)]
    [InlineData("env -i %f", true)]
    [InlineData("< x %f", true)]
    [InlineData("eval /opt/a %f", true)]
    [InlineData("timeout 5 perl -ne print %f", true)]
    [InlineData("perl -ne /opt/x %f", true)]
    [InlineData("python %f /opt/a.py", true)]
    [InlineData("perl5.38 -ne 1 %f", true)]
    [InlineData("if %f", true)]
    [InlineData("tidy '", true)]
    [InlineData("tidy \\", true)]
    [InlineData("tidy 'it %f'", true)]
    [InlineData("perl /opt/a.pl %f", false)]
    [InlineData("python3.12 ~/tidy.py -x %f", false)]
    [InlineData("env LC_ALL=C sh /opt/a.sh %f", false)]
    [InlineData("env A=1 tidy %f", false)]
    [InlineData("LC_ALL=C tidy %f", false)]
    [InlineData("sed -E -e s,a,b, -- %f", false)]
    [InlineData("timeout /opt/tidy %f", false)]
    [InlineData("tidy . %f", false)]
    [InlineData("tidy < %f", false)]
    [InlineData("< %f tidy", false)]
    [InlineData("tidy -c %f", true)]
    [InlineData("nbstripout --mode python %f", true)]
    [InlineData("sh -c 'tidy \"$1\"' sh %f", true)]
    [InlineData("sh /opt/a.sh %f", false)]
    [InlineData("bash -e -o pipefail /opt/a.sh -x %f", true)]
    [InlineData("perl -pe s,a,b, %f", true)]
    [InlineData("perl -i.bak -lane 1 -- %f", true)]
    [InlineData("ruby -E UTF-8 /opt/a.rb %f", true)]
    [InlineData("node -r /opt/s.js /opt/a.js -e %f", true)]
    [InlineData("python -u /opt/tidy.py -x %f", true)]
    [InlineData("python -I -m tidy %f", true)]
    [InlineData("awk -v name=%f 1", true)]
    [InlineData("awk -F: '{print $1}' %f", true)]
    [InlineData("awk -f /opt/a.awk %f", true)]
    [InlineData("tidy 2>&1 %f", false)]
    [InlineData("tidy --name=%f 'a b' -- %f", false)]
    [InlineData("sh -c 'tidy \"$1\"' _ %f", true)]
    [InlineData("tidy it\\'s %f", false)]
    [InlineData("script -qc %f", true)]
    [InlineData("su -lc %f", true)]
    [InlineData("su --command %f", true)]
    [InlineData("su -c%f", true)]
    [InlineData("su --command=%f", true)]
    [InlineData("trap %f EXIT", true)]
    [InlineData("tidy --config=%f", false)]
    [InlineData("tidy -config=%f", false)]
    [InlineData("perl -pe 1 2>&1 %f", true)]
    [InlineData("perl -pe 1 >&2 %f", true)]
    [InlineData("\"$(command -v perl)\" -pe 1 %f", true)]
    [InlineData("`command -v perl` -pe 1 %f", true)]
    [InlineData("$P -pe 1 %f", true)]
    [InlineData("perl -pe $(echo 1) -- %f", true)]
    [InlineData("tidy --name=$(date) %f", true)]
    [InlineData("tidy '$(x)' %f", false)]
    [InlineData("tidy --name=$X %f", false)]
    [InlineData("$HOME/bin/tidy %f", false)]
    [InlineData("gzip -c %f", false)]
    [InlineData("/usr/bin/gzip -dc %f", false)]
    [InlineData("bzip2 -dc %f", false)]
    [InlineData("xz -dc %f", false)]
    [InlineData("zstd -qc %f", false)]
    [InlineData("lz4 -c %f", true)]
    [InlineData("su gzip -c %f", true)]
    [InlineData("sed -e s,a,b, x %f", true)]
    [InlineData("exec %f", true)]
    [InlineData("command %f", true)]
    [InlineData("nohup %f", true)]
    [InlineData("perl -pe 1 %%f", false)]
    [InlineData("perl -pe 1 %%%f", true)]
    [InlineData("tidy \"%%f\"", false)]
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
    [InlineData("filter.x.clean", "\"/home/ada/my venv/bin/python3\" -P -m nbstripout", false)]
    [InlineData("filter.x.clean", "'/home/ada/my tools/tidy' --conf '/home/ada/my conf/x'", false)]
    [InlineData("filter.x.clean", "\"TREE/my venv/bin/tidy\"", true)]
    [InlineData("filter.x.clean", "TREE/nested/.git/hooks/tidy", true)] // A repository a thread made is its own to change (ADR 0081).
    [InlineData("filter.x.clean", "TREE/.git/hooks/tidy", false)]
    [InlineData("filter.x.clean", "tidy 'my conf/x'", true)]
    [InlineData("filter.x.clean", "sh -c '/opt/x y/z'", true)]
    [InlineData("filter.x.clean", "sh -c 'true; make x'", true)]
    [InlineData("filter.x.clean", "tidy --note 'make it so'", false)]
    [InlineData("filter.x.clean", "tidy 'unclosed", true)]
    [InlineData("filter.x.clean", "sh -c -- '/usr/bin/env TREE/x'", true)]
    [InlineData("filter.x.clean", "sh -c -e '/usr/bin/python3 -m x'", true)]
    [InlineData("filter.x.clean", "su --command '/usr/bin/python3 -m x'", true)]
    [InlineData("filter.x.clean", "su --command '/usr/bin/nice TREE/x'", true)]
    [InlineData("filter.x.clean", "env --split-string '/usr/bin/python3 -m x'", true)]
    [InlineData("filter.x.clean", "trap '/usr/bin/python3 -m x' EXIT", true)]
    [InlineData("filter.x.clean", "trap '/opt/a TREE/x' EXIT", true)]
    [InlineData("filter.x.clean", "tidy '/opt/a TREE/x'", true)]
    [InlineData("filter.x.clean", "tidy '/opt/a b /opt/c'", false)]
    [InlineData("filter.x.clean", "su me -c 'cd x; make'", true)]
    [InlineData("filter.x.clean", "flock f -c 'a; npx x'", true)]
    [InlineData("filter.x.clean", "eval 'a; npx x'", true)]
    [InlineData("filter.x.clean", "xargs -I{} npx x", true)]
    [InlineData("filter.x.clean", "xargs -I{} tidy {}", false)]
    [InlineData("filter.x.clean", "{ npx x; }", true)]
    [InlineData("filter.x.clean", "f() { npx x; }; f", true)]
    [InlineData("filter.x.clean", "true && {\nnpx x\n}", true)]
    [InlineData("filter.x.clean", "tidy a\\\nb", true)]
    [InlineData("filter.x.clean", "tidy \"a\\\nb\"", true)]
    [InlineData("filter.x.clean", "sh -c 'a\\\nb'", true)]
    [InlineData("filter.x.clean", "exec npx x", true)]
    [InlineData("filter.x.clean", "command npx x", true)]
    [InlineData("filter.x.clean", "nohup npx x", true)]
    [InlineData("filter.x.clean", "tidy '/opt/a|python3 -m x'", true)]
    [InlineData("filter.x.clean", "{ ROOT=/opt/a tidy; }", false)]
    [InlineData("filter.x.clean", "tidy \"TREE\\/x\"", false)]
    [InlineData("filter.x.clean", "tidy \"TREE\\$/x\"", false)]
    [InlineData("credential.helper", "!\"/home/ada/my tools/helper\"", false)]
    [InlineData("core.sshCommand", "ssh -o 'ProxyCommand=PATH=bin:$PATH nc'", true)]
    [InlineData("core.sshCommand", "ssh -o 'RemoteCommand=PATH=bin:$PATH x'", true)]
    [InlineData("core.sshCommand", "ssh -o 'LocalCommand=PATH=bin:$PATH x'", true)]
    [InlineData("core.sshCommand", "ssh -o 'KnownHostsCommand=PATH=bin:$PATH x'", true)]
    [InlineData("core.sshCommand", "ssh -o 'XAuthLocation=PATH=bin:$PATH x'", true)]
    [InlineData("core.sshCommand", "ssh -o 'Match=exec PATH=bin:$PATH x'", true)]
    [InlineData("credential.helper", "!export PASSWORD_STORE_DIR=store; pass show git/token", true)]
    [InlineData("credential.helper", "!python3 -m helper", true)]
    [InlineData("credential.helper", "!gh auth git-credential", false)]
    [InlineData("credential.helper", "cache --timeout=3600", false)]
    [InlineData("credential.helper", "!make creds", true)]
    [InlineData("credential.helper", "make", false)]
    [InlineData("core.sshCommand", "ssh -i /home/ada/key -m x", false)]
    [InlineData("core.sshCommand", "ssh -o UserKnownHostsFile=/dev/null -o StrictHostKeyChecking=no", false)]
    [InlineData("core.sshCommand", "ssh -o IdentityFile=~/.ssh/work", false)]
    [InlineData("core.sshCommand", "ssh -oIdentityFile=~/.ssh/work", false)]
    [InlineData("core.sshCommand", "ssh -o 'IdentityFile ~/.ssh/work'", false)]
    [InlineData("core.sshCommand", "ssh -o ControlPath=~/.ssh/cm-%r@%h:%p -o ControlMaster=auto", false)]
    [InlineData("core.sshCommand", "ssh -o ControlPath=%d/.ssh/cm-%C", false)]
    [InlineData("core.sshCommand", "ssh -i~/.ssh/work -o IdentitiesOnly=yes", false)]
    [InlineData("core.sshCommand", "ssh -vi~/.ssh/work", false)]
    [InlineData("core.sshCommand", "ssh -i $HOME/.ssh/work", false)]
    [InlineData("core.sshCommand", "ssh -F /dev/null -i /home/ada/key", false)]
    [InlineData("core.sshCommand", "ssh -F ~/.ssh/other", false)]
    [InlineData("core.sshCommand", "ssh -o 'ProxyCommand=ssh -W %h:%p -i ~/.ssh/work jump'", false)]
    [InlineData("core.sshCommand", "ssh -o ProxyCommand=none", false)]
    [InlineData("core.sshCommand", "ssh -o PKCS11Provider=/usr/lib/opensc-pkcs11.so", false)]
    [InlineData("core.sshCommand", "LC_ALL=C /usr/bin/ssh -o UserKnownHostsFile=/dev/null", false)]
    [InlineData("core.sshCommand", "/mnt/c/Windows/System32/OpenSSH/ssh.exe -o UserKnownHostsFile=/dev/null", false)]
    [InlineData("core.sshCommand", "ssh -o 'UserKnownHostsFile=~/.ssh/a ~/.ssh/b'", false)]
    [InlineData("core.sshCommand", "ssh -o IdentityFile=TREE/key", true)]
    [InlineData("core.sshCommand", "ssh -o IdentityFile=keys/work", true)]
    [InlineData("core.sshCommand", "ssh -ikeys/work", true)]
    [InlineData("core.sshCommand", "ssh -vikeys/work", true)]
    [InlineData("core.sshCommand", "ssh -i keys/work", true)]
    [InlineData("core.sshCommand", "ssh -o 'UserKnownHostsFile=~/.ssh/a TREE/b'", true)]
    [InlineData("core.sshCommand", "ssh -o UserKnownHostsFile=TREE/hosts", true)]
    [InlineData("core.sshCommand", "ssh -o ControlPath=TREE/cm-%C", true)]
    [InlineData("core.sshCommand", "ssh -S cm/x", true)]
    [InlineData("core.sshCommand", "ssh -o ProxyCommand=./proxy", true)]
    [InlineData("core.sshCommand", "ssh -o proxycommand=./proxy", true)]
    [InlineData("core.sshCommand", "ssh -oProxyCommand=TREE/proxy", true)]
    [InlineData("core.sshCommand", "ssh -o 'ProxyCommand python -m x'", true)]
    [InlineData("core.sshCommand", "ssh -o 'ProxyCommand=ssh -F conf/x jump'", true)]
    [InlineData("core.sshCommand", "ssh -o LocalCommand=./x -o PermitLocalCommand=yes", true)]
    [InlineData("core.sshCommand", "ssh -o 'KnownHostsCommand=TREE/x %H'", true)]
    [InlineData("core.sshCommand", "ssh -o 'Match=exec \"./x\"'", true)]
    [InlineData("core.sshCommand", "ssh -o PKCS11Provider=lib/x.so", true)]
    [InlineData("core.sshCommand", "ssh -o SecurityKeyProvider=TREE/x.so", true)]
    [InlineData("core.sshCommand", "ssh -I lib/x.so", true)]
    [InlineData("core.sshCommand", "ssh -F conf/ssh", true)]
    [InlineData("core.sshCommand", "ssh -o 'PKCS11Provider=/opt/%u/x.so'", true)]
    [InlineData("core.sshCommand", "ssh -o 'SecurityKeyProvider=/opt/${X}/x.so'", true)]
    [InlineData("core.sshCommand", "ssh -o 'Include=/opt/conf.d/*'", true)]
    [InlineData("core.sshCommand", "ssh -o 'Include=/opt/conf.?'", true)]
    [InlineData("core.sshCommand", "ssh -o 'Include=/opt/[ab]'", true)]
    [InlineData("core.sshCommand", "ssh -Fconf/ssh", true)]
    [InlineData("core.sshCommand", "ssh -F~/x", true)]
    [InlineData("core.sshCommand", "ssh -F '~/x'", true)]
    [InlineData("core.sshCommand", "ssh -o Include=conf/x", true)]
    [InlineData("core.sshCommand", "ssh -o PKCS11Provider=~/x.so", true)]
    [InlineData("core.sshCommand", "./ssh -v", true)]
    [InlineData("core.sshCommand", "TREE/bin/ssh -v", true)]
    [InlineData("core.sshCommand", "GIT_SSH=./x ssh -v", true)]
    [InlineData("core.sshCommand", "ssh -v; ./x", true)]
    [InlineData("core.sshCommand", "ssh -v > x/y", true)]
    [InlineData("core.sshCommand", "ssh -o UserKnownHostsFile=/dev/null | ./x", true)]
    [InlineData("core.sshCommand", "ssh -o \"ProxyCommand=$(cat x/y)\"", true)]
    [InlineData("core.sshCommand", "ssh -o ProxyCommand", true)]
    [InlineData("core.sshCommand", "ssh host -o ProxyCommand=./x", true)]
    [InlineData("credential.helper", "!pass show git/token", false)]
    [InlineData("credential.helper", "!pass show git/token | head -n1", false)]
    [InlineData("credential.helper", "!f() { echo username=ada; echo \"password=$(pass show git/token)\"; }; f", false)]
    [InlineData("credential.helper", "/mnt/c/Program\\ Files/Git/mingw64/bin/git-credential-manager.exe", false)]
    [InlineData("credential.helper", "!/mnt/c/Program\\ Files/Git/mingw64/bin/git-credential-manager.exe get", false)]
    [InlineData("credential.helper", "!pass show git/token > x/y", true)]
    [InlineData("credential.helper", "!PASSWORD_STORE_DIR=store pass show git/token", true)]
    [InlineData("credential.helper", "!pass show -c git/token", true)]
    [InlineData("credential.helper", "!pass git/token", true)]
    [InlineData("credential.helper", "!./pass show git/token", true)]
    [InlineData("credential.helper", "!sops show git/token", true)]
    [InlineData("credential.helper", "!pass show git/token; ./x", true)]
    [InlineData("credential.helper", "!pass show git/$X", true)]
    [InlineData("credential.helper", "!cat git/token", true)]
    [InlineData("credential.helper", "!pass-show git/token", true)]
    [InlineData("credential.helper", "TREE/my\\ tools/helper", true)]
    [InlineData("credential.helper", "!/opt/x\\\\ TREE/y", true)]
    [InlineData("credential.helper", "!/opt/x\\\\\\ y/z", false)]
    [InlineData("credential.helper", "!/opt/Files\\ \\(x86\\)/z", false)]
    [InlineData("credential.helper", "!tools\\ dir/helper", true)]
    [InlineData("credential.helper", "!/opt/my\\ dir/make creds", true)]
    [InlineData("gpg.program", "/home/ada/bin/gpg", false)]
    public void A_program_that_takes_its_code_from_the_folder_it_runs_in_reaches_the_tree(string key, string command, bool reaches)
    {
        string repository = Changed();

        TreeReach found = GitTool.ConfigReachesTree([new ConfigEntry("global", "file:" + UserConfigFile, key, command.Replace("TREE", repository, StringComparison.Ordinal))], AgentTrees.Of(Checkout(repository)));

        found.ShouldBe(reaches ? TreeReach.Program : TreeReach.None);
    }

    /// <summary>A program's path is one git, or its shell, may expand otherwise than as text.</summary>
    [Theory]
    [InlineData("core.askPass")]
    [InlineData("core.sshCommand")]
    [InlineData("gpg.program")]
    [InlineData("gpg.ssh.program")]
    [InlineData("credential.helper")]
    [InlineData("filter.x.clean")]
    public void A_program_named_by_a_user_an_option_gits_folder_or_back_through_a_link_reaches_the_tree(string key)
    {
        string repository = Changed();
        string program = Path.Combine(repository, "x.sh");
        Directory.CreateDirectory(Path.Combine(repository, "deep"));
        File.CreateSymbolicLink(_sandbox.Combine("link"), Path.Combine(repository, "deep"));
        string bang = key == "credential.helper" ? "!" : string.Empty;

        foreach (string value in (string[])[GitSandbox.ByUserName(program), ":(optional)" + program, "%(prefix)/../../../../../../../.." + program, _sandbox.Combine("link") + "/../x.sh"])
        {
            GitTool.ConfigReachesTree([new ConfigEntry("global", "file:" + UserConfigFile, key, bang + value)], AgentTrees.Of(Checkout(repository))).ShouldBe(TreeReach.Program, value);
        }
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
