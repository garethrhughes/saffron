using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Commands.Registry;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Issue #63, against the real bwrap: a host socket that closes between Saffron's look at it and bwrap's cover of it. bwrap then
/// has nothing to lay the cover over and starts nothing; another process's run ending is enough, when its proxy socket is in a
/// shown folder. The socket is closed here at exactly that moment, by the look itself, never by a delay. And two runs with
/// registry access at once, in one app and across two processes, each held running while the other goes from start to end.
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
[Collection(nameof(HostSocketMaking))]
public sealed class ClosingSocketProbeTests : IDisposable
{
    // /var/tmp is shown here, so the rig's other folders are shown folders outside the working folder.
    private readonly SandboxRig _rig = new(hideSharedFolders: false);
    private readonly Dictionary<string, Socket> _listening = new(StringComparer.Ordinal);
    private readonly string _shown;

    public ClosingSocketProbeTests()
    {
        _shown = Directory.CreateDirectory(Path.Combine(_rig.Root, "shown")).FullName;
    }

    public void Dispose()
    {
        foreach (Socket socket in _listening.Values)
        {
            socket.Dispose();
        }

        _rig.Dispose();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Listen(string name)
    {
        string path = Path.Combine(_shown, name);
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listening.Add(path, socket);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
        return path;
    }

    private void Close(string path)
    {
        if (_listening.Remove(path, out Socket? socket))
        {
            socket.Dispose();
            File.Delete(path);
        }
    }

    /// <summary>The host with no sockets but those in this test's own folder: what others do changes no count and no refusal here.</summary>
    private HostSocketSources OwnSockets() => TestRunner.Only(_rig.Root, TestRunner.Sources(HostSocketSources.System with { SharedFolderCandidates = [] }));

    /// <summary>A runner whose sandbox tells <paramref name="looked"/> of each path it looks at, once it has the answer.</summary>
    private CommandRunner Runner(Action<string> looked, bool foundFirst = true)
    {
        HostSocketSources host = OwnSockets();
        HostSocketSources sources = host with { Files = table => new LookedAtFiles(host.Files(table), looked) };
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, sources, Landlock.Abi, SandboxRig.BuiltAppWrapper.Value, SandboxRig.BuiltAppForwarder.Value) { FoundFirst = First(foundFirst) };
        return new CommandRunner(sandbox, NullLogger.Instance) { Registries = new RegistryRoutes(Path.Combine(_rig.Root, "run"), new SystemRegistryNetwork(), TimeProvider.System) };
    }

    /// <summary>With false, the form past the first places (<see cref="ToolchainMounts.FoundFirst"/>): bwrap may leave an empty file or folder where something went, and still shows nothing.</summary>
    private static int First(bool foundFirst) => foundFirst ? ToolchainMounts.MostFoundFirst : 0;

    private Task<CommandResult> RunAsync(CommandRunner runner, string command) =>
        runner.RunAsync(_rig.Policy, command, _rig.Work, TimeSpan.FromSeconds(60), live: null, Token);

    private static string Kind(string path) => $"if [ -S '{path}' ]; then echo SOCKET; elif [ -f '{path}' ] && [ ! -s '{path}' ]; then echo covered; else echo none; fi";

