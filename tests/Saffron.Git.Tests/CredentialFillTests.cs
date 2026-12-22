using System.Diagnostics;
using Saffron.Core.Git;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Git.Tests;

/// <summary>
/// Feature 0036, AC-2: <c>git credential fill</c> against a real repository, with the user's helper a script in the sandbox's own home
/// configuration. Never a real helper, keyring or network.
/// </summary>
[HostOnly(HostNeed.RealGit)]
public sealed class CredentialFillTests : IDisposable
{
    private const string Token = "ghp_canaryTOKEN0123456789";

    private static readonly CredentialRequest GitHub = new("github.com", "octo/widgets.git");

    private readonly GitSandbox _sandbox = new();

    public void Dispose() => _sandbox.Dispose();

    private static CancellationToken Cancel => GitSandbox.Token;

    private static CommitPlace Checkout(string repository) => new(repository, Path.Combine(repository, ".git"), Path.Combine(repository, ".git"), null);

    /// <summary>The user's global configuration names <paramref name="helper"/> as their credential helper, with any more lines after it.</summary>
    private void UserHelper(string helper, string more = "") =>
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[credential]\n\thelper = {helper}\n{more}");

    /// <summary>A helper script outside the work tree. It answers <c>get</c> with <paramref name="body"/>, after reading git's request.</summary>
    private string Helper(string name, string body)
    {
        string script = _sandbox.Combine("bin", name);
        Directory.CreateDirectory(Path.GetDirectoryName(script)!);
        GitSandbox.WriteExecutable(script, "#!/bin/sh\n[ \"$1\" = get ] || exit 0\n" + body);
        return script;
    }

    private string Answering(string reply) => Helper("answers.sh", "cat > /dev/null\nprintf '" + reply + "'\n");

    private static async Task<string> NotFoundAsync(Task<CredentialFill> filling) => (await filling).ShouldBeOfType<CredentialNotFound>().Code;

    // What is taken from the reply.

