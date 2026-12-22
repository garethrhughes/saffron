using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Feature 0037 (ADR 0077, points 11 and 13): which title a thread has, its task's first line or the short name the small model
/// gave it, and the remembered selection, which goes.
/// </summary>
public sealed class TitleSourceMigrationTests : IAsyncDisposable
{
    private const int Before = 15;

    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_sixteenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[Before].Name.ShouldBe("0016_title_source");
        MigrationScripts.ShippedSha256[Before + 1].ShouldBe(MigrationScripts.Embedded[Before].Sha256);
    }

    [Fact]
    public async Task A_thread_from_before_reads_as_its_first_line_with_nothing_else_changed()
    {
        await OldDatabaseAsync("INSERT INTO thread (id, title, state, provider_id, model_alias, created_at, updated_at) VALUES ('t1', 'Fix the login', 'done', 'provider', 'model', 1000, 2000)");

        SqliteThreadStore store = await _fixture.OpenAsync();

        ThreadRecord thread = (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem();
        thread.TitleSource.ShouldBe(ThreadTitleSource.FirstLine);
        (thread.Title, thread.CreatedAt.ToUnixTimeMilliseconds(), thread.UpdatedAt.ToUnixTimeMilliseconds()).ShouldBe(("Fix the login", 1000L, 2000L));
    }

    [Fact]
    public async Task The_remembered_selection_is_gone_and_the_other_settings_stay()
    {
        await OldDatabaseAsync("INSERT INTO setting (key, value_json, updated_at) VALUES ('workspace.selection', '{\"kind\":\"new\"}', 1), ('sandbox.registry_access', 'false', 1)");

        SqliteThreadStore store = await _fixture.OpenAsync();

        (await store.ReadSettingAsync("workspace.selection", Token)).ShouldBeNull();
        (await store.ReadSettingAsync("sandbox.registry_access", Token)).ShouldBe("false");
    }

    [Fact]
    public async Task A_new_threads_title_is_its_first_line_until_it_is_named_and_the_name_lasts()
    {
        await using (SqliteThreadStore store = await _fixture.OpenAsync())
        {
            await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThread(_fixture.Thread("t2"))], Flush: true), Token);
            (await store.ReadThreadsAsync(Token)).Select(thread => thread.TitleSource).ShouldBe([ThreadTitleSource.FirstLine, ThreadTitleSource.FirstLine]);

            await store.WriteAsync(new WriteCommand([new SetThreadTitle("t1", "Fix the login redirect")], Flush: true), Token);
        }

        SqliteThreadStore again = _fixture.Create();
        (await again.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        (await again.ReadThreadsAsync(Token)).Select(thread => (thread.Id, thread.TitleSource))
            .ShouldBe([("t1", ThreadTitleSource.Named), ("t2", ThreadTitleSource.FirstLine)]);
    }

    [Fact]
    public async Task A_thread_written_as_named_reads_as_named()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1") with { TitleSource = ThreadTitleSource.Named })], Flush: true), Token);

        (await store.ReadThreadsAsync(Token)).ShouldHaveSingleItem().TitleSource.ShouldBe(ThreadTitleSource.Named);
    }

    [Fact]
    public async Task Any_other_source_is_refused_by_the_table()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);

        Should.Throw<Microsoft.Data.Sqlite.SqliteException>(() => _fixture.Execute("UPDATE thread SET title_source = 'user' WHERE id = 't1'"))
            .Message.ShouldContain("CHECK");
    }

    /// <summary>A database as the last version left it, with <paramref name="rows"/> in it.</summary>
    private async Task OldDatabaseAsync(string rows)
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(Before)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        }

        _fixture.Execute(rows);
    }
}
