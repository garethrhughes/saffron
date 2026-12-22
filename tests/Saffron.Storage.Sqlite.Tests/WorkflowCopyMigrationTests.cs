using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Slice 4a's script: a workflow thread's copy, its cursor and its step sessions (feature 0013, sections 3 and 4.1; AC-4).</summary>
public sealed class WorkflowCopyMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_ninth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[8].Name.ShouldBe("0009_workflow_copy");
        MigrationScripts.ShippedSha256[9].ShouldBe(MigrationScripts.Embedded[8].Sha256);
    }

    [Fact]
    public async Task A_slice_3_database_with_an_agent_thread_gains_the_tables_and_keeps_its_copy()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(8)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            _fixture.InsertOldThread("t1");
            await old.WriteAsync(new WriteCommand([new InsertThreadCopy(new ThreadCopyRecord("t1", "developer", "project", File("developer.md", "dev"), []))], Flush: true), Token);
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('thread_workflow', 'thread_step_session')").ShouldBe(2);
        (await store.ReadThreadCopyAsync("t1", Token))!.AgentName.ShouldBe("developer");
        (await store.ReadWorkflowThreadAsync("t1", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_workflow_copy_reads_back_with_its_agents_skills_cursor_and_sessions()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DefinitionFileCopy workflow = File("cycle.yml", "name: Cycle");
        WorkflowCopyRecord copy = new(
            "t1", "cycle", "home", workflow,
            [new AgentCopyRecord("developer", "project", File("developer.md", "dev")), new AgentCopyRecord("reviewer", "home", File("reviewer.md", "rev"))],
            [new SkillCopyRecord("rules", "project", "manifest", [File("SKILL.md", "rules")])],
            "{\"path\":[0]}");

        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(copy)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new SetWorkflowCursor("t1", "{\"path\":[1]}"), new SetStepSession("t1", "developer", "s-1"), new SetStepSession("t1", "reviewer", "s-2")], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new SetStepSession("t1", "developer", "s-3"), new SetStepSession("t1", "reviewer", null)], Flush: true), Token);

        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;

        read.Copy.Name.ShouldBe("cycle");
        read.Copy.Root.ShouldBe("home");
        read.Copy.File.Bytes.ShouldBe(workflow.Bytes);
        read.Copy.CursorJson.ShouldBe("{\"path\":[1]}");
        read.Copy.Agents.Select(agent => (agent.Name, agent.Root, Encoding.UTF8.GetString(agent.File.Bytes))).ShouldBe([("developer", "project", "dev"), ("reviewer", "home", "rev")]);
        read.Copy.Skills.Single().Files.Single().Path.ShouldBe("SKILL.md");
        read.Sessions.ShouldBe(new Dictionary<string, string> { ["developer"] = "s-3" });
        (await store.ReadThreadCopyAsync("t1", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_workflow_copy_whose_workflow_content_is_gone_reads_as_missing_infosec_M1()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        WorkflowCopyRecord copy = new("t1", "cycle", "project", File("cycle.yml", "w"), [new AgentCopyRecord("developer", "project", File("developer.md", "d"))], [], "{}");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(copy)], Flush: true), Token);
        _fixture.Execute("DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_workflow)");

        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;

        read.Copy.FileMissing.ShouldBeTrue();
    }

    [Fact]
    public async Task A_workflow_copy_whose_agent_content_is_gone_reads_as_missing_infosec_M1()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        WorkflowCopyRecord copy = new("t1", "cycle", "project", File("cycle.yml", "w"), [new AgentCopyRecord("developer", "project", File("developer.md", "d"))], [], "{}");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(copy)], Flush: true), Token);
        _fixture.Execute("DELETE FROM definition_content WHERE hash = (SELECT hash FROM thread_definition WHERE kind = 'agent')");

        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;

        read.Copy.FileMissing.ShouldBeTrue();
    }

    [Fact]
    public async Task Deleting_a_workflow_thread_deletes_its_rows_and_content()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        WorkflowCopyRecord copy = new("t1", "cycle", "project", File("cycle.yml", "w"), [new AgentCopyRecord("developer", "project", File("developer.md", "d"))], [], "{}");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(copy), new SetStepSession("t1", "developer", "s")], Flush: true), Token);
        _fixture.Count("definition_content").ShouldBe(2);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        (await store.ReadWorkflowThreadAsync("t1", Token)).ShouldBeNull();
        _fixture.Count("thread_workflow").ShouldBe(0);
        _fixture.Count("thread_step_session").ShouldBe(0);
        _fixture.Count("definition_content").ShouldBe(0);
    }

    private static DefinitionFileCopy File(string path, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        return new DefinitionFileCopy(path, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes);
    }
}