    [Fact]
    public async Task A_helper_that_answers_for_the_host_gives_its_password()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"protocol=https\\nhost=github.com\\nusername=x-access-token\\npassword={Token}\\npassword_expiry_utc=1999999999\\noauth_refresh_token=refresh-canary\\n"));
        GitTool tool = await _sandbox.ToolAsync();

        CredentialFill fill = await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);

        fill.ShouldBeOfType<CredentialFound>().Token.Reveal().ShouldBe(Token);
    }

    [Fact]
    public async Task The_found_credential_prints_no_part_of_the_reply()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=someone\\npassword={Token}\\noauth_refresh_token=refresh-canary\\n"));
        GitTool tool = await _sandbox.ToolAsync();

        CredentialFill fill = await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);
        fill.ShouldBeOfType<CredentialFound>();
        string printed = fill.ToString();

        printed.ShouldNotContain(Token);
        printed.ShouldNotContain("someone");
        printed.ShouldNotContain("refresh-canary");
    }

    [Fact]
    public async Task The_helper_is_asked_for_https_the_host_and_the_path_when_the_user_lets_git_pass_the_path()
    {
        string repository = _sandbox.Repository();
        string got = _sandbox.Combine("got");
        UserHelper(Helper("records.sh", $"cat > '{got}'\nprintf 'username=u\\npassword=p\\n'\n"), "\tuseHttpPath = true\n");
        GitTool tool = await _sandbox.ToolAsync();

        await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);

        File.Exists(got).ShouldBeTrue("the helper was asked");
        File.ReadAllText(got).ShouldBe("protocol=https\nhost=github.com\npath=octo/widgets.git\n");
    }

    [Fact]
    public async Task Without_use_http_path_git_does_not_pass_the_path_to_the_helper()
    {
        string repository = _sandbox.Repository();
        string got = _sandbox.Combine("got");
        UserHelper(Helper("records.sh", $"cat > '{got}'\nprintf 'username=u\\npassword=p\\n'\n"));
        GitTool tool = await _sandbox.ToolAsync();

        await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);

        File.Exists(got).ShouldBeTrue("the helper was asked");
        File.ReadAllText(got).ShouldBe("protocol=https\nhost=github.com\n");
    }

    [Fact]
    public async Task With_no_helper_there_is_none()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.None);
    }

    [Fact]
    public async Task A_helper_that_prints_nothing_gives_none()
    {
        string repository = _sandbox.Repository();
        UserHelper(Helper("silent.sh", "cat > /dev/null\n"));
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.None);
    }

    [Fact]
    public async Task A_helper_that_answers_for_another_host_gives_nothing()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"host=github.com.evil.example\\nusername=u\\npassword={Token}\\n"));
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.HelperFailed);
    }

    [Fact]
    public async Task A_helper_that_answers_for_plain_http_gives_nothing()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"protocol=http\\nusername=u\\npassword={Token}\\n"));
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.HelperFailed);
    }

    /// <summary>
    /// Review of stream A1, Major 1: with no helper's credential git asks the user's <c>core.askPass</c> (or <c>SSH_ASKPASS</c>) before it
    /// gives up, and its answer came back as the token. The fill sets <c>GIT_ASKPASS</c> empty, which git reads first and runs nothing for.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_users_askpass_never_runs_and_there_is_none(bool quiet)
    {
        string repository = _sandbox.Repository();
        string askpass = _sandbox.Combine("bin", "askpass.sh");
        Directory.CreateDirectory(Path.GetDirectoryName(askpass)!);
        GitSandbox.WriteExecutable(askpass, $"#!/bin/sh\ntouch '{Path.Combine(_sandbox.Markers, "askpass")}'\necho {Token}\n");
        File.WriteAllText(Path.Combine(_sandbox.Home, ".gitconfig"), $"[core]\n\taskPass = {askpass}\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet, Cancel))).ShouldBe(CredentialCodes.None);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_helper_that_tells_git_to_quit_has_failed()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering("quit=1\\n"));
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.HelperFailed);
    }

    // The request is checked before git runs.

    [Theory]
    [InlineData("github.com\nhost=evil.example", "octo/widgets.git")]
    [InlineData("GitHub.com", "octo/widgets.git")]
    [InlineData("", "octo/widgets.git")]
    [InlineData("github.com", "octo/widgets.git\npath=x")]
    [InlineData("github.com", "../widgets.git")]
    [InlineData("github.com", "octo/./widgets.git")]
    [InlineData("github.com", "/octo/widgets.git")]
    [InlineData("github.com", "octo//widgets.git")]
    [InlineData("github.com", "octo/wid gets.git")]
    [InlineData("github.com", "")]
    public async Task A_request_with_a_host_or_path_git_could_misread_is_refused_before_git_runs(string host, string path)
    {
        string repository = _sandbox.Repository();
        List<string> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { Starting = (arguments, _) => started.Add(GitCommands.Subcommand(arguments) ?? string.Empty) });
        started.Clear();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), new CredentialRequest(host, path), quiet: false, Cancel))).ShouldBe(CredentialCodes.InvalidRequest);
        started.ShouldBeEmpty();
    }

    // The configuration it would use is scanned first.

    [Fact]
    public async Task A_helper_inside_the_work_tree_is_refused_and_never_runs()
    {
        string repository = _sandbox.Repository();
        string helper = _sandbox.MarkerScript("tree-helper", at: Path.Combine(repository, "tools", "helper.sh"));
        _sandbox.Git(repository, "config", "credential.helper", helper);
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.RepositoryUnsupported);
        _sandbox.MarkersLeft().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_configuration_file_included_from_the_work_tree_is_refused()
    {
        string repository = _sandbox.Repository();
        File.WriteAllText(Path.Combine(repository, "extra.config"), "[credential]\n\thelper = /bin/true\n");
        UserHelper("/bin/true", $"[include]\n\tpath = {Path.Combine(repository, "extra.config")}\n");
        GitTool tool = await _sandbox.ToolAsync();

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.RepositoryUnsupported);
    }

    // The environment, the session and the limits.

    [Fact]
    public async Task The_fill_keeps_every_protocol_wall_and_drops_only_the_empty_helper_and_every_other_call_keeps_it()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=u\\npassword={Token}\\n"));
        List<(string Subcommand, IReadOnlyDictionary<string, string> Environment)> started = [];
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = Session(),
            Starting = (arguments, environment) => started.Add((GitCommands.Subcommand(arguments) ?? string.Empty, environment)),
        });

        (await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel)).ShouldBeOfType<CredentialFound>();

        started.Count(call => call.Subcommand == "credential").ShouldBe(1);
        started.Count.ShouldBeGreaterThan(1);
        foreach ((string subcommand, IReadOnlyDictionary<string, string> environment) in started)
        {
            IReadOnlyList<string> keys = PairKeys(environment);
            foreach (string wall in (string[])["protocol.allow", "protocol.file.allow", "protocol.git.allow", "protocol.ssh.allow", "protocol.http.allow", "protocol.https.allow", "protocol.ext.allow"])
            {
                keys.ShouldContain(wall, subcommand);
            }

            environment["GIT_NO_LAZY_FETCH"].ShouldBe("1", subcommand);
            environment["GIT_TERMINAL_PROMPT"].ShouldBe("0", subcommand);
            environment.ShouldNotContainKey("SSH_AUTH_SOCK", subcommand);
            if (subcommand == "credential")
            {
                keys.ShouldNotContain("credential.helper");
            }
            else
            {
                keys.ShouldContain("credential.helper", subcommand);
            }
        }
    }

    [Fact]
    public async Task The_fill_passes_what_a_helper_needs_to_reach_the_users_session_and_never_the_ssh_agent()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=u\\npassword={Token}\\n"));
        Dictionary<string, string> captured = Session();
        IReadOnlyDictionary<string, string>? fill = null;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = captured,
            Starting = (arguments, environment) => fill = GitCommands.Subcommand(arguments) == "credential" ? environment : fill,
        });

        await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);

        IReadOnlyDictionary<string, string> seen = fill.ShouldNotBeNull();
        foreach (string name in (string[])["DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR"])
        {
            seen.ShouldContainKeyAndValue(name, captured[name]);
        }

        seen.ShouldNotContainKey("SSH_AUTH_SOCK");
        seen.ShouldContainKeyAndValue("GIT_ASKPASS", string.Empty);
        seen.ShouldNotContainKey("GCM_INTERACTIVE");
    }

    [Fact]
    public async Task A_quiet_fill_passes_nothing_that_reaches_the_users_session_and_tells_a_manager_not_to_ask()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=u\\npassword={Token}\\n"));
        Dictionary<string, string> captured = Session();
        IReadOnlyDictionary<string, string>? fill = null;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            PassThroughEnvironment = captured,
            Starting = (arguments, environment) => fill = GitCommands.Subcommand(arguments) == "credential" ? environment : fill,
        });

        (await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: true, Cancel)).ShouldBeOfType<CredentialFound>();

        // Review of stream A1, Major 2: a keyring unlock over D-Bus draws the system prompter's window, and libwayland falls back to
        // $XDG_RUNTIME_DIR/wayland-0, so a quiet fill has none of the four.
        IReadOnlyDictionary<string, string> seen = fill.ShouldNotBeNull();
        foreach (string name in (string[])["DISPLAY", "WAYLAND_DISPLAY", "DBUS_SESSION_BUS_ADDRESS", "XDG_RUNTIME_DIR", "SSH_AUTH_SOCK"])
        {
            seen.ShouldNotContainKey(name);
        }

        seen.ShouldContainKeyAndValue("GCM_INTERACTIVE", "never");
        seen.ShouldContainKeyAndValue("GIT_ASKPASS", string.Empty);
    }

    [Fact]
    public async Task The_helper_runs_in_a_session_of_its_own_with_no_controlling_terminal()
    {
        string repository = _sandbox.Repository();
        string seen = Path.Combine(_sandbox.Markers, "session");
        UserHelper(Helper("session.sh", $"cat > /dev/null\ns=$(cat /proc/$$/stat)\necho \"${{s##*) }}\" > '{seen}'\nprintf 'username=u\\npassword=p\\n'\n"));
        GitTool tool = await _sandbox.ToolAsync();

        (await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel)).ShouldBeOfType<CredentialFound>();

        File.Exists(seen).ShouldBeTrue("the helper ran");
        string self = File.ReadAllText("/proc/self/stat");
        (string helperSession, string helperTerminal) = SessionAndTerminal(File.ReadAllText(seen));
        (string ourSession, _) = SessionAndTerminal(self[(self.LastIndexOf(')') + 2)..]);
        helperSession.ShouldNotBe(ourSession);
        helperTerminal.ShouldBe("0");
    }

    /// <summary>
    /// Review of stream A1: once the fill is done with git's output, the runner's reader keeps none of it, on completion, on the limit and
    /// on cancel. Any other call's reader keeps what it read (the hook is seen to report it).
    /// </summary>
    [Fact]
    public async Task The_runner_keeps_none_of_what_the_fill_printed_once_done()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=u\npassword={Token}\n"));
        List<(string Verb, int Kept)> kept = [];
        string? running = null;
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            Starting = (arguments, _) => running = GitCommands.Subcommand(arguments),
            OutputKept = count => kept.Add((running ?? string.Empty, count)),
        });

        (await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel)).ShouldBeOfType<CredentialFound>();

        kept.Where(entry => entry.Verb == "credential").ShouldHaveSingleItem().Kept.ShouldBe(0);
        kept.Where(entry => entry.Verb == "config").ShouldContain(entry => entry.Kept > 0, "another call's reader keeps what it read");
    }

    /// <summary>
    /// The cancel and limit paths, on the runner itself: git prints the fill's reply only once its helper ends, so a stand-in for git prints
    /// first and then waits, to be cancelled or killed on the limit while its output is held.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_runner_keeps_none_of_a_credential_calls_output_when_cancelled_or_past_the_limit(bool cancelled)
    {
        string started = Fifo("started");
        string pid = _sandbox.Combine("standin.pid");
        string standIn = _sandbox.Combine("bin", "git-stand-in.sh");
        Directory.CreateDirectory(Path.GetDirectoryName(standIn)!);
        GitSandbox.WriteExecutable(standIn, $"#!/bin/sh\necho $$ > '{pid}'\nprintf 'password={Token}\\n'\necho go > '{started}'\nexec sleep 100000\n");
        List<int> kept = [];
        GitRunner runner = new(
            new GitOptions { PassThroughEnvironment = new Dictionary<string, string> { ["PATH"] = _sandbox.PathValue, ["HOME"] = _sandbox.Home }, OutputKept = kept.Add },
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        try
        {
            Task<GitRun> running = runner.RunAsync(
                standIn, "test", [], readOnly: true, [], cancelled ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(3), cancel.Token, new GitCall(Credential: true));
            if (cancelled)
            {
                (await Task.Run(() => File.ReadAllText(started), Cancel)).ShouldBe("go\n");
                await cancel.CancelAsync();
                await Should.ThrowAsync<OperationCanceledException>(running);
            }
            else
            {
                (await running).TimedOut.ShouldBeTrue();
            }

            kept.ShouldHaveSingleItem().ShouldBe(0);
        }
        finally
        {
            await cancel.CancelAsync();
            Leftovers.Kill(pid);
        }
    }

    [Fact]
    public async Task Cancelling_kills_the_helper_and_answers_cancelled()
    {
        string repository = _sandbox.Repository();
        string started = Fifo("started");
        string pid = _sandbox.Combine("helper.pid");
        UserHelper(Helper("waits.sh", $"cat > /dev/null\necho $$ > '{pid}'\necho go > '{started}'\nexec sleep 100000\n"));
        GitTool tool = await _sandbox.ToolAsync();
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        try
        {
            Task<CredentialFill> filling = tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, cancel.Token);
            await StartedAsync(filling, started);
            await cancel.CancelAsync();

            (await NotFoundAsync(filling)).ShouldBe(CredentialCodes.Cancelled);
            Leftovers.Running(Leftovers.PidIn(pid).ShouldNotBeNull()).ShouldBeFalse("the helper went with git's process group");
        }
        finally
        {
            await cancel.CancelAsync();
            Leftovers.Kill(pid);
        }
    }

    [Fact]
    public async Task A_fill_past_its_limit_is_killed_and_timed_out()
    {
        string repository = _sandbox.Repository();
        string pid = _sandbox.Combine("helper.pid");
        UserHelper(Helper("hangs.sh", $"cat > /dev/null\necho $$ > '{pid}'\nexec sleep 100000\n"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { CredentialTimeout = TimeSpan.FromMilliseconds(300) });

        try
        {
            (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.TimedOut);
            Leftovers.Running(Leftovers.PidIn(pid).ShouldNotBeNull()).ShouldBeFalse("the helper went with git");
        }
        finally
        {
            Leftovers.Kill(pid);
        }
    }

    /// <summary>
    /// Review of stream A1, Minor 2: the helper leaves a child that is no longer in git's process tree (its parent shell has gone) but holds
    /// git's standard error, and then waits. Only the kill of git's whole process group reaches that child; the grace is far above what a
    /// run needs, so without it the call would wait for the grace and the child would still be running. On the limit the test waits for no
    /// signal from the helper (the limit could end the run first), so the limit is far above the helper's start: 3 s.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_a_helper_left_in_the_background_goes_with_git_on_cancel_and_on_the_limit(bool cancelled)
    {
        string repository = _sandbox.Repository();
        string started = Fifo("started");
        string pid = _sandbox.Combine("child.pid");
        // On the limit nobody reads "started": the helper waits there, still holding git's pipes, until the group is killed.
        // The child's pid is written first, before the helper reads git's request or anything else that could wait.
        UserHelper(Helper("leaves.sh", $"( sleep 100000 & echo $! > '{pid}' )\ncat > /dev/null\necho go > '{started}'\nexec cat '{Fifo("never")}' > /dev/null\n"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with
        {
            StreamsGrace = TimeSpan.FromSeconds(60),
            CredentialTimeout = cancelled ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(3),
        });
        using CancellationTokenSource cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        try
        {
            Task<CredentialFill> filling = tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, cancel.Token);
            if (cancelled)
            {
                await StartedAsync(filling, started);
                await cancel.CancelAsync();
            }

            (await NotFoundAsync(filling)).ShouldBe(cancelled ? CredentialCodes.Cancelled : CredentialCodes.TimedOut);
            Leftovers.Running(Leftovers.PidIn(pid).ShouldNotBeNull()).ShouldBeFalse("the helper's background child went with git's process group");
        }
        finally
        {
            await cancel.CancelAsync();
            Leftovers.Kill(pid);
        }
    }

    [Fact]
    public async Task A_quiet_fill_has_its_own_shorter_limit()
    {
        string repository = _sandbox.Repository();
        string never = Fifo("never");
        UserHelper(Helper("hangs.sh", $"cat > /dev/null\ncat '{never}' > /dev/null\n"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { CredentialTimeout = TimeSpan.FromMinutes(10), QuietCredentialTimeout = TimeSpan.FromMilliseconds(300) });

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: true, Cancel))).ShouldBe(CredentialCodes.TimedOut);
    }

    [Fact]
    public void The_limits_are_two_minutes_and_twenty_seconds_when_quiet()
    {
        GitOptions options = new() { PassThroughEnvironment = new Dictionary<string, string>() };

        (options.CredentialTimeout, options.QuietCredentialTimeout).ShouldBe((TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task Without_the_program_that_starts_a_session_git_is_unavailable_for_the_fill()
    {
        string repository = _sandbox.Repository();
        UserHelper(Answering($"username=u\\npassword={Token}\\n"));
        GitTool tool = await _sandbox.ToolAsync(change: options => options with { NewSessionProgram = _sandbox.Combine("no-setsid") });

        (await NotFoundAsync(tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel))).ShouldBe(CredentialCodes.GitUnavailable);
    }

    // The log.

    [Fact]
    public async Task The_log_has_the_outcome_and_never_the_token_the_path_the_helper_or_the_replys_size()
    {
        string repository = _sandbox.Repository();
        string helper = Answering($"username=someone\\npassword={Token}\\n");
        UserHelper(helper);
        GitTool tool = await _sandbox.ToolAsync();

        await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: false, Cancel);

        _sandbox.Logger.Lines.Where(line => line.Id.Id == 6020).ShouldHaveSingleItem().Text.ShouldContain(CredentialCodes.Found);
        _sandbox.Logger.Lines.ShouldContain(line => line.Id.Id == 6019);
        foreach ((Microsoft.Extensions.Logging.EventId id, string text) in _sandbox.Logger.Lines)
        {
            text.ShouldNotContain(Token);
            text.ShouldNotContain("octo");
            text.ShouldNotContain("widgets");
            text.ShouldNotContain("someone");
            text.ShouldNotContain(helper);
            (id.Id == 6001 && text.StartsWith("Git credential", StringComparison.Ordinal)).ShouldBeFalse("the fill's reply size is not logged");
        }
    }

    [Fact]
    public async Task A_refusal_is_logged_with_its_code()
    {
        string repository = _sandbox.Repository();
        GitTool tool = await _sandbox.ToolAsync();

        await tool.FillCredentialAsync(Checkout(repository), GitHub, quiet: true, Cancel);

        _sandbox.Logger.Lines.Where(line => line.Id.Id == 6020).ShouldHaveSingleItem().Text.ShouldContain(CredentialCodes.None);
    }

    private Dictionary<string, string> Session() => new()
    {
        ["PATH"] = _sandbox.PathValue,
        ["HOME"] = _sandbox.Home,
        ["SSH_AUTH_SOCK"] = _sandbox.Combine("agent.sock"),
        ["DISPLAY"] = ":99",
        ["WAYLAND_DISPLAY"] = "wayland-99",
        ["DBUS_SESSION_BUS_ADDRESS"] = "unix:path=" + _sandbox.Combine("bus"),
        ["XDG_RUNTIME_DIR"] = _sandbox.Combine("run"),
    };

    private static IReadOnlyList<string> PairKeys(IReadOnlyDictionary<string, string> environment)
    {
        int count = int.Parse(environment["GIT_CONFIG_COUNT"], System.Globalization.CultureInfo.InvariantCulture);
        return [.. Enumerable.Range(0, count).Select(index => environment["GIT_CONFIG_KEY_" + index])];
    }

    private static (string Session, string Terminal) SessionAndTerminal(string afterName)
    {
        string[] fields = afterName.Trim().Split(' ');
        return (fields[3], fields[4]);
    }

    /// <summary>A named pipe in the sandbox: opening one end waits for the other, a definite signal between the test and a helper.</summary>
    private string Fifo(string name)
    {
        string path = _sandbox.Combine(name + ".fifo");
        using Process made = Process.Start("/usr/bin/mkfifo", [path]);
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
        return path;
    }

    /// <summary>Waits until the helper says it started; fails, never hangs, when the fill ends first.</summary>
    private static async Task StartedAsync(Task<CredentialFill> filling, string started)
    {
        Task<string> reading = Task.Run(() => File.ReadAllText(started), Cancel);
        Task first = await Task.WhenAny(filling, reading);
        if (first == filling)
        {
            using (FileStream writer = new(started, FileMode.Open, FileAccess.Write))
            {
            }

            Assert.Fail($"The fill ended before its helper started: {await filling}");
        }

        (await reading).ShouldBe("go\n");
    }
}

