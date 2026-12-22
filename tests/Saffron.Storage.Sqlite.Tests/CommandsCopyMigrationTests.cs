using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Slice 4b's script (feature 0016, section 6; ADR 0058, point 6): a workflow thread's copy of the project's <c>.saffron/commands.yml</c>.</summary>
public sealed class CommandsCopyMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_tenth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[9].Name.ShouldBe("0010_commands_copy");
        MigrationScripts.ShippedSha256[10].ShouldBe(MigrationScripts.Embedded[9].Sha256);
    }

    [Fact]
    public async Task A_slice_4a_database_keeps_its_copies_and_takes_a_commands_row()
    {
        WorkflowCopyRecord before = Copy("t1", commands: null);
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(9)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
            await old.WriteAsync(new WriteCommand([new InsertWorkflowCopy(before)], Flush: true), Token);
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t2")), new InsertWorkflowCopy(Copy("t2", File("commands.yml", "check: make\n")))], Flush: true), Token);

        read.Copy.Agents.Single().Name.ShouldBe("developer");
        read.Copy.Skills.Single().Name.ShouldBe("rules");
        read.Copy.Commands.ShouldBeNull();
        (await store.ReadWorkflowThreadAsync("t2", Token))!.Copy.Commands.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_workflow_copy_with_the_projects_commands_reads_them_back()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DefinitionFileCopy commands = File("commands.yml", "# Mine.\ncheck: make check\n");

        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(Copy("t1", commands))], Flush: true), Token);
        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;

        read.Copy.Commands.ShouldNotBeNull();
        read.Copy.Commands.Hash.ShouldBe(commands.Hash);
        read.Copy.Commands.Bytes.ShouldBe(commands.Bytes);
        read.Copy.FileMissing.ShouldBeFalse();
        read.Copy.Skills.Single().Name.ShouldBe("rules");
    }

    [Fact]
    public async Task A_commands_copy_whose_content_is_gone_reads_as_missing()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(Copy("t1", File("commands.yml", "check: make\n")))], Flush: true), Token);
        _fixture.Execute("DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'commands')");

        (await store.ReadWorkflowThreadAsync("t1", Token))!.Copy.FileMissing.ShouldBeTrue();
    }

    [Fact]
    public async Task Deleting_the_thread_deletes_its_commands_content_and_keeps_another_threads()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand(
            [new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(Copy("t1", File("commands.yml", "check: make\n"))),
             new InsertThread(_fixture.Thread("t2")), new InsertWorkflowCopy(Copy("t2", File("commands.yml", "check: other\n")))],
            Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        _fixture.Count("definition_content", "bytes = CAST('check: make\n' AS BLOB)").ShouldBe(0);
        (await store.ReadWorkflowThreadAsync("t2", Token))!.Copy.Commands!.Bytes.ShouldBe(Encoding.UTF8.GetBytes("check: other\n"));
    }

    private static WorkflowCopyRecord Copy(string thread, DefinitionFileCopy? commands) =>
        new WorkflowCopyRecord(
            thread, "cycle", "project", File("cycle.yml", "name: Cycle " + thread), [new AgentCopyRecord("developer", "project", File("developer.md", "dev"))],
            [new SkillCopyRecord("rules", "project", "manifest", [File("SKILL.md", "rules")])], "{}")
        {
            Commands = commands,
        };

    private static DefinitionFileCopy File(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return new DefinitionFileCopy(path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes);
    }
}
