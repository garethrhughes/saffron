using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Saffron.Storage.Sqlite;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// One engine per data folder. A second one, however it is reached (a second launch, a second window in the
/// same process), is refused before it opens the database, and the first is not disturbed.
/// </summary>
public sealed class SingleEngineTests : IAsyncDisposable
{
    private readonly EngineFixture _fixture = new();
    private readonly List<SaffronEngine> _others = [];

    public async ValueTask DisposeAsync()
    {
        foreach (SaffronEngine other in _others)
        {
            await other.StopAsync(CancellationToken.None);
        }

        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task A_second_engine_on_the_same_folder_is_refused_and_the_first_is_unaffected()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Wait(hold).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync();
        await hold.Reached;

        SaffronEngine second = Another();
        EngineStart refused = await second.StartAsync(TestContext.Current.CancellationToken);

        refused.Outcome.ShouldBe(EngineStartOutcome.AlreadyRunning);
        Should.Throw<InvalidOperationException>(() => second.Workspace.ObserveAsync(TestContext.Current.CancellationToken));
        _fixture.Column("SELECT state FROM thread").ShouldBe(["working"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'error'").ShouldBe(["0"]);
        hold.Release();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);
        Directory.Exists(_fixture.Paths.ScratchDirectory(thread.Value)).ShouldBeTrue();
    }

    [Fact]
    public async Task The_lock_is_let_go_of_when_the_engine_stops()
    {
        await _fixture.StartAsync();
        SaffronEngine second = Another();
        (await second.StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.AlreadyRunning);

        await _fixture.Engine.StopAsync(TestContext.Current.CancellationToken);

        (await Another().StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.Ready);
    }

    [Fact]
    public async Task An_engine_that_could_not_start_does_not_keep_the_lock()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.StopAsync(TestContext.Current.CancellationToken);
        _fixture.Execute("INSERT INTO schema_version (version, applied_at, script_sha256) VALUES (999, 0, 'from the future')");
        (await Another().StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.DatabaseNewerThanApp);
        _fixture.Execute("DELETE FROM schema_version WHERE version = 999");

        (await Another().StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.Ready);
    }

    /// <summary>
    /// The lock belongs to the process that took it. Another process holding it is refused to; when that process
    /// is killed, with no chance to let go, the operating system lets go for it. The other process here is the
    /// <c>flock</c> tool holding the same file the way the engine does. <c>--close</c> keeps the lock with
    /// <c>flock</c> alone: without it the command it forks inherits the locked descriptor, so the lock outlived
    /// <c>flock</c> until that child was gone too, and a check made as soon as <c>flock</c> had exited could still
    /// find it held. That race failed the test once under load (2026-12-01).
    /// </summary>
    [Fact]
    public async Task Another_process_holding_the_lock_is_respected_and_its_death_frees_it()
    {
        Assert.SkipWhen(!OperatingSystem.IsLinux() || !File.Exists("/usr/bin/flock"), "Needs Linux and /usr/bin/flock to hold the lock from another process.");

        Directory.CreateDirectory(_fixture.Paths.DataDirectory);
        string lockFile = Path.Combine(_fixture.Paths.DataDirectory, DataFolderLock.FileName);
        // The child holds the lock until this test kills it: `sleep 300` is how it stays alive, not a wait of the test's.
        ProcessStartInfo start = new("/usr/bin/flock") { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (string argument in (string[])["--exclusive", "--nonblock", "--close", lockFile, "/bin/sh", "-c", "echo ready; exec sleep 300"])
        {
            start.ArgumentList.Add(argument);
        }

        using Process holder = Process.Start(start)!;
        try
        {
            // flock runs the command only once it holds the lock: the command's first line is the definite moment.
            (await holder.StandardOutput.ReadLineAsync(TestContext.Current.CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken))
                .ShouldBe("ready");

            (await Another().StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.AlreadyRunning);

            holder.Kill(entireProcessTree: true);
            await holder.WaitForExitAsync(TestContext.Current.CancellationToken);

            (await Another().StartAsync(TestContext.Current.CancellationToken)).Outcome.ShouldBe(EngineStartOutcome.Ready);
        }
        finally
        {
            if (!holder.HasExited)
            {
                holder.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>An engine of its own on the fixture's folder, with the real lock.</summary>
    private SaffronEngine Another()
    {
        SqliteThreadStore store = new(new SqliteStoreOptions { DatabaseFile = _fixture.Paths.DatabaseFile, Scripts = TestScripts.All }, TimeProvider.System, NullLogger<SqliteThreadStore>.Instance);
        SaffronEngine engine = new(new EngineOptions(_fixture.Paths, _fixture.LogDirectory), store, _fixture.Provider, _fixture.Secrets, TimeProvider.System, NullLoggerFactory.Instance);
        _others.Add(engine);
        return engine;
    }
}
