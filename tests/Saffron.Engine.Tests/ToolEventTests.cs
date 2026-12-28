using System.Text.Json;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Tool calls as events, blobs and rows (feature 0002, sections 4.2 to 4.5; AC-11 to AC-13, AC-19).</summary>
public sealed class ToolEventTests : IAsyncDisposable
{
    private EngineFixture _fixture = new();

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static ToolCallStarted Write(string id, string target = "hello.txt", string content = "hello") =>
        new(id, "Write", ToolEffect.Writes, target, JsonSerializer.Serialize(new Dictionary<string, string> { ["file_path"] = target, ["content"] = content }), ToolVerdict.Allowed);

    public static ToolCallStarted Read(string id, string target = "hello.txt") =>
        new(id, "Read", ToolEffect.Reads, target, JsonSerializer.Serialize(new Dictionary<string, string> { ["file_path"] = target }), ToolVerdict.Allowed);

    public static ToolResult Done(string id, string text = "ok") => new(id, ToolOutcome.Succeeded, text, OmittedBlocks: 0);

    /// <summary>AC-11: a write and a read back, as rows and as events, and the same after a restart.</summary>
    [Fact]
    public async Task Tool_calls_survive_a_restart()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new MessageStarted()).Emit(new TextDelta("Writing it.")).Emit(new MessageCompleted("Writing it."))
            .Emit(Write("c1")).Emit(Done("c1", "File created"))
            .Emit(Read("c2")).Emit(Done("c2", "hello"))
            .Emit(new MessageStarted()).Emit(new TextDelta("Done.")).Emit(new MessageCompleted("Done."))
            .Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Write hello.txt and read it back");
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Select(call => (call.Tool, call.Status)).ShouldBe([("Write", ToolCallStatus.Succeeded), ("Read", ToolCallStatus.Succeeded)]);
            view.Items.Select(item => item.GetType().Name).ShouldBe(["UserMessageItem", "AgentMessageItem", "ToolCallItem", "ToolCallItem", "AgentMessageItem"]);
        }

        List<string> calls = _fixture.Column("SELECT seq FROM event WHERE kind = 'tool_call' ORDER BY seq");
        _fixture.Column("SELECT ref_seq FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldBe(calls);
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result' ORDER BY seq").ShouldBe(["succeeded", "succeeded"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.effect') || '/' || json_extract(payload_json, '$.verdict') FROM event WHERE kind = 'tool_call' ORDER BY seq").ShouldBe(["writes/allowed", "reads/allowed"]);

        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.ToolCalls.ShouldBe(Expected());

        List<ToolCallItem> Expected() =>
        [
            new(long.Parse(calls[0], System.Globalization.CultureInfo.InvariantCulture), "Write", ToolKind.File, "hello.txt", ToolCallStatus.Succeeded, Tail: null),
            new(long.Parse(calls[1], System.Globalization.CultureInfo.InvariantCulture), "Read", ToolKind.File, "hello.txt", ToolCallStatus.Succeeded, Tail: null),
        ];
    }

    /// <summary>
    /// What a row says of a call is one line with nothing hidden in it, whatever the agent wrote (infosec over feature 0047's tool rows, L-1), while it runs and
    /// after a restart. The event keeps it as it came.
    /// </summary>
    [Fact]
    public async Task What_a_call_was_for_is_shown_on_one_line_with_hidden_characters_as_codes()
    {
        const string Pattern = "first\nsecond\t\u202Efdp.exe";
        const string Path = "notes/\u202Efdp.exe";
        const string Shown = "first\\u{A}second\\u{9}\\u{202E}fdp.exe";
        const string ShownPath = "notes/\\u{202E}fdp.exe";
        await _fixture.StartAsync();
        TurnGate running = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted("c1", "Grep", ToolEffect.Reads, Pattern, JsonSerializer.Serialize(new Dictionary<string, string> { ["pattern"] = Pattern }), ToolVerdict.Allowed))
            .Emit(Read("c2", Path)).Wait(running)
            .Emit(Done("c1")).Emit(Done("c2")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Look for it");
        await running.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            view.ToolCalls.Select(call => call.Target).ShouldBe([Shown, ShownPath]);
            running.Release();
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Select(call => (call.Target, call.Status)).ShouldBe([(Shown, ToolCallStatus.Succeeded), (ShownPath, ToolCallStatus.Succeeded)]);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.target') FROM event WHERE kind = 'tool_call' ORDER BY seq").ShouldBe([Pattern, Path]);
        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.ToolCalls.Select(call => call.Target).ShouldBe([Shown, ShownPath]);
    }

    /// <summary>Feature 0047, DQ-276: what Saffron added to a search is said in words, live and read back; a filter that only reads the same is shown as it is.</summary>
    [Fact]
    public async Task A_search_saffron_kept_out_of_git_folders_says_so_and_no_other_does()
    {
        await _fixture.StartAsync();
        static ToolCallStarted Search(string id, SearchFilter filter) => new(id, "Grep", ToolEffect.Reads, "alpha in * !.git", "{}", ToolVerdict.Allowed) { Filter = filter };
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Search("c1", new SearchFilter(5, 6))).Emit(Search("c2", new SearchFilter(5, 0))).Emit(Search("c3", new SearchFilter(99, 6)))
            .Emit(Done("c1")).Emit(Done("c2")).Emit(Done("c3")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Look for it");
        SearchShown?[] expected = [new SearchShown("alpha", " in *", LeavesGitOut: true), new SearchShown("alpha", " in * !.git", LeavesGitOut: false), null];
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Select(call => call.Search).ShouldBe(expected);
        }

        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.ToolCalls.Select(call => call.Search).ShouldBe(expected);
        after.ToolCalls.ShouldAllBe(call => call.Target == "alpha in * !.git");
    }

    /// <summary>
    /// The name of a tool there is none of is the agent's to write: its row and the event log show it on one line, nothing hidden, at most 64 characters (infosec over
    /// e79b6919, L-3). The event keeps it whole, and what is decided by a name still reads that one. A granted tool's is as it was.
    /// </summary>
    [Fact]
    public async Task A_tool_name_the_agent_made_up_is_shown_short_on_one_line()
    {
        string made = "Read\n\u202E" + new string('x', 300);
        string shown = @"Read\u{A}\u{202E}" + new string('x', 46) + "…";
        await _fixture.StartAsync();
        TurnGate running = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted("c1", made, ToolEffect.Other, "notes.md", "{}", ToolVerdict.NotGranted)).Emit(Read("c2")).Wait(running)
            .Emit(new ToolResult("c1", ToolOutcome.Denied, "There is no such tool.", 0)).Emit(Done("c2")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Look for it");
        await running.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForAsync(seen => seen.Header is not null);
            view.ToolCalls.Select(call => call.Tool).ShouldBe([shown, "Read"]);
            shown.Length.ShouldBe(64);
            running.Release();
            await view.WaitForStateAsync(ThreadState.Done);
            view.ToolCalls.Select(call => (call.Tool, call.Kind, call.Status)).ShouldBe([(shown, ToolKind.Other, ToolCallStatus.Denied), ("Read", ToolKind.File, ToolCallStatus.Succeeded)]);
        }

        _fixture.Column("SELECT json_extract(payload_json, '$.tool') FROM event WHERE kind = 'tool_call' ORDER BY seq").ShouldBe([made, "Read"]);
        await _fixture.RestartAsync();
        await using ThreadView after = _fixture.Observe(thread);
        await after.WaitForAsync(seen => seen.Header is not null);
        after.ToolCalls.Select(call => call.Tool).ShouldBe([shown, "Read"]);
    }

    /// <summary>AC-11, the page boundary: a call on one page, its result's seq past that page's last item.</summary>
    [Fact]
    public async Task A_result_on_the_next_page_still_sets_its_calls_status()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(Write("c1")).Emit(Done("c1"))
            .Emit(new MessageStarted()).Emit(new TextDelta("After.")).Emit(new MessageCompleted("After."))
            .Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.RunThreadAsync("Write it");
        long call = long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'tool_call'").Single(), System.Globalization.CultureInfo.InvariantCulture);
        long result = long.Parse(_fixture.Column("SELECT seq FROM event WHERE kind = 'tool_result'").Single(), System.Globalization.CultureInfo.InvariantCulture);
        long after = long.Parse(_fixture.Column("SELECT max(seq) FROM event WHERE kind = 'message'").Single(), System.Globalization.CultureInfo.InvariantCulture);
        result.ShouldBeGreaterThan(call);
        after.ShouldBeGreaterThan(result);

        // A page that ends at the call: the result is past it.
        ThreadPage page = await _fixture.Engine.Threads.ReadOlderAsync(thread, beforeSeq: call + 1, count: 1, Token);

        page.Items.ShouldHaveSingleItem().ShouldBeOfType<ToolCallItem>().Status.ShouldBe(ToolCallStatus.Succeeded);
    }

    [Fact]
    public async Task A_view_of_only_the_newest_call_shows_its_status()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Write("c1")).Emit(Done("c1")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.RunThreadAsync("Write it");

        await using ThreadView view = _fixture.Observe(thread, newestItems: 1);
        await view.WaitForAsync(seen => seen.Header is not null);

        view.Items.ShouldHaveSingleItem().ShouldBeOfType<ToolCallItem>().Status.ShouldBe(ToolCallStatus.Succeeded);
        view.HasOlder.ShouldBeTrue();
    }

    /// <summary>Section 4.5: a call that arrives while its message is still streaming sits after the message's text, also in a view opened then.</summary>
    [Fact]
    public async Task A_call_made_while_the_message_streams_is_shown_after_it_to_a_view_opened_meanwhile()
    {
        await _fixture.StartAsync();
        TurnGate inCall = new();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new MessageStarted()).Emit(new TextDelta("Let me write it."))
            .Emit(Write("c1")).Wait(inCall).Emit(Done("c1"))
            .Emit(new MessageCompleted("Let me write it.")).Emit(new TurnCompleted()));
        ThreadId thread = await _fixture.StartThreadAsync("Write it");
        await inCall.Reached.WaitAsync(TimeSpan.FromSeconds(20), Token);

        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Header is not null);
        view.Items.Select(item => item.GetType().Name).ShouldBe(["UserMessageItem", "AgentMessageItem", "ToolCallItem"]);
        view.ToolCalls.Single().Status.ShouldBe(ToolCallStatus.Running);

        inCall.Release();
        await view.WaitForStateAsync(ThreadState.Done);
        view.ToolCalls.Single().Status.ShouldBe(ToolCallStatus.Succeeded);
        view.Items.Select(item => item.GetType().Name).ShouldBe(["UserMessageItem", "AgentMessageItem", "ToolCallItem"]);
    }

    /// <summary>AC-12: over 8 KiB to a blob written before the event is queued; 8 KiB stays inline; over 4 MiB is cut.</summary>
    [Fact]
    public async Task Large_payloads_go_to_blobs()
    {
        List<string> blobMissingAtQueue = [];
        await _fixture.DisposeAsync();
        _fixture = new EngineFixture
        {
            WrapStore = inner => new InterceptingStore(inner)
            {
                BeforeWrite = command =>
                {
                    foreach (AppendEvent append in command.Ops.OfType<AppendEvent>().Where(append => append.Event.BlobRef is not null))
                    {
                        if (!File.Exists(Path.Combine(_fixture.Paths.BlobDirectory(append.Event.ThreadId), append.Event.BlobRef!)))
                        {
                            blobMissingAtQueue.Add(append.Event.Kind);
                        }
                    }
                },
            },
        };
        await _fixture.StartAsync();
        string inline = new('i', BlobStore.InlineLimitBytes - 40);
        string large = new('w', BlobStore.InlineLimitBytes + 1);
        string huge = new('r', BlobStore.CapBytes + 1000);
        ToolCallStarted small = Write("c1", content: inline);
        small.InputJson.Length.ShouldBeLessThanOrEqualTo(BlobStore.InlineLimitBytes);
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(small).Emit(Done("c1"))
            .Emit(Write("c2", content: large)).Emit(Done("c2"))
            .Emit(Read("c3")).Emit(Done("c3", huge))
            .Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.RunThreadAsync("Write and read big files");

        blobMissingAtQueue.ShouldBeEmpty();
        string folder = _fixture.Paths.BlobDirectory(thread.Value);
        List<string> refs = _fixture.Column("SELECT coalesce(blob_ref, '-') FROM event WHERE kind IN ('tool_call', 'tool_result') ORDER BY seq");
        refs[0].ShouldBe("-");
        refs[1].ShouldBe("-");
        _fixture.Column("SELECT json_extract(payload_json, '$.input') IS NOT NULL FROM event WHERE kind = 'tool_call' ORDER BY seq").ShouldBe(["1", "0", "1"]);
        refs[2].ShouldNotBe("-");
        _fixture.Column("SELECT json_extract(payload_json, '$.input_chars') FROM event WHERE kind = 'tool_call' AND blob_ref IS NOT NULL")
            .ShouldBe([Write("c2", content: large).InputJson.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        File.ReadAllText(Path.Combine(folder, refs[2])).ShouldBe(Write("c2", content: large).InputJson);
        refs[3].ShouldBe("-");
        refs[4].ShouldBe("-");
        refs[5].ShouldNotBe("-");
        new FileInfo(Path.Combine(folder, refs[5])).Length.ShouldBe(BlobStore.CapBytes);
        _fixture.Column("SELECT json_extract(payload_json, '$.output_truncated') || '/' || (json_extract(payload_json, '$.output') IS NULL) FROM event WHERE blob_ref = '" + refs[5] + "'").ShouldBe(["1/1"]);
        if (!OperatingSystem.IsWindows())
        {
            File.GetUnixFileMode(folder).ShouldBe(PrivateFiles.DirectoryMode);
            foreach (string file in Directory.GetFiles(folder))
            {
                File.GetUnixFileMode(file).ShouldBe(PrivateFiles.FileMode);
            }
        }
    }

    [Fact]
    public async Task A_blob_that_cannot_be_written_stops_the_run_as_a_storage_failure()
    {
        await _fixture.StartAsync();
        File.WriteAllText(_fixture.Paths.BlobRoot, "a file where the folder goes");
        _fixture.Provider.Enqueue(new FakeTurn().Session().Emit(Write("c1", content: new string('x', BlobStore.InlineLimitBytes + 1))).Emit(Done("c1")).Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.RunThreadAsync("Write a big file", ThreadState.Failed);

        _fixture.Column("SELECT json_extract(payload_json, '$.kind') FROM event WHERE kind = 'error'").ShouldBe(["storage_failed"]);
        _fixture.Column("SELECT count(*) FROM event WHERE kind = 'tool_call'").ShouldBe(["0"]);
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForAsync(seen => seen.Failure is not null);
        view.Failure!.Kind.ShouldBe(RunErrorKind.StorageFailed);
    }

    /// <summary>AC-13: a refused call is a denied row with its reason, stored as denied, and the turn goes on to its end.</summary>
    [Fact]
    public async Task A_denied_call_is_shown_and_the_turn_continues()
    {
        await _fixture.StartAsync();
        ToolCallStarted outside = new("c1", "Edit", ToolEffect.Writes, "/tmp/x", """{"file_path":"/tmp/x","old_string":"a","new_string":"b"}""", ToolVerdict.OutsideFolder);
        const string Refusal = "Tool use refused.\n\n  Path /tmp/x is outside the working directory\nthe block setting blocks writes there\n";
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(outside).Emit(new ToolResult("c1", ToolOutcome.Denied, Refusal, 0))
            .Emit(new MessageStarted()).Emit(new TextDelta("I can't edit that file.")).Emit(new MessageCompleted("I can't edit that file."))
            .Emit(new TurnCompleted()));

        ThreadId thread = await _fixture.StartThreadAsync("Edit /tmp/x");
        await using ThreadView view = _fixture.Observe(thread);
        await view.WaitForStateAsync(ThreadState.Done);

        view.ToolCalls.ShouldHaveSingleItem().ShouldSatisfyAllConditions(
            call => call.Status.ShouldBe(ToolCallStatus.Denied),
            call => call.Tail.ShouldBe("  Path /tmp/x is outside the working directory\nthe block setting blocks writes there"),
            call => call.Kind.ShouldBe(ToolKind.File));
        view.Items[^1].ShouldBeOfType<AgentMessageItem>();
        _fixture.Column("SELECT json_extract(payload_json, '$.outcome') FROM event WHERE kind = 'tool_result'").ShouldBe(["denied"]);
        _fixture.Column("SELECT json_extract(payload_json, '$.verdict') FROM event WHERE kind = 'tool_call'").ShouldBe(["outside_folder"]);
        _fixture.Column("SELECT state FROM thread").ShouldBe(["done"]);
    }

    [Fact]
    public async Task A_tail_is_kept_only_for_failed_and_denied_calls_and_is_at_most_200_characters()
    {
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(Read("c1")).Emit(new ToolResult("c1", ToolOutcome.Succeeded, "line one\nline two", 0))
            .Emit(Read("c2")).Emit(new ToolResult("c2", ToolOutcome.Failed, "first\n" + new string('y', 300), 0))
            .Emit(new TurnCompleted()));

        await _fixture.RunThreadAsync("Read twice");

        List<string> tails = _fixture.Column("SELECT coalesce(json_extract(payload_json, '$.tail'), '-') FROM event WHERE kind = 'tool_result' ORDER BY seq");
        tails[0].ShouldBe("-");
        tails[1].Length.ShouldBe(200);
        tails[1].ShouldStartWith("first\nyyy");
    }

    /// <summary>
    /// Infosec F6: a tool name is runtime data. Only a name Core knows is logged; any other is logged as
    /// <c>other</c> with its length, on the call and on its result.
    /// </summary>
    [Fact]
    public async Task A_tool_name_core_does_not_know_is_logged_as_other_and_its_length()
    {
        const string Unknown = "canary-tool-name-wombat";
        await _fixture.StartAsync();
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted("c1", Unknown, ToolEffect.Other, "x", "{}", ToolVerdict.NotGranted)).Emit(new ToolResult("c1", ToolOutcome.Denied, "no", 0))
            .Emit(new TurnCompleted()));

        await _fixture.RunThreadAsync("Go");
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, "wombat").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Tool\":\"other (23 characters)\",\"Effect\"");
        log.ShouldContain("\"Tool\":\"other (23 characters)\",\"Outcome\"");
    }

    /// <summary>
    /// The second review: Core logs against the provider's own list of the tool names it knows, the list the adapter
    /// logs against, so a denied tool the adapter names (a Bash call that was refused) is named in Core's log too.
    /// </summary>
    [Fact]
    public async Task A_tool_name_the_provider_knows_is_logged_by_name()
    {
        await _fixture.StartAsync();
        _fixture.Provider.KnownToolNames = [.. ScratchpadPolicy.Tools, "Bash"];
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(new ToolCallStarted("c1", "Bash", ToolEffect.Runs, "ls", "{}", ToolVerdict.NotGranted)).Emit(new ToolResult("c1", ToolOutcome.Denied, "no", 0))
            .Emit(new TurnCompleted()));

        await _fixture.RunThreadAsync("Go");
        await _fixture.CloseAsync();

        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Tool\":\"Bash\",\"Effect\"");
        log.ShouldContain("\"Tool\":\"Bash\",\"Outcome\"");
    }

    /// <summary>
    /// AC-19: the real log files, after calls whose content, names and messages carry canaries: none of them is
    /// in any log, while the calls themselves were logged.
    /// </summary>
    [Fact]
    public async Task No_tool_content_reaches_a_log()
    {
        string[] canaries =
        [
            "canary-write-content-a17f", "canary-edit-old-b28e", "canary-edit-new-c39d", "canary-read-output-d40c",
            "canary-grep-pattern-e51b", "canary-file-name-f62a", "canary-denial-message-a73f", "canary-big-content-b84e",
        ];
        await _fixture.StartAsync();
        string fileName = canaries[5] + ".txt";
        _fixture.Provider.Enqueue(new FakeTurn().Session()
            .Emit(Write("c1", fileName, canaries[0])).Emit(Done("c1"))
            .Emit(new ToolCallStarted("c2", "Edit", ToolEffect.Writes, fileName, $$"""{"file_path":"{{fileName}}","old_string":"{{canaries[1]}}","new_string":"{{canaries[2]}}"}""", ToolVerdict.Allowed)).Emit(Done("c2"))
            .Emit(Read("c3", fileName)).Emit(Done("c3", canaries[3]))
            .Emit(new ToolCallStarted("c4", "Grep", ToolEffect.Reads, canaries[4], $$"""{"pattern":"{{canaries[4]}}"}""", ToolVerdict.Allowed)).Emit(new ToolResult("c4", ToolOutcome.Failed, "No match for " + canaries[4], 0))
            .Emit(new ToolCallStarted("c5", "Write", ToolEffect.Writes, "/etc/" + fileName, "{}", ToolVerdict.OutsideFolder)).Emit(new ToolResult("c5", ToolOutcome.Denied, canaries[6], 0))
            .Emit(Write("c6", fileName, canaries[7] + new string('z', BlobStore.InlineLimitBytes))).Emit(Done("c6"))
            .Emit(Read("c7", fileName))
            .Emit(new TurnFailed(RunErrorKind.ProcessExited, Retryable: true, RetryAfter: null, "stream_ended")));

        await _fixture.RunThreadAsync("Work with the file", ThreadState.Failed);
        await _fixture.CloseAsync();

        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1044");
        log.ShouldContain("\"Tool\":\"Grep\",\"Outcome\":\"failed\"");
        log.ShouldContain("\"Tool\":\"Read\",\"Outcome\":\"interrupted\"");
        foreach (string canary in canaries)
        {
            EngineFixture.FilesContaining(_fixture.LogDirectory, canary).ShouldBeEmpty(canary);
        }

        // The blob's name could confirm a guess of its content: it is not logged either.
        foreach (string blob in Directory.GetFiles(_fixture.Paths.BlobRoot, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OfType<string>())
        {
            log.ShouldNotContain(blob);
        }
    }
}