    [Fact]
    public async Task A_command_runs_when_a_host_socket_closes_as_it_starts()
    {
        string closing = Listen("closing.sock");

        CommandResult result = await RunAsync(Runner(path => Close(path == closing ? path : string.Empty)), "echo ran; exit 7");

        File.Exists(closing).ShouldBeFalse();
        (result.SandboxFailure, result.ExitCode, result.Kept).ShouldBe((null, 7, "ran\n"), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task Every_socket_still_there_is_covered_when_one_closes_as_the_command_starts()
    {
        // No looser: the sockets that stay, and one that came with the close, are laid over as at any start.
        string closing = Listen("closing.sock");
        string staying = Listen("staying.sock");
        string? come = null;
        CommandRunner runner = Runner(path =>
        {
            if (path == closing && come is null)
            {
                Close(closing);
                come = Listen("come.sock");
            }
        });

        CommandResult result = await RunAsync(runner, Kind(staying) + "; " + Kind(Path.Combine(_shown, "come.sock")) + "; " + Kind(closing));

        result.Kept.ShouldBe("covered\ncovered\nnone\n", result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task The_self_test_passes_when_a_host_socket_closes_as_it_starts()
    {
        // Looked at once for the masks it checks, and again for its mounts: it closes after the second.
        string closing = Listen("closing.sock");
        int looks = 0;
        CommandRunner runner = Runner(path =>
        {
            if (path == closing && ++looks == 2)
            {
                Close(path);
            }
        });

        SandboxCheck check = await runner.CheckedAsync(() => (_rig.Policy, [_rig.Database]));

        (looks, check.Reason).ShouldBe((2, null));
    }

    [Fact]
    public async Task Sockets_that_never_stop_closing_refuse_the_command_and_do_not_say_commands_cannot_run_here()
    {
        int made = 0;
        string current = Listen("0.sock");
        CommandRunner runner = Runner(path =>
        {
            if (path == current)
            {
                Close(current);
                current = Listen(++made + ".sock");
            }
        });

        CommandResult result = await RunAsync(runner, "echo ran");

        (result.SandboxFailure, result.ForModel, result.Kept).ShouldBe(
            (SandboxReasons.HostSocketsClosing, SandboxMessages.For(SandboxReasons.HostSocketsClosing), string.Empty));
        made.ShouldBe(CommandRunner.MostStarts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_socket_that_closes_in_the_working_folder_as_a_command_starts_does_not_stop_it(bool foundFirst)
    {
        string path = Path.Combine(_rig.Work, "server.sock");
        using Socket server = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(path));
        server.Listen();

        CommandResult result = await RunAsync(Runner(looked => (looked == path ? server : null)?.Dispose(), foundFirst), "echo ran");

        LeftAt(path, foundFirst);
        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForUserOnly ?? result.ForModel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_command_runs_when_a_socket_in_its_folder_goes_with_its_own_folder_as_it_starts(bool foundFirst)
    {
        // As a self-test's host socket does, which is made in a folder of its own beside another self-test's.
        string folder = Directory.CreateDirectory(Path.Combine(_rig.Work, "gone")).FullName;
        string path = Path.Combine(folder, "s");
        using Socket server = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        server.Bind(new UnixDomainSocketEndPoint(path));
        server.Listen();

        CommandResult result = await RunAsync(
            Runner(looked =>
            {
                if (looked == path && Directory.Exists(folder))
                {
                    server.Dispose();
                    Directory.Delete(folder, recursive: true);
                }
            }, foundFirst), "echo ran");

        LeftAt(folder, foundFirst);
        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForUserOnly ?? result.ForModel);
    }

    /// <summary>Nothing is at <paramref name="place"/>, which went as the command started; without the bind that finds it first, at most empty files and folders.</summary>
    private static void LeftAt(string place, bool foundFirst)
    {
        if (foundFirst)
        {
            Path.Exists(place).ShouldBeFalse("bwrap must leave nothing in its place");
        }
        else if (Directory.Exists(place))
        {
            Directory.EnumerateFiles(place, "*", SearchOption.AllDirectories).ShouldAllBe(file => new FileInfo(file).Length == 0);
        }
        else if (File.Exists(place))
        {
            new FileInfo(place).Length.ShouldBe(0);
        }
    }

    // --- a listener and its connections (infosec M-1): one name and one file between them

    private static async Task<(Socket Client, Socket Accepted)> ConnectedAsync(Socket listener, string path)
    {
        Socket client = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await client.ConnectAsync(new UnixDomainSocketEndPoint(path), Token);
        return (client, await listener.AcceptAsync(Token));
    }

    /// <summary>The same for a credential file and a key store that a project which is a home folder holds, each alone or with the folder it is in.</summary>
    [Theory]
    [InlineData(".cargo/credentials.toml", ".cargo/credentials.toml", true)]
    [InlineData(".cargo/credentials.toml", ".cargo", true)]
    [InlineData(".aws/token", ".aws", true)]
    [InlineData(".nuget/NuGet/NuGet.Config", ".nuget/NuGet", true)]
    [InlineData(".nuget/NuGet/NuGet.Config", ".nuget", true)]
    [InlineData(".cargo/credentials.toml", ".cargo/credentials.toml", false)]
    [InlineData(".cargo/credentials.toml", ".cargo", false)]
    [InlineData(".aws/token", ".aws", false)]
    [InlineData(".nuget/NuGet/NuGet.Config", ".nuget/NuGet", false)]
    [InlineData(".nuget/NuGet/NuGet.Config", ".nuget", false)]
    public async Task A_mask_in_the_working_folder_that_goes_as_a_command_starts_leaves_nothing_behind(string made, string goes, bool foundFirst)
    {
        string path = Path.Combine(_rig.Work, made);
        string gone = Path.Combine(_rig.Work, goes);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "canary", Token);
        int looks = 0;
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, OwnSockets())
        {
            FoundFirst = First(foundFirst),
            GitFoldersHeld = () =>
            {
                if (looks++ > 0)
                {
                    return;
                }

                if (Directory.Exists(gone))
                {
                    Directory.Delete(gone, recursive: true);
                }
                else
                {
                    File.Delete(gone);
                }
            },
        };
        SandboxPolicy policy = CommandPolicy.For(_rig.Work, [], _rig.Work, _rig.Data, null, null);

        CommandResult result = await new CommandRunner(sandbox, NullLogger.Instance).RunAsync(policy, "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, Token);

        LeftAt(gone, foundFirst);
        (result.SandboxFailure, result.Kept).ShouldBe((null, "ran\n"), result.ForUserOnly ?? result.ForModel);
        looks.ShouldBeInRange(foundFirst ? 2 : 1, 2);
    }

    /// <summary>One that is another kind of thing by then: a folder with a secret where the credential file was, a file where the key store was. Neither is shown.</summary>
    [Theory]
    [InlineData(".cargo/credentials.toml", false, true)]
    [InlineData(".aws", true, true)]
    [InlineData(".cargo/credentials.toml", false, false)]
    [InlineData(".aws", true, false)]
    public async Task A_mask_replaced_by_the_other_kind_as_a_command_starts_is_never_shown(string masked, bool wasFolder, bool foundFirst)
    {
        string place = Path.Combine(_rig.Work, masked);
        string held = wasFolder ? Path.Combine(place, "token") : place;
        Directory.CreateDirectory(Path.GetDirectoryName(held)!);
        await File.WriteAllTextAsync(held, "canary", Token);
        int looks = 0;
        LinuxCommandSandbox sandbox = new(NullLogger<LinuxCommandSandbox>.Instance, OwnSockets())
        {
            FoundFirst = First(foundFirst),
            GitFoldersHeld = () =>
            {
                if (looks++ > 0)
                {
                    return;
                }

                if (wasFolder)
                {
                    Directory.Delete(place, recursive: true);
                    File.WriteAllText(place, "canary");
                }
                else
                {
                    File.Delete(place);
                    Directory.CreateDirectory(place);
                    File.WriteAllText(Path.Combine(place, "token"), "canary");
                }
            },
        };
        SandboxPolicy policy = CommandPolicy.For(_rig.Work, [], _rig.Work, _rig.Data, null, null);

        CommandResult result = await new CommandRunner(sandbox, NullLogger.Instance).RunAsync(
            policy, $"cat {masked} {masked}/token 2>/dev/null; echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, Token);

        (result.SandboxFailure, result.Kept, looks).ShouldBe((null, "ran\n", 2), "it is looked at again, and laid over as what it is now");
        File.ReadAllText(wasFolder ? place : Path.Combine(place, "token")).ShouldBe("canary");
    }

    [Fact]
    public async Task The_kernel_lists_an_accepted_connection_with_its_listeners_name_and_file_and_an_inode_of_its_own()
    {
        string path = Listen("service.sock");
        (Socket client, Socket accepted) = await ConnectedAsync(_listening[path], path);
        using Socket one = client;
        using Socket other = accepted;

        DiagSocket[] listed = [.. UnixDiag.Parse(HostSocketSources.System.Dump(UnixDiag.Request(1)), 1).Where(socket => socket.Name is byte[] name && System.Text.Encoding.UTF8.GetString(name) == path)];

        listed.Length.ShouldBe(2);
        listed.Select(socket => socket.SocketInode).Distinct().Count().ShouldBe(2);
        listed[0].FileInode.ShouldNotBeNull();
        (listed[1].FileInode, listed[1].FileDevice, listed[1].IsAbstract).ShouldBe((listed[0].FileInode, listed[0].FileDevice, false));
    }

    [Fact]
    public async Task A_moved_listener_whose_connection_closes_as_it_is_looked_for_still_refuses_the_command()
    {
        string path = Listen("service.sock");
        string moved = Path.Combine(Directory.CreateDirectory(Path.Combine(_rig.Root, "elsewhere")).FullName, "service.sock");
        (Socket client, Socket accepted) = await ConnectedAsync(_listening[path], path);
        File.Move(path, moved);

        CommandResult result = await RunAsync(
            Runner(looked =>
            {
                if (looked == path)
                {
                    client.Dispose();
                    accepted.Dispose();
                }
            }), "echo ran");

        (result.SandboxFailure, result.Kept).ShouldBe((SandboxReasons.HostSocketUnsafe, string.Empty), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public void A_listing_of_the_tests_own_sockets_holds_each_of_them_and_no_other_programs()
    {
        string own = Listen("own.sock");
        using Socket nameless = Nameless(out string gone);
        using SandboxRig another = new();
        using Socket other = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        other.Bind(new UnixDomainSocketEndPoint(Path.Combine(another.Root, "other.sock")));
        other.Listen();
        File.Delete(Path.Combine(another.Root, "other.sock"));

        UnixDiag.Parse(OwnSockets().Dump(UnixDiag.Request(1)), 1).Select(socket => System.Text.Encoding.UTF8.GetString(socket.Name!)).ShouldBe([own, gone], ignoreOrder: true);
    }

    // --- a program that ends: its socket's name removed, then the socket closed

    private CommandRunner Ending(string path, Socket socket, int closesAtDump, Func<int> dumped, out Func<int> looks)
    {
        int looked = 0;
        looks = () => looked;
        HostSocketSources host = OwnSockets();
        HostSocketSources sources = host with
        {
            Dump = request =>
            {
                if (dumped() == closesAtDump)
                {
                    socket.SafeHandle.Dispose();
                }

                return host.Dump(request);
            },
            Files = table => new LookedAtFiles(host.Files(table), at => looked += at == path ? 1 : 0),
        };
        return new CommandRunner(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, sources), NullLogger.Instance);
    }

    /// <summary>A listening socket whose name is gone already. Its handle alone is closed: the name is not removed twice.</summary>
    private Socket Nameless(out string path)
    {
        path = Path.Combine(_shown, "ending.sock");
        Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        socket.Bind(new UnixDomainSocketEndPoint(path));
        socket.Listen();
        File.Delete(path);
        return socket;
    }

    [Fact]
    public async Task A_command_runs_when_a_program_that_ends_has_removed_its_sockets_name_and_not_yet_closed_it()
    {
        using Socket socket = Nameless(out string path);
        int made = 0;

        // Listed by the first two dumps and still open in the two that ask again; closed before the next listing.
        CommandResult result = await RunAsync(Ending(path, socket, closesAtDump: 5, () => ++made, out Func<int> looks), "echo ran");

        (result.SandboxFailure, result.Kept, looks()).ShouldBe((null, "ran\n", 1), result.ForUserOnly ?? result.ForModel);
    }

    [Fact]
    public async Task A_socket_whose_name_is_gone_and_that_stays_open_refuses_after_a_bounded_number_of_listings()
    {
        using Socket socket = Nameless(out string path);
        int made = 0;

        CommandResult result = await RunAsync(Ending(path, socket, closesAtDump: -1, () => ++made, out Func<int> looks), "echo ran");

        (result.SandboxFailure, result.Kept, looks()).ShouldBe((SandboxReasons.HostSocketUnsafe, string.Empty, LinuxCommandSandbox.MostListings), result.ForUserOnly ?? result.ForModel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Who_holds_a_socket_is_looked_up_once_after_the_last_listing_and_a_stop_ends_it(bool stopped)
    {
        // Reading every process took most of a refusal's time when it was done for each listing.
        using CancellationTokenSource stop = new();
        using Socket socket = Nameless(out string path);
        HostSocketSources host = OwnSockets();
        int dumps = 0;
        List<int> readAt = [];
        HostSocketSources sources = host with
        {
            Dump = request =>
            {
                dumps++;
                return host.Dump(request);
            },
            Processes = token => new SystemProcessTable(list: Listing, stop: token),
        };
        CommandRunner runner = new(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, sources), NullLogger.Instance);

        Task<CommandResult> run = runner.RunAsync(_rig.Policy, "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, stop.Token);
        if (stopped)
        {
            await Should.ThrowAsync<OperationCanceledException>(() => run);
        }
        else
        {
            CommandResult result = await run;
            (result.SandboxFailure, result.Detail?.Socket?.Name, result.Detail?.Socket?.Holder?.Process).ShouldBe((SandboxReasons.HostSocketUnsafe, path, (uint)Environment.ProcessId), result.ForUserOnly ?? result.ForModel);
        }

        // Two dumps for each listing, and two more that ask again.
        readAt.ShouldBe([4 * LinuxCommandSandbox.MostListings]);

        IEnumerable<string> Listing(string proc)
        {
            readAt.Add(dumps);
            if (stopped)
            {
                stop.Cancel();
            }

            return TestRunner.Without(TestRunner.Ancestors.Value)(proc);
        }
    }

    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task A_stop_while_the_last_listing_asks_whether_a_socket_has_closed_is_a_stop(int stopsAtDump)
    {
        // Dumps 9 and 10 are the third listing, 11 and 12 ask again: nothing after them would see the stop.
        using CancellationTokenSource stop = new();
        using Socket socket = Nameless(out string path);
        int made = 0;
        CommandRunner runner = Ending(path, socket, closesAtDump: -1, Dumped, out _);

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(_rig.Policy, "echo ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, stop.Token));

        made.ShouldBe(stopsAtDump);

        int Dumped()
        {
            if (++made == stopsAtDump)
            {
                stop.Cancel();
            }

            return made;
        }
    }

    [Fact]
    public async Task A_stop_while_the_hosts_sockets_are_listed_starts_nothing()
    {
        using CancellationTokenSource stop = new();
        HostSocketSources host = TestRunner.Sources(HostSocketSources.System);
        int made = 0;
        HostSocketSources sources = host with
        {
            Dump = request =>
            {
                made++;
                stop.Cancel();
                return host.Dump(request);
            },
        };
        CommandRunner runner = new(new LinuxCommandSandbox(NullLogger<LinuxCommandSandbox>.Instance, sources), NullLogger.Instance);

        await Should.ThrowAsync<OperationCanceledException>(() => runner.RunAsync(_rig.Policy, "touch ran", _rig.Work, TimeSpan.FromSeconds(60), live: null, stop.Token));

        (made, File.Exists(Path.Combine(_rig.Work, "ran"))).ShouldBe((1, false));
    }

    // --- two runs with registry access at once

    /// <summary>A run with registry access that says it has started, waits on <paramref name="pipe"/>, then uses its proxy.</summary>
    private async Task<(Task<CommandResult> Running, Task Started)> HeldRunAsync(CommandRunner runner, SandboxPolicy policy, string pipe)
    {
        SandboxCheck check = await runner.CheckedAsync(() => (policy, [_rig.Database]), registries: true);
        check.Reason.ShouldBeNull(check.ForUserOnly);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult> running = runner.RunAsync(
            policy, $"echo started; read -r line < '{pipe}'; {AskProxy}", policy.WorkingDirectory, TimeSpan.FromMinutes(2), _ => started.TrySetResult(), Token);
        return (running, started.Task);
    }

    private const string AskProxy =
        "exec 4<>/dev/tcp/127.0.0.1/39119; printf 'CONNECT saffron-self-test.invalid:443 HTTP/1.1\\r\\n\\r\\n' >&4; IFS= read -r -t 10 line <&4; printf '%s\\n' \"${line%$'\\r'}\"";

    private const string Answered = "HTTP/1.1 403 Forbidden\n";

    private string Pipe()
    {
        string pipe = Path.Combine(_rig.Work, "go");
        using Process mkfifo = Process.Start("mkfifo", [pipe]);
        mkfifo.WaitForExit();
        mkfifo.ExitCode.ShouldBe(0);
        return pipe;
    }

    private SandboxPolicy Registries => _rig.Policy with { Registries = ["registry.npmjs.org"] };

    private static void SkipWithoutForwarder() =>
        Assert.SkipWhen(SandboxRig.BuiltAppForwarder.Value is null, "The app head is not built, so there is no forwarder: build Saffron.slnx first.");

    [Fact]
    public async Task Two_commands_with_registry_access_run_at_once_in_one_app()
    {
        SkipWithoutForwarder();
        string pipe = Pipe();
        string other = Directory.CreateDirectory(Path.Combine(_rig.Root, "other")).FullName;
        SandboxPolicy second = CommandPolicy.For(other, [], Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _rig.Data, null, null) with { Registries = Registries.Registries };
        (Task<CommandResult> running, Task started) = await HeldRunAsync(_rig.Runner, Registries, pipe);
        await Task.WhenAny(started, running);

        CommandResult beside = await _rig.Runner.RunAsync(second, AskProxy, other, TimeSpan.FromSeconds(60), live: null, Token);
        running.IsCompleted.ShouldBeFalse();
        await File.WriteAllTextAsync(pipe, "go\n", Token);
        CommandResult held = await running;

        (beside.SandboxFailure, beside.ExitCode, beside.Kept, beside.Registry?.RefusedCount).ShouldBe((null, 0, Answered, 1), beside.ForUserOnly ?? beside.ForModel);
        (held.SandboxFailure, held.ExitCode, held.Kept, held.Registry?.RefusedCount).ShouldBe((null, 0, "started\n" + Answered, 1), held.ForUserOnly ?? held.ForModel);
    }

    [Fact]
    public async Task Two_commands_with_registry_access_run_at_once_in_two_processes()
    {
        SkipWithoutForwarder();
        string pipe = Pipe();
        (Task<CommandResult> running, Task started) = await HeldRunAsync(_rig.Runner, Registries, pipe);
        await Task.WhenAny(started, running);

        // The other process is this test program again, running one probe with a rig, a proxy and a sandbox of its own.
        (int exit, string said) = await OtherProcessAsync(nameof(RegistryProbeTests) + "." + nameof(RegistryProbeTests.A_host_not_on_the_list_and_a_private_address_are_refused_through_the_forwarder_without_the_internet));
        running.IsCompleted.ShouldBeFalse();
        await File.WriteAllTextAsync(pipe, "go\n", Token);
        CommandResult held = await running;

        exit.ShouldBe(0, said);
        said.ShouldContain("Total: 1, Errors: 0, Failed: 0, Skipped: 0");
        (held.SandboxFailure, held.ExitCode, held.Kept, held.Registry?.RefusedCount).ShouldBe((null, 0, "started\n" + Answered, 1), held.ForUserOnly ?? held.ForModel);
    }

    private static async Task<(int Exit, string Said)> OtherProcessAsync(string method)
    {
        string runtime = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory().TrimEnd('/');
        ProcessStartInfo info = new(Path.GetFullPath(Path.Combine(runtime, "..", "..", "..", "dotnet"))) { UseShellExecute = false, RedirectStandardOutput = true, KillOnParentExit = true };
        foreach (string argument in (string[])[typeof(ClosingSocketProbeTests).Assembly.Location, "-method", typeof(ClosingSocketProbeTests).Namespace + "." + method, "-noColor"])
        {
            info.ArgumentList.Add(argument);
        }

        // Beside this one, which holds the lock.
        info.Environment[OneRunAtATime.Shared] = "1";
        using Process other = Process.Start(info)!;
        string said = await other.StandardOutput.ReadToEndAsync(Token);
        await other.WaitForExitAsync(Token);
        return (other.ExitCode, said);
    }

    /// <summary>The host's files, telling of each path looked at once its answer is had.</summary>
    private sealed class LookedAtFiles(IHostFiles host, Action<string> looked) : IHostFiles
    {
        public EntryStat? Lstat(string path)
        {
            EntryStat? found = host.Lstat(path);
            looked(path);
            return found;
        }

        public EntryStat? Lstat(byte[] path) => host.Lstat(path);

        public string? Resolved(string folder) => host.Resolved(folder);

        public EntryStat? Blocking(string path) => host.Blocking(path);

        public uint User => host.User;

        public IReadOnlyList<(byte[] Name, EntryStat Stat)> EntriesOf(string folder) => host.EntriesOf(folder);
    }
}