/// <summary>
/// Feature 0036, AC-2: reading git's reply to the fill, on its own. Git itself prints each key once (a helper's repeat is overwritten), so a
/// reply with a key twice cannot come from git through a helper; it is refused here all the same, and tested here directly.
/// </summary>
public sealed class CredentialReplyTests
{
    private const string Host = "github.com";

    private static GitRun Reply(string text) => new(0, System.Text.Encoding.UTF8.GetBytes(text), string.Empty, TimedOut: false, OutputTooLarge: false);

    [Fact]
    public void A_reply_for_the_host_gives_its_password()
    {
        GitTool.FillResult(Reply("protocol=https\nhost=github.com\nusername=u\npassword=tok\n"), Host).ShouldBeOfType<CredentialFound>().Token.Reveal().ShouldBe("tok");
    }

    [Theory]
    [InlineData("protocol=https\nhost=github.com\npassword=one\npassword=two\n")]
    [InlineData("protocol=https\nhost=evil.example\nhost=github.com\npassword=tok\n")]
    [InlineData("protocol=http\nprotocol=https\nhost=github.com\npassword=tok\n")]
    public void A_reply_that_says_a_key_twice_is_not_read(string text)
    {
        GitTool.FillResult(Reply(text), Host).ShouldBe(new CredentialNotFound(CredentialCodes.HelperFailed));
    }

    [Fact]
    public void A_reply_with_no_host_is_not_taken()
    {
        GitTool.FillResult(Reply("protocol=https\nusername=u\npassword=tok\n"), Host).ShouldBe(new CredentialNotFound(CredentialCodes.HelperFailed));
    }

    [Fact]
    public void The_reply_is_zeroed_once_read()
    {
        GitRun run = Reply("protocol=https\nhost=github.com\nusername=u\npassword=tok\n");

        GitTool.FillResult(run, Host);

        run.Output.ShouldAllBe(value => value == 0);
    }
}
