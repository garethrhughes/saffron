using Saffron.Contracts.Threads;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

public sealed class EventProjectionTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_returned_list_is_drawn_up_to_fifty_items_then_counted()
    {
        // Feature 0008; infosec review of 3b, L-3.
        string items = string.Join(',', Enumerable.Range(0, 60).Select(index => $"\"f{index}.cs\""));
        string payload = $$$"""{"outcome":"completed","output":{"files":[{{{items}}}],"tests":"passed"},"types":{"files":"paths","tests":"one_of"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields[0].Kind.ShouldBe(ReturnedValueKind.Paths);
        returned.Fields[0].Lines.Count.ShouldBe(EventProjection.MaxShownLines + 1);
        returned.Fields[0].Lines[^1].ShouldBe("And 10 more.");
        returned.Fields[1].ShouldBe(new ReturnedField("tests", ReturnedValueKind.Status, ["passed"]), new ReturnedFieldComparer());
        EventProjection.ToItem(Event(EventKinds.StepFinished, """{"outcome":"completed"}""")).ShouldBeNull();
    }

    [Fact]
    public void Only_the_paths_of_a_long_list_are_marked_as_paths_not_its_count_line()
    {
        // Infosec over 4c streams A and D, L-2: "And 10 more." is drawn, never opened as a path.
        string items = string.Join(',', Enumerable.Range(0, 60).Select(index => $"\"f{index}.cs\""));
        string payload = $$$"""{"outcome":"completed","output":{"files":[{{{items}}}]},"types":{"files":"paths"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields[0].PathLines.ShouldBe(EventProjection.MaxShownLines);
    }

    [Fact]
    public void A_single_path_is_one_path_line_and_other_kinds_have_none()
    {
        string payload = """{"outcome":"completed","output":{"plan":"docs/plan.md","summary":"docs/x.md"},"types":{"plan":"path"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields.Select(field => field.PathLines).ShouldBe([1, 0]);
    }

    [Fact]
    public void A_line_break_or_a_hidden_character_in_a_path_is_drawn_as_the_replacement_character()
    {
        // L-1: a path keeps no line break or tab of its own.
        string payload = """{"outcome":"completed","output":{"files":["docs/a\nb.md","docs/\u202Ec.md","d\te.md"]},"types":{"files":"paths"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields[0].Lines.ShouldBe(["docs/a\uFFFDb.md", "docs/\uFFFDc.md", "d\uFFFDe.md"]);
    }

    /// <summary>The rows of the thread and of a step in Stages are both made here (infosec over feature 0047's tool rows, L-1).</summary>
    [Theory]
    [InlineData("Grep", "reads")]
    [InlineData("Glob", "reads")]
    [InlineData("Read", "reads")]
    [InlineData("Bash", "runs")]
    [InlineData("Task", "other")]
    public void What_any_call_was_for_is_one_line_with_hidden_characters_as_codes(string tool, string effect)
    {
        string payload = $$"""{"call_id":"c1","tool":"{{tool}}","effect":"{{effect}}","target":"a\nb\r\u202Ec\u200D d","verdict":"allowed","input_chars":2,"input":"{}","truncated":false}""";

        ToolCallItem call = EventProjection.ToItem(Event(EventKinds.ToolCall, payload)).ShouldBeOfType<ToolCallItem>();

        call.Target.ShouldBe("a\\u{A}b\\u{000D}\\u{202E}c\\u{200D} d");
    }

    /// <summary>Infosec over e79b6919, L-3.</summary>
    [Theory]
    [InlineData(EventKinds.ToolCall, """{"call_id":"c1","tool":"$","effect":"other","target":"x","verdict":"not_granted","input_chars":2,"input":"{}","truncated":false}""")]
    [InlineData(EventKinds.Request, """{"call_id":"c1","tool":"$","reason":"approval","rule":"ask","offer":"none"}""")]
    public void The_event_log_shows_a_tools_name_short_on_one_line(string kind, string payload)
    {
        string Logged(string tool) => EventProjection.ToRow(Event(kind, payload.Replace("$", tool, StringComparison.Ordinal))).Fields.Single(field => field.Name == "tool").Value;

        Logged("a\\n\\u202E" + new string('x', 300)).ShouldBe(@"a\u{A}\u{202E}" + new string('x', 49) + "…");
        Logged("mcp__saffron__notes__find").ShouldBe("mcp__saffron__notes__find");
    }

    [Theory]
    [InlineData("approved", ReturnedMeaning.Ok)]
    [InlineData("done", ReturnedMeaning.Ok)]
    [InlineData("passed", ReturnedMeaning.Ok)]
    [InlineData("changes_requested", ReturnedMeaning.Danger)]
    [InlineData("failed", ReturnedMeaning.Danger)]
    [InlineData("needs_info", ReturnedMeaning.NeedsYou)]
    [InlineData("shipped", ReturnedMeaning.Plain)]
    public void A_one_of_value_is_coloured_by_what_Saffron_knows_it_means(string value, ReturnedMeaning meaning)
    {
        // DQ-86: approved, done, passed ok; changes_requested, failed danger; a value that asks for the user warn.
        string payload = $$$"""{"outcome":"completed","output":{"status":"{{{value}}}"},"types":{"status":"one_of"}}""";

        EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0].Meaning.ShouldBe(meaning);
    }

    [Fact]
    public void A_returned_names_and_values_hidden_characters_are_drawn_as_replacement_characters()
    {
        // Infosec L-4: U+202E or a zero-width space in what an agent returned cannot reorder or hide text in the block.
        string payload = """
            {"outcome":"completed","output":{"sum\u200Bmary":"evil\u202Etxt.exe","files":["a\u2066.cs"],"findings":[{"fi\u200Ble":"x\u200By"}]},
             "types":{"sum\u200Bmary":"text","files":"paths","findings":"objects"}}
            """;

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields.Select(field => field.Name).ShouldBe(["sum\uFFFDmary", "files", "findings"]);
        returned.Fields[0].Lines.ShouldBe(["evil\uFFFDtxt.exe"]);
        returned.Fields[1].Lines.ShouldBe(["a\uFFFD.cs"]);
        returned.Fields[2].Lines.ShouldBe(["fi\uFFFDle: x\uFFFDy"]);
        returned.Fields[2].Objects.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe([new ReturnedPair("fi\uFFFDle", "x\uFFFDy", Literal: false)]);
    }

    [Fact]
    public void A_one_of_value_is_matched_as_returned_and_drawn_cleaned()
    {
        // Infosec L-4: "pass\u200Bed" is not "passed", so it is not coloured as a pass, and is drawn with its hidden character shown.
        string payload = """{"outcome":"completed","output":{"status":"pass\u200Bed"},"types":{"status":"one_of"}}""";

        ReturnedField field = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0];

        (field.Meaning, field.Lines.Single()).ShouldBe((ReturnedMeaning.Plain, "pass\uFFFDed"));
    }

    [Fact]
    public void A_returned_text_is_drawn_as_its_lines_keeping_its_tabs()
    {
        // Feature 0022, AC-8: a run step's output reads as the command printed it, a line per line.
        string payload = """{"outcome":"completed","output":{"summary":"one\r\n\ttwo\n"},"types":{"summary":"text"}}""";

        EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0].Lines.ShouldBe(["one", "\ttwo"]);
    }

    [Fact]
    public void A_returned_text_of_many_lines_is_drawn_whole_up_to_400_lines_then_cut_at_its_end()
    {
        // Review of c90393f, M2: an agent's prose keeps its start.
        string text = string.Join("\\n", Enumerable.Range(1, EventProjection.MaxTextLines + 5));
        string payload = "{\"outcome\":\"completed\",\"output\":{\"output\":\"" + text + "\"},\"types\":{\"output\":\"text\"}}";

        ReturnedField field = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0];

        field.Note.ShouldBeNull();
        field.Lines.ShouldBe([.. Enumerable.Range(1, EventProjection.MaxTextLines).Select(Number), "And 5 more lines."]);
    }

    [Fact]
    public void A_run_steps_long_output_keeps_its_last_lines_after_a_note_that_counts_the_rest()
    {
        // Review of c90393f, M2: a command's end says how it went.
        string text = string.Join("\\n", Enumerable.Range(1, EventProjection.MaxShownLines + 5));
        string payload = "{\"outcome\":\"completed\",\"output\":{\"exit_code\":1,\"summary\":\"Exited 1.\",\"output\":\"" + text + "\"},"
            + "\"types\":{\"exit_code\":\"number\",\"summary\":\"text\",\"output\":\"text\"}}";

        ReturnedField field = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[2];

        field.Note.ShouldBe("And 5 earlier lines.");
        field.Lines.ShouldBe([.. Enumerable.Range(6, EventProjection.MaxShownLines).Select(Number)]);
    }

    [Fact]
    public void A_run_steps_output_is_cleaned_before_it_is_drawn_as_lines()
    {
        // Review of c90393f, m5: as a command row's output is.
        string payload = "{\"outcome\":\"completed\",\"output\":{\"exit_code\":1,\"summary\":\"Exited 1.\",\"output\":\"\\u001b[31mred\\u001b[0m\\nnext\\rdone\\n\"},"
            + "\"types\":{\"exit_code\":\"number\",\"summary\":\"text\",\"output\":\"text\"}}";

        ReturnedItem item = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        item.Fields[2].Lines.ShouldBe(["red", "done"]);
        item.JsonLines.ShouldContain("\n    red\n    done\n");
    }

    /// <summary>Feature 0048, AC-14: only a command's output has codes of Saffron's in it; elsewhere one is the agent's own text.</summary>
    [Fact]
    public void Only_a_run_steps_output_may_hold_codes()
    {
        string run = "{\"outcome\":\"completed\",\"output\":{\"exit_code\":1,\"summary\":\"Exited 1.\",\"output\":\"a\\u202Eb\\nc\"},"
            + "\"types\":{\"exit_code\":\"number\",\"summary\":\"text\",\"output\":\"text\"}}";
        string agent = "{\"outcome\":\"completed\",\"output\":{\"output\":\"a\\u202Eb\\nc\",\"missing\":null,\"more\":[1]},\"types\":{\"output\":\"text\",\"missing\":\"text\"}}";

        ReturnedItem ran = EventProjection.ToItem(Event(EventKinds.StepFinished, run)).ShouldBeOfType<ReturnedItem>();
        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, agent)).ShouldBeOfType<ReturnedItem>();

        ran.Fields[2].Lines.ShouldBe([@"a\u{202E}b", "c"]);
        ran.JsonLines.ShouldContain(@"a\u{202E}b");
        ran.Fields.Select(field => field.MayHoldCodes).ShouldBe([false, false, true]);
        ran.MayHoldCodes.ShouldBeTrue();
        returned.Fields[0].Lines.ShouldBe(["a\uFFFDb", "c"]);
        returned.Fields.ShouldAllBe(field => !field.MayHoldCodes);
        returned.MayHoldCodes.ShouldBeFalse();
        EventProjection.ShownField("a", "text", null).MayHoldCodes.ShouldBeFalse();
    }

    [Fact]
    public void A_run_steps_output_that_ends_inside_a_sequence_ends_with_the_marker()
    {
        // Re-check of 476eff0, infosec N-1: a run step's output is finished.
        string payload = "{\"outcome\":\"completed\",\"output\":{\"exit_code\":0,\"summary\":\"Exited 0.\",\"output\":\"ok\\n\\u001b[31\"},"
            + "\"types\":{\"exit_code\":\"number\",\"summary\":\"text\",\"output\":\"text\"}}";

        ReturnedItem item = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        item.Fields[2].Lines.ShouldBe(["ok", Saffron.Core.Commands.OutputText.UnfinishedMarker]);
        item.JsonLines.ShouldContain("\n    " + Saffron.Core.Commands.OutputText.UnfinishedMarker + "\n", Case.Sensitive, "drawn once, not escaped again");
    }

    private static string Number(int number) => number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A_text_field_has_no_meaning_even_when_its_words_are_known()
    {
        string payload = """{"outcome":"completed","output":{"summary":"passed"},"types":{"summary":"text"}}""";

        EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0].Meaning.ShouldBe(ReturnedMeaning.Plain);
    }

    [Fact]
    public void A_declared_field_the_reply_left_out_is_listed_as_not_returned_in_declaration_order()
    {
        // DQ-86: "Not returned" for an absent field, in its declared place.
        string payload = """{"outcome":"completed","output":{"summary":"Done","files":[]},"types":{"summary":"text","notes":"text","files":"paths"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Fields.Select(field => (field.Name, field.IsReturned)).ShouldBe([("summary", true), ("notes", false), ("files", true)]);
    }

    [Fact]
    public void An_empty_list_is_returned_with_no_lines()
    {
        string payload = """{"outcome":"completed","output":{"follow_ups":[]},"types":{"follow_ups":"list"}}""";

        ReturnedField field = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields[0];

        field.IsReturned.ShouldBeTrue();
        field.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void An_objects_line_keeps_each_pair_and_marks_a_nested_path_as_literal()
    {
        // ThreadReturned: "severity: high · file: src/core/session.ts", the file in Geist Mono.
        string payload = """{"outcome":"completed","output":{"findings":[{"severity":"high","file":"src/a.ts"}]},"types":{"findings":"objects","findings.severity":"text","findings.file":"path"}}""";

        ReturnedField field = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Fields.ShouldHaveSingleItem();

        field.Objects.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBe([new ReturnedPair("severity", "high", Literal: false), new ReturnedPair("file", "src/a.ts", Literal: true)]);
        field.Lines.ShouldBe(["severity: high · file: src/a.ts"]);
    }

    [Fact]
    public void The_returned_item_carries_the_reply_as_indented_json()
    {
        // DQ-86: { } JSON swaps the rows for the raw JSON, read-only.
        string payload = """{"outcome":"completed","output":{"summary":"Done","score":3},"types":{"summary":"text","score":"number"}}""";

        ReturnedItem returned = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        returned.Json.ShouldBe("{\n  \"summary\": \"Done\",\n  \"score\": 3\n}");
    }

    [Fact]
    public void A_long_reply_s_json_is_cut_and_says_how_many_lines_are_left()
    {
        string items = string.Join(',', Enumerable.Range(0, EventProjection.MaxJsonLines + 10).Select(index => $"\"f{index}\""));
        string payload = $$$"""{"outcome":"completed","output":{"files":[{{{items}}}]},"types":{"files":"paths"}}""";

        string[] lines = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json.Split('\n');

        lines.Length.ShouldBe(EventProjection.MaxJsonLines + 1);
        lines[^1].ShouldBe("And 14 more lines.");
    }

    /// <summary>
    /// Infosec review of the third round, I-2, and slice 3's code review (2026-12-07 design answers, M-1): the { } JSON
    /// view never draws a character that turns text around or draws as nothing. Each is drawn as U+FFFD, as the rows draw
    /// it (infosec L-4); the line breaks the indenting writes are kept.
    /// </summary>
    [Fact]
    public void The_json_view_draws_hidden_characters_as_replacement_characters()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"summary\":\"a\\u202Eb\\u200Bc\\u3164d\"},\"types\":{\"summary\":\"text\"}}";

        string json = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json;

        json.ShouldBe("{\n  \"summary\": \"a�b�c�d\"\n}");
    }

    /// <summary>
    /// Slice 3's code review (2026-12-07 design answers, M-1): an apostrophe, a less-than sign, an ampersand and an accented
    /// letter are drawn as themselves in the { } JSON view, not as <c>'</c>, <c><</c>, <c>&</c>, <c>é</c>.
    /// </summary>
    [Fact]
    public void The_json_view_draws_quotes_signs_and_accents_as_themselves()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"summary\":\"it's <b> & caf\\u00E9\"},\"types\":{\"summary\":\"text\"}}";

        string json = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json;

        json.ShouldBe("{\n  \"summary\": \"it's <b> & café\"\n}");
    }

    /// <summary>M-1: a line break or tab inside a returned string stays the escape the JSON spells it with.</summary>
    [Fact]
    public void The_json_view_keeps_a_strings_line_breaks_and_tabs_as_escapes()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"summary\":\"a\\nb\\tc\"},\"types\":{\"summary\":\"text\"}}";

        string json = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json;

        json.ShouldBe("{\n  \"summary\": \"a\\nb\\tc\"\n}");
    }

    /// <summary>
    /// Review 0001 fixes, infosec L-3: the line and paragraph separators and the next-line control in a returned string
    /// stay on the string's line, as the escapes the JSON writer spells them with; they never start a line of their own
    /// in the { } JSON view (which turns every line ending left after writing into a line).
    /// </summary>
    [Fact]
    public void The_json_view_keeps_a_value_with_unicode_line_separators_on_one_line()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"summary\":\"a\u2028b\u2029c\u0085d\"},\"types\":{\"summary\":\"text\"}}";

        string json = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json;

        json.ShouldBe("{\n  \"summary\": \"a\\u2028b\\u2029c\\u0085d\"\n}");
    }

    /// <summary>I-2: a reply of few lines but many characters is cut too, and says how many characters are left.</summary>
    [Fact]
    public void A_reply_with_more_characters_than_the_json_view_draws_is_cut_and_says_how_many_are_left()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"summary\":\"" + new string('x', 100_000) + "\"},\"types\":{\"summary\":\"text\"}}";
        string full = "{\n  \"summary\": \"" + new string('x', 100_000) + "\"\n}";

        string json = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>().Json;

        json.ShouldBe(full[..EventProjection.MaxJsonCharacters] + $"\nAnd {full.Length - EventProjection.MaxJsonCharacters} more characters.");
    }

    [Fact]
    public void Asked_again_carries_the_time_it_was_asked()
    {
        string payload = """{"role":"user","text":"Return it again","origin":"asked_again"}""";

        EventProjection.ToItem(Event(EventKinds.Message, payload)).ShouldBe(new AskedAgainItem(7, At));
    }

    [Fact]
    public void A_turn_end_snapshot_that_failed_is_a_not_recorded_row_with_its_time()
    {
        // DQ-75: a divider at the end of the turn whose changes weren't recorded.
        string failed = """{"kind":"after_turn","outcome":"failed","code":"git_failed"}""";

        EventProjection.ToItem(Event(EventKinds.Snapshot, failed)).ShouldBe(new ChangesNotRecordedItem(7, At));
    }

    [Theory]
    [InlineData("""{"kind":"after_turn","outcome":"written","n":2,"commit":"abc"}""")]
    [InlineData("""{"kind":"before_turn","outcome":"failed","code":"git_failed"}""")]
    [InlineData("""{"kind":"baseline","outcome":"failed","code":"git_failed"}""")]
    public void Any_other_snapshot_draws_no_row(string payload)
    {
        EventProjection.ToItem(Event(EventKinds.Snapshot, payload)).ShouldBeNull();
    }

    private sealed class ReturnedFieldComparer : IEqualityComparer<ReturnedField>
    {
        public bool Equals(ReturnedField? x, ReturnedField? y) => x is not null && y is not null && x.Name == y.Name && x.Kind == y.Kind && x.Lines.SequenceEqual(y.Lines);

        public int GetHashCode(ReturnedField obj) => obj.Name.GetHashCode(StringComparison.Ordinal);
    }

    [Fact]
    public void A_user_message_is_shown_as_typed()
    {
        EventProjection.ToItem(Event(EventKinds.Message, """{"role":"user","text":"**not** parsed"}""")).ShouldBe(new UserMessageItem(7, "**not** parsed"));
    }

    /// <summary>Feature 0041, AC-8: what is stored is the source, so a message from before is drawn the new way.</summary>
    [Fact]
    public void An_agent_message_stored_before_tables_and_links_were_drawn_has_them()
    {
        AgentMessageItem item = EventProjection.ToItem(Event(EventKinds.Message, """{"role":"agent","text":"See [it](https://example.test).\n\n| a |\n|---|\n| 1 |"}""")).ShouldBeOfType<AgentMessageItem>();

        item.Blocks.Select(block => block.Kind).ShouldBe([TextBlockKind.Paragraph, TextBlockKind.Table]);
        item.Blocks[0].Spans[1].Link.ShouldBe(new TextLink("https://example.test", "example.test") { IsEncrypted = true });
        item.Blocks[1].Table.ShouldNotBeNull().Rows.Count.ShouldBe(1);
    }

    [Fact]
    public void An_agent_message_is_shown_as_closed_blocks()
    {
        AgentMessageItem item = EventProjection.ToItem(Event(EventKinds.Message, """{"role":"agent","text":"# Title\nBody","interrupted":true}""")).ShouldBeOfType<AgentMessageItem>();

        item.Blocks.Select(block => block.Kind).ShouldBe([TextBlockKind.Heading, TextBlockKind.Paragraph]);
        item.Blocks.ShouldAllBe(block => block.IsClosed);
        item.IsStreaming.ShouldBeFalse();
        item.WasInterrupted.ShouldBeTrue();
    }

    [Fact]
    public void An_error_keeps_its_kind_and_when_to_retry()
    {
        EventProjection.ToItem(Event(EventKinds.Error, """{"kind":"usage_limit","retryable":true,"retry_after":1796002200000,"code":"api_status_429"}"""))
            .ShouldBe(new RunErrorItem(7, RunErrorKind.UsageLimit, Retryable: true, DateTimeOffset.FromUnixTimeSeconds(1796002200)));
    }

    [Fact]
    public void An_error_kind_from_a_newer_build_still_reads_as_an_error()
    {
        EventProjection.ToItem(Event(EventKinds.Error, """{"kind":"not_invented_yet","retryable":false,"code":"x"}"""))
            .ShouldBe(new RunErrorItem(7, RunErrorKind.ProviderError, Retryable: false, RetryAfter: null));
    }

    [Theory]
    [InlineData(EventKinds.StepStarted)]
    [InlineData(EventKinds.StepFinished)]
    [InlineData(EventKinds.Usage)]
    [InlineData(EventKinds.StateChanged)]
    [InlineData("a_kind_from_a_later_slice")]
    public void Other_kinds_draw_nothing_in_the_thread(string kind)
    {
        EventProjection.ToItem(Event(kind, "{}")).ShouldBeNull();
    }

    [Fact]
    public void A_payload_that_cannot_be_read_draws_nothing_and_logs_no_fields()
    {
        EventProjection.ToItem(Event(EventKinds.Message, "not json")).ShouldBeNull();
        EventProjection.ToRow(Event(EventKinds.Message, "not json")).Fields.ShouldBeEmpty();
    }

    [Fact]
    public void The_log_row_of_a_message_has_its_size_and_never_its_text()
    {
        EventLogRow row = EventProjection.ToRow(Event(EventKinds.Message, """{"role":"agent","text":"twelve chars","interrupted":true}"""));

        row.ShouldSatisfyAllConditions(
            () => row.Seq.ShouldBe(7),
            () => row.At.ShouldBe(At),
            () => row.Kind.ShouldBe("message"),
            () => row.StepExecutionId.ShouldBe("step"),
            () => row.Fields.ShouldBe([new EventLogField("role", "agent"), new EventLogField("chars", "12"), new EventLogField("interrupted", "true")]));
    }

    [Fact]
    public void The_log_row_of_a_skip_for_want_of_a_command_names_why()
    {
        // ADR 0064, point 2: the event log says an optional check was skipped for want of its command.
        EventProjection.ToRow(Event(EventKinds.Skipped, """{"step":"check","path":[{"i":0,"round":1},{"i":1}],"reason":"no_command"}""")).Fields
            .Single(field => field.Name == "reason").Value.ShouldBe("no_command");
    }

    [Fact]
    public void The_log_row_of_a_skip_a_condition_made_has_no_reason()
    {
        EventProjection.ToRow(Event(EventKinds.Skipped, """{"step":"check","path":[{"i":0,"round":1},{"i":1}]}""")).Fields
            .Select(field => field.Name).ShouldBe(["step", "path"]);
    }

    [Fact]
    public void The_log_row_of_an_error_has_its_kind_and_code()
    {
        EventProjection.ToRow(Event(EventKinds.Error, """{"kind":"timed_out","retryable":true,"code":"idle_timeout"}""")).Fields
            .ShouldBe([new EventLogField("kind", "timed_out"), new EventLogField("code", "idle_timeout"), new EventLogField("retryable", "true")]);
    }

    [Fact]
    public void Every_error_kind_has_a_name_that_reads_back()
    {
        foreach (RunErrorKind kind in Enum.GetValues<RunErrorKind>())
        {
            RunErrorNames.Parse(RunErrorNames.Of(kind)).ShouldBe(kind);
        }

        RunErrorNames.Of(RunErrorKind.SecretStoreUnavailable).ShouldBe("secret_store_unavailable");
    }

    [Fact]
    public void Every_state_and_reason_has_a_name_that_reads_back()
    {
        foreach (ThreadState state in Enum.GetValues<ThreadState>())
        {
            ThreadStateNames.State(ThreadStateNames.Of(state)).ShouldBe(state);
        }

        foreach (ThreadStateReason reason in Enum.GetValues<ThreadStateReason>())
        {
            ThreadStateNames.Reason(ThreadStateNames.Of(reason)).ShouldBe(reason);
        }

        ThreadStateNames.Of(ThreadState.NeedsYou).ShouldBe("needs_you");
    }

    /// <summary>
    /// Feature 0022, AC-8: where the returned JSON is drawn without a toggle back to the fields (an opened Stages row), a string
    /// with line ends is drawn as its lines under its name, not as one string with <c>\n</c> escapes.
    /// </summary>
    [Fact]
    public void A_string_with_a_quote_in_its_lines_is_escaped_in_the_json_shown_beside_the_fields()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"notes\":\"a\\n  \\\"verdict\\\": \\\"approved\\\"\"},\"types\":{\"notes\":\"text\"}}";

        ReturnedItem item = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        item.JsonLines.ShouldBe("{\n  \"notes\": \"\n    a\n      \\\"verdict\\\": \\\"approved\\\"\n  \"\n}");
    }

    [Fact]
    public void A_run_steps_output_with_line_ends_is_drawn_as_its_lines_in_the_json_shown_beside_the_fields()
    {
        string payload = "{\"outcome\":\"completed\",\"output\":{\"exit_code\":1,\"summary\":\"Exited 1.\",\"output\":\"Build\\n  Failed: 1\\n\",\"list\":[\"x\\ny\"]},"
            + "\"types\":{\"exit_code\":\"number\",\"summary\":\"text\",\"output\":\"text\",\"list\":\"list\"}}";

        ReturnedItem item = EventProjection.ToItem(Event(EventKinds.StepFinished, payload)).ShouldBeOfType<ReturnedItem>();

        // Infosec over c90393f, L-4: the string's lines sit between its quotes, a quote in them escaped, so none can pass for a field.
        item.JsonLines.ShouldBe("{\n  \"exit_code\": 1,\n  \"summary\": \"Exited 1.\",\n  \"output\": \"\n    Build\n      Failed: 1\n  \",\n  \"list\": [\n    \"\n      x\n      y\n    \"\n  ]\n}");
        item.Json.ShouldContain("\"Build\\n  Failed: 1\\n\"");
    }

    private static StoredEvent Event(string kind, string payload) => new("t", 7, "step", kind, At, payload);
}
