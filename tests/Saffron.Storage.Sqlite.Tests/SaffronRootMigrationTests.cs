using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>
/// Slice 4b's script for Saffron's own root (feature 0016, section 9; ADR 0058, point 9): a thread's copy of a shipped agent
/// or workflow keeps the root it came from, <c>saffron</c>, as a project's or home one does.
/// </summary>
public sealed class SaffronRootMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_eleventh_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[10].Name.ShouldBe("0011_saffron_root");
        MigrationScripts.ShippedSha256[11].ShouldBe(MigrationScripts.Embedded[10].Sha256);
    }

    [Fact]
    public async Task A_database_from_before_keeps_its_copies_and_takes_a_copy_from_Saffrons_root()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(10)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
            await old.WriteAsync(new WriteCommand([new InsertWorkflowCopy(Copy("t1", "home", File("commands.yml", "check: make\n")))], Flush: true), Token);
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t2")), new InsertWorkflowCopy(Copy("t2", "saffron", commands: null))], Flush: true), Token);

        WorkflowThreadRecord before = (await store.ReadWorkflowThreadAsync("t1", Token))!;
        WorkflowThreadRecord shipped = (await store.ReadWorkflowThreadAsync("t2", Token))!;
        (before.Copy.Root, before.Copy.Agents.Single().Root, before.Copy.Commands is not null).ShouldBe(("home", "home", true));
        (shipped.Copy.Root, shipped.Copy.Agents.Single().Root).ShouldBe(("saffron", "saffron"));
    }

    [Fact]
    public async Task A_root_of_any_other_name_is_still_refused()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();

        await Should.ThrowAsync<StoreWriteException>(async () => await store.WriteAsync(
            new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(Copy("t1", "elsewhere", commands: null))], Flush: true), Token));
    }

    private static WorkflowCopyRecord Copy(string thread, string root, DefinitionFileCopy? commands) =>
        new WorkflowCopyRecord(
            thread, "build-with-review", root, File("build-with-review.yml", "name: Build " + thread), [new AgentCopyRecord("developer", root, File("developer.md", "dev " + thread))],
            [], "{}")
        {
            Commands = commands,
        };

    private static DefinitionFileCopy File(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return new DefinitionFileCopy(path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes);
    }
}
