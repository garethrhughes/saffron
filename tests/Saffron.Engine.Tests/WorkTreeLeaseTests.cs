using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Core.Commands;
using Saffron.Core.Hosting;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0023, infosec F-3: a project in a subfolder of its repository sees the rest of the work tree read-only, so its
/// commands hold the whole work tree; a thread in another subfolder of the same repository waits for them.
/// </summary>
public sealed class WorkTreeLeaseTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-tree-lease-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Two_threads_in_subfolders_of_one_work_tree_do_not_run_commands_at_the_same_time()
    {
        string tree = Directory.CreateDirectory(Path.Combine(_root, "repo")).FullName;
        string a = Directory.CreateDirectory(Path.Combine(tree, "a")).FullName;
        string b = Directory.CreateDirectory(Path.Combine(tree, "b")).FullName;
        string stop = Path.Combine(_root, "stop");
        NamedPipe.Make(stop);
        FakeCommandSandbox sandbox = new();
        EngineSignals signals = new();
        CommandRunner runner = new(sandbox, NullLogger.Instance, signals);

        TaskCompletionSource<Task<int>> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        sandbox.NextProgram = first;
        Task<CommandResult> holding = runner.RunAsync(Policy(a, tree), $"read line < '{stop}'", a, TimeSpan.FromMinutes(5), null, Token);
        await first.Task.WaitAsync(Patience.Limit, Token);

        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        signals.FolderQueued = () => queued.TrySetResult();
        Task<CommandResult> waiting = runner.RunAsync(Policy(b, tree), "true", b, TimeSpan.FromMinutes(5), null, Token);
        Task settled = await Task.WhenAny(waiting, queued.Task).WaitAsync(Patience.Limit, Token);

        await NamedPipe.WriteAsync(stop, "stop\n", Token);
        await Task.WhenAll(holding, waiting).WaitAsync(Patience.Limit, Token);
        settled.ShouldBe(queued.Task);
    }

    [Fact]
    public async Task A_command_begins_only_once_the_folder_is_its_own()
    {
        // Feature 0044, AC-8: one that waits for another thread's is not shown as running.
        string stop = Path.Combine(_root, "stop");
        NamedPipe.Make(stop);
        EngineSignals signals = new();
        CommandRunner runner = new(new FakeCommandSandbox(), NullLogger.Instance, signals);
        List<string> seen = [];
        CommandWatch Watch(string name, Action? began = null) => new(
            new CommandOutput(),
            text => Add(name + " printed " + text.TrimEnd()),
            () =>
            {
                Add(name + " began");
                began?.Invoke();
            });
        void Add(string what)
        {
            lock (seen)
            {
                seen.Add(what);
            }
        }

        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource queued = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<CommandResult> first = runner.RunWatchedAsync(Policy(_root, _root), $"read line < '{stop}'; echo 1", _root, TimeSpan.FromMinutes(5), Watch("first", running.SetResult), Token);
        await running.Task.WaitAsync(Patience.Limit, Token);
        signals.FolderQueued = () => queued.TrySetResult();
        Task<CommandResult> second = runner.RunWatchedAsync(Policy(_root, _root), "echo 2", _root, TimeSpan.FromMinutes(5), Watch("second"), Token);
        await queued.Task.WaitAsync(Patience.Limit, Token);
        Add("second waits");
        await NamedPipe.WriteAsync(stop, "stop\n", Token);
        await Task.WhenAll(first, second).WaitAsync(Patience.Limit, Token);

        seen.ShouldBe(["first began", "second waits", "first printed 1", "second began", "second printed 2"]);
    }

    private static SandboxPolicy Policy(string work, string tree) =>
        new(work, [], [], new Dictionary<string, string> { ["PATH"] = "/usr/bin:/bin" }) { ReadOnlyAround = [tree] };
}
