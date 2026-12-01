using Saffron.Contracts.Common;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Hosting;
using Saffron.Core.Providers;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Start, stop, the calls that have no effect, and what never reaches a file (feature brief 0001, AC-14).</summary>
public sealed class LifecycleAndRedactionTests : IAsyncDisposable
{
    private const string Canary = "canary-phrase-ocelot-zephyr-9920";

    private static readonly ThreadId Unknown = new("0193a6f0c0de7000a000000000000000");

    private readonly EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_seeded_token_is_found_nowhere_but_the_keychain_and_no_message_text_is_in_a_log()
    {
        await _fixture.StartAsync();
        TurnGate hold = new();
        _fixture.Provider.Enqueue(FakeTurn.Reply("A reply that repeats the " + Canary));
        _fixture.Provider.Enqueue(FakeTurn.Fails(RunErrorKind.ProviderError));
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(new MessageStarted()).Emit(new TextDelta("Cut off with the " + Canary)).Wait(hold));
        ThreadId thread = await _fixture.RunThreadAsync("A question with the " + Canary);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await _fixture.Engine.Threads.SendAsync(thread, "Again, " + Canary, TestContext.Current.CancellationToken);
            await view.WaitForStateAsync(ThreadState.Failed);
            await _fixture.Engine.Threads.SendAsync(thread, "And again, " + Canary, TestContext.Current.CancellationToken);
            await hold.Reached;
            await _fixture.Engine.Threads.PauseAsync(thread, TestContext.Current.CancellationToken);
        }

        await _fixture.Engine.Workspace.SaveDraftAsync(new ScratchpadSource(), "A draft with the " + Canary, TestContext.Current.CancellationToken);
        await _fixture.Engine.Providers.SaveCredentialAsync(new ProviderId("fake"), "fake-token", new SecretText(EngineFixture.SeededToken), TestContext.Current.CancellationToken);
        await _fixture.Engine.Providers.RefreshAsync(new ProviderId("fake"), mayPrompt: false, TestContext.Current.CancellationToken);
        await _fixture.RestartAsync();
        await _fixture.CloseAsync();

        // The token: in the keychain, and in no file Saffron wrote: database, write-ahead log, logs, scratch or provider folder.
        _fixture.Secrets.Peek(_fixture.Provider.CredentialKind.Key).ShouldBe(EngineFixture.SeededToken);
        EngineFixture.FilesContaining(_fixture.Root, EngineFixture.SeededToken).ShouldBeEmpty();

        // The text: in the database, as it must be, and in no log file.
        string[] logs = Directory.GetFiles(_fixture.LogDirectory);
        logs.ShouldNotBeEmpty();
        string.Concat(logs.Select(File.ReadAllText)).ShouldContain("Turn ended");
        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, _fixture.Root).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.Paths.DataDirectory, Canary).ShouldContain("saffron.db");
    }

    [Fact]
    public async Task Log_lines_of_a_turn_carry_the_thread_the_run_and_the_step()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        string runId = _fixture.Column("SELECT json_extract(payload_json, '$.run_id') FROM event WHERE kind = 'step_started'").ShouldHaveSingleItem();
        string step = _fixture.Column("SELECT step_execution_id FROM event WHERE kind = 'step_started'").ShouldHaveSingleItem();
        await _fixture.CloseAsync();

        string turnEnded = Directory.GetFiles(_fixture.LogDirectory).SelectMany(File.ReadAllLines).Single(line => line.Contains("Turn ended", StringComparison.Ordinal));

        turnEnded.ShouldContain($"\"threadId\":\"{thread.Value}\"");
        turnEnded.ShouldContain($"\"runId\":\"{runId}\"");
        turnEnded.ShouldContain($"\"stepExecutionId\":\"{step}\"");
    }

    [Fact]
    public async Task Before_the_engine_is_ready_every_service_call_is_refused()
    {
        SaffronEngine engine = _fixture.Create();

        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.StartAsync(new ScratchpadSource(), "Hello", TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.SendAsync(Unknown, "Hello", TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.PauseAsync(Unknown, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.DeleteAsync(Unknown, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.ReadOlderAsync(Unknown, 1, 1, TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.ReadOlderEventsAsync(Unknown, 1, 1, TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => engine.Threads.ObserveAsync(Unknown, 1, TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => engine.Threads.ObserveEventLogAsync(Unknown, 1, TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => engine.Workspace.ObserveAsync(TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => engine.Workspace.ObserveNewThreadAsync(new ScratchpadSource(), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Workspace.SelectAsync(new NewThreadSelected(new ScratchpadSource()), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Workspace.SaveDraftAsync(new ScratchpadSource(), "x", TestContext.Current.CancellationToken));
        Should.Throw<InvalidOperationException>(() => engine.Providers.ObserveAsync(TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Providers.SaveCredentialAsync(new ProviderId("fake"), "fake-token", new SecretText("x"), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Providers.DisconnectAsync(new ProviderId("fake"), TestContext.Current.CancellationToken));
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Providers.RefreshAsync(new ProviderId("fake"), false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task After_the_engine_has_stopped_a_service_call_is_refused_and_open_streams_end()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        SaffronEngine engine = _fixture.Engine;

        await engine.StopAsync(TestContext.Current.CancellationToken);

        await view.WaitForAsync(seen => seen.Completed);
        await Should.ThrowAsync<InvalidOperationException>(() => engine.Threads.SendAsync(thread, "Hello", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Start_reports_ready_with_the_log_folder_and_can_be_called_once()
    {
        EngineStart start = await _fixture.StartAsync();

        start.ShouldBe(new EngineStart(EngineStartOutcome.Ready, _fixture.LogDirectory));
        await Should.ThrowAsync<InvalidOperationException>(() => _fixture.Engine.StartAsync(TestContext.Current.CancellationToken));
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_data_folders_are_made_for_the_owner_only()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Folder modes are checked on Unix only.");

        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();

        UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        foreach (string folder in (string[])[_fixture.Paths.DataDirectory, _fixture.Paths.ScratchRoot, _fixture.Paths.ProviderRoot, _fixture.Paths.ScratchDirectory(thread.Value), _fixture.LogDirectory])
        {
            File.GetUnixFileMode(folder).ShouldBe(ownerOnly, folder);
        }

        // The database with its write-ahead log and shared-memory files, and every log file.
        string[] files = [.. Directory.GetFiles(_fixture.Paths.DataDirectory, "saffron.db*"), .. Directory.GetFiles(_fixture.LogDirectory)];
        files.Select(Path.GetFileName).ShouldContain("saffron.db-wal");
        files.Select(Path.GetFileName).ShouldContain("saffron.db-shm");
        files.Length.ShouldBeGreaterThanOrEqualTo(4);
        foreach (string file in files)
        {
            File.GetUnixFileMode(file).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite, file);
        }
    }

    [Fact]
    public async Task A_database_from_a_newer_app_stops_the_engine_from_starting()
    {
        await _fixture.StartAsync();
        await _fixture.Engine.StopAsync(TestContext.Current.CancellationToken);
        using (Microsoft.Data.Sqlite.SqliteConnection connection = new($"Data Source={_fixture.Paths.DatabaseFile};Pooling=False"))
        {
            connection.Open();
            using Microsoft.Data.Sqlite.SqliteCommand command = connection.CreateCommand();
            command.CommandText = "INSERT INTO schema_version (version, applied_at, script_sha256) VALUES (999, 0, 'from the future')";
            command.ExecuteNonQuery();
        }

        SaffronEngine engine = _fixture.Create();
        EngineStart start = await engine.StartAsync(TestContext.Current.CancellationToken);

        start.Outcome.ShouldBe(EngineStartOutcome.DatabaseNewerThanApp);
        Should.Throw<InvalidOperationException>(() => engine.Workspace.ObserveAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_thread_for_a_project_that_is_not_listed_is_refused()
    {
        await _fixture.StartAsync();

        (await _fixture.Engine.Threads.StartAsync(new ProjectSource("p1"), "Hello", TestContext.Current.CancellationToken)).ShouldBe(new ThreadRefused(SendBlock.ProjectMissing));

        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task Calls_that_name_a_thread_that_does_not_exist_have_no_effect()
    {
        await _fixture.StartAsync();
        IThreadService threads = _fixture.Engine.Threads;

        await threads.DeleteAsync(Unknown, TestContext.Current.CancellationToken);
        await threads.PauseAsync(Unknown, TestContext.Current.CancellationToken);
        (await threads.SendAsync(Unknown, "Hello", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
        (await threads.ReadOlderAsync(Unknown, long.MaxValue, 10, TestContext.Current.CancellationToken)).ShouldSatisfyAllConditions(page => page.Items.ShouldBeEmpty(), page => page.HasOlder.ShouldBeFalse());
        (await threads.ReadOlderEventsAsync(Unknown, long.MaxValue, 10, TestContext.Current.CancellationToken)).ShouldSatisfyAllConditions(page => page.Rows.ShouldBeEmpty(), page => page.HasOlder.ShouldBeFalse());
        List<ThreadDeltaBatch> batches = [];
        await foreach (ThreadDeltaBatch batch in threads.ObserveAsync(Unknown, 10, TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        batches.ShouldHaveSingleItem().Deltas.ShouldHaveSingleItem().ShouldBeOfType<ThreadRemoved>();
        _fixture.Provider.Requests.ShouldBeEmpty();
        _fixture.Column("SELECT count(*) FROM thread").ShouldBe(["0"]);
    }

    [Fact]
    public async Task A_deleted_thread_behaves_as_one_that_never_existed()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);

        await _fixture.Engine.Threads.DeleteAsync(thread, TestContext.Current.CancellationToken);
        (await _fixture.Engine.Threads.SendAsync(thread, "Hello", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
        ThreadDeltaBatch only = await TurnTests.FirstAsync(_fixture.Engine.Threads.ObserveAsync(thread, 10, TestContext.Current.CancellationToken));

        only.Deltas.ShouldHaveSingleItem().ShouldBeOfType<ThreadRemoved>();
        _fixture.Provider.Requests.Count.ShouldBe(1);
    }
}
