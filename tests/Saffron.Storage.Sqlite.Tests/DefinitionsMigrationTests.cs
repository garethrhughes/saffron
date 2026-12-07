using System.Security.Cryptography;
using System.Text;
using Saffron.Core.Storage;
using Saffron.Storage.Sqlite.Migrations;
using Shouldly;
using Xunit;

namespace Saffron.Storage.Sqlite.Tests;

/// <summary>Slice 3a's script and the thread's copy (feature 0007, section 3; AC-6, AC-9).</summary>
public sealed class DefinitionsMigrationTests : IAsyncDisposable
{
    private readonly StoreFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void The_script_is_the_sixth_and_its_hash_is_in_the_shipped_list()
    {
        MigrationScripts.Embedded[5].Name.ShouldBe("0006_definitions");
        MigrationScripts.ShippedSha256[6].ShouldBe(MigrationScripts.Embedded[5].Sha256);
    }

    [Fact]
    public async Task A_slice_2_database_with_a_thread_gains_the_tables_and_the_thread_has_no_copy()
    {
        await using (SqliteThreadStore old = _fixture.Create([.. MigrationScripts.Embedded.Take(5)]))
        {
            (await old.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);
            await old.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1"))], Flush: true), Token);
        }

        SqliteThreadStore store = _fixture.Create();
        (await store.OpenAsync(Token)).ShouldBe(StoreOpenOutcome.Ready);

        _fixture.Count("sqlite_master", "type = 'table' AND name IN ('definition_content', 'thread_definition', 'thread_definition_file')").ShouldBe(3);
        (await store.ReadThreadCopyAsync("t1", Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_copy_reads_back_whole_and_shared_content_is_stored_once()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DefinitionFileCopy shared = File("SKILL.md", "shared skill");
        ThreadCopyRecord first = Copy("t1", "agent one", Skill("rules", shared, File("notes/a.md", "a")));
        ThreadCopyRecord second = Copy("t2", "agent two", Skill("rules", shared));
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThreadCopy(first)], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t2")), new InsertThreadCopy(second)], Flush: true), Token);

        ThreadCopyRecord read = (await store.ReadThreadCopyAsync("t1", Token))!;

        read.AgentName.ShouldBe("developer");
        read.AgentRoot.ShouldBe("project");
        read.AgentFile.Bytes.ShouldBe(first.AgentFile.Bytes);
        read.AgentFile.Hash.ShouldBe(first.AgentFile.Hash);
        read.Skills.Single().Files.Select(file => (file.Path, Encoding.UTF8.GetString(file.Bytes))).ShouldBe([("SKILL.md", "shared skill"), ("notes/a.md", "a")], ignoreOrder: true);
        _fixture.Count("definition_content").ShouldBe(4);
    }

    [Fact]
    public async Task A_copy_whose_skill_file_content_is_gone_keeps_the_file_and_reads_as_missing_infosec_L2()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThreadCopy(Copy("t1", "agent", Skill("rules", File("SKILL.md", "skill"), File("notes/a.md", "a"))))], Flush: true), Token);
        _fixture.Execute($"DELETE FROM definition_content WHERE hash = '{Hash("a")}'");

        ThreadCopyRecord read = (await store.ReadThreadCopyAsync("t1", Token))!;

        (read.SkillFileMissing, read.Skills.Single().Files.Count).ShouldBe((true, 2));
    }

    [Fact]
    public async Task A_workflow_copy_whose_skill_file_content_is_gone_reads_as_missing_infosec_L2()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        WorkflowCopyRecord copy = new(
            "t1", "cycle", "project", File("cycle.yml", "w"), [new AgentCopyRecord("developer", "project", File("developer.md", "d"))],
            [Skill("rules", File("SKILL.md", "skill"), File("notes/a.md", "a"))], "{}");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertWorkflowCopy(copy)], Flush: true), Token);
        _fixture.Execute($"DELETE FROM definition_content WHERE hash = '{Hash("a")}'");

        WorkflowThreadRecord read = (await store.ReadWorkflowThreadAsync("t1", Token))!;

        read.Copy.FileMissing.ShouldBeTrue();
    }

    [Fact]
    public async Task Deleting_a_thread_deletes_its_copy_and_only_content_no_other_thread_uses()
    {
        SqliteThreadStore store = await _fixture.OpenAsync();
        DefinitionFileCopy shared = File("SKILL.md", "shared skill");
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t1")), new InsertThreadCopy(Copy("t1", "agent one", Skill("rules", shared, File("only-one.md", "x"))))], Flush: true), Token);
        await store.WriteAsync(new WriteCommand([new InsertThread(_fixture.Thread("t2")), new InsertThreadCopy(Copy("t2", "agent two", Skill("rules", shared)))], Flush: true), Token);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t1")], Flush: true), Token);

        (await store.ReadThreadCopyAsync("t1", Token)).ShouldBeNull();
        _fixture.Count("thread_definition", "thread_id = 't1'").ShouldBe(0);
        _fixture.Count("thread_definition_file", "thread_id = 't1'").ShouldBe(0);
        _fixture.Count("definition_content").ShouldBe(2);
        (await store.ReadThreadCopyAsync("t2", Token))!.Skills.Single().Files.Single().Bytes.ShouldBe(shared.Bytes);

        await store.WriteAsync(new WriteCommand([new DeleteThread("t2")], Flush: true), Token);

        _fixture.Count("definition_content").ShouldBe(0);
    }

    private static ThreadCopyRecord Copy(string thread, string agentText, params SkillCopyRecord[] skills) =>
        new(thread, "developer", "project", File("developer.md", agentText), skills);

    private static SkillCopyRecord Skill(string name, params DefinitionFileCopy[] files) => new(name, "home", Hash(name), files);

    private static DefinitionFileCopy File(string path, string text) => new(path, Hash(text), Encoding.UTF8.GetBytes(text));

    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
