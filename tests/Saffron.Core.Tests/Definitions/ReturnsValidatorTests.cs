using System.Text.Json;
using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0008, section 2: a reply checked against the declaration; reasons name fields, never values.</summary>
public sealed class ReturnsValidatorTests
{
    private static readonly ReturnsDeclaration Developer = new(
    [
        new ReturnField("summary", ReturnFieldType.Text, null, [], []),
        new ReturnField("tests", ReturnFieldType.OneOf, null, ["passed", "failed", "not_run"], []),
        new ReturnField("files_changed", ReturnFieldType.Paths, null, [], []),
        new ReturnField("touches_security", ReturnFieldType.Boolean, null, [], []),
        new ReturnField("score", ReturnFieldType.Number, null, [], []),
        new ReturnField("plan", ReturnFieldType.Path, null, [], []),
        new ReturnField("notes", ReturnFieldType.List, null, [], []),
        new ReturnField("findings", ReturnFieldType.Objects, null, [], [new ReturnField("file", ReturnFieldType.Path, null, [], []), new ReturnField("severity", ReturnFieldType.OneOf, null, ["low", "high"], [])]),
    ]);

    private const string Valid = """
        {"summary":"Done","tests":"passed","files_changed":["src/a.cs","b.md"],"touches_security":false,"score":3.5,
         "plan":"docs/plan.md","notes":["one"],"findings":[{"file":"src/a.cs","severity":"low"}]}
        """;

    [Fact]
    public void A_reply_that_matches_is_valid_and_kept()
    {
        ReturnsCheck check = ReturnsValidator.Check(Developer, Valid);

        check.IsValid.ShouldBeTrue();
        check.Problems.ShouldBeEmpty();
        check.Output!.Value.GetProperty("tests").GetString().ShouldBe("passed");
    }

    // --- Feature 0028, AC-5: the reserved field blocked

    [Fact]
    public void Blocked_is_never_refused_as_an_extra_field_and_is_kept_after_the_declared_ones()
    {
        ReturnsCheck check = ReturnsValidator.Check(ReturnsDeclaration.Default, """{"blocked":"The failures are outside this task.","summary":"Stuck."}""");

        check.Problems.ShouldBeEmpty();
        check.Output!.Value.GetRawText().ShouldBe("""{"summary":"Stuck.","blocked":"The failures are outside this task."}""");
    }

    [Fact]
    public void Blocked_is_kept_with_its_hidden_characters_as_codes_and_cut_to_its_limit()
    {
        string text = "Out\u202Eside " + new string('x', BlockedField.MostCharacters);
        JsonElement kept = ReturnsValidator.Check(ReturnsDeclaration.Default, $$"""{"summary":"Stuck.","blocked":"{{text}}"}""").Output!.Value;

        string blocked = kept.GetProperty("blocked").GetString()!;
        blocked.ShouldStartWith("Out\\u{202E}side xxx");
        blocked.ShouldEndWith("x\u2026");
        blocked.Length.ShouldBe(BlockedField.MostCharacters);

        // What is kept is read again for the card: a code is not coded twice.
        BlockedField.Of(kept).ShouldBe(blocked);
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("null")]
    public void An_empty_blocked_is_left_out(string value)
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, $$"""{"summary":"Done.","blocked":{{value}}}""").Output!.Value.GetRawText().ShouldBe("""{"summary":"Done."}""");
    }

    [Fact]
    public void A_blocked_that_is_not_text_is_refused()
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, """{"summary":"Done.","blocked":3}""").Problems.ShouldBe(["blocked must be text."]);
    }

    [Fact]
    public void The_default_declaration_wants_a_summary()
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, """{"summary":"Hello"}""").IsValid.ShouldBeTrue();
        ReturnsValidator.Check(ReturnsDeclaration.Default, """{"summary":"  "}""").Problems.ShouldBe(["summary must be text, not empty."]);
    }

    [Theory]
    [InlineData(null, "No JSON was returned.")]
    [InlineData("Done, all good.", "The reply is not valid JSON.")]
    [InlineData("[1,2]", "The reply is not a JSON object.")]
    public void No_object_is_one_reason(string? json, string reason)
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, json).Problems.ShouldBe([reason]);
    }

    [Fact]
    public void Each_wrong_field_is_named_with_what_it_must_be_and_no_value_is_repeated()
    {
        const string json = """
            {"summary":"SECRET-VALUE","tests":"SECRET-TEST","files_changed":["/etc/passwd","../up","ok.cs"],"touches_security":"no",
             "score":"7","plan":"~/x","notes":[""],"findings":[{"file":"a","severity":"SECRET-SEV","extra":1}],"SECRET-KEY":1}
            """;

        ReturnsCheck check = ReturnsValidator.Check(Developer, json);

        check.IsValid.ShouldBeFalse();
        check.Problems.ShouldBe(
        [
            "The reply has a field that is not declared.",
            "tests must be one of: passed, failed, not_run.",
            "files_changed[0] must be a relative path in the working folder.",
            "files_changed[1] must be a relative path in the working folder.",
            "touches_security must be true or false.",
            "score must be a number.",
            "plan must be a relative path in the working folder.",
            "notes[0] must be text, not empty.",
            "findings[0] has a field that is not declared.",
            "findings[0].severity must be one of: low, high.",
        ]);
        string.Join(' ', check.Problems).ShouldNotContain("SECRET");
    }

    [Theory]
    [InlineData("src/\u202Efdp.exe")]
    [InlineData("a\u200Bb.cs")]
    public void A_path_with_a_format_character_is_refused(string path)
    {
        // Infosec review of 3b, L-4: such a path could be shown as another.
        ReturnsDeclaration declaration = new([new ReturnField("plan", ReturnFieldType.Path, null, [], [])]);

        ReturnsValidator.Check(declaration, JsonSerializer.Serialize(new Dictionary<string, string> { ["plan"] = path })).Problems
            .ShouldBe(["plan must be a relative path in the working folder."]);
    }

    [Fact]
    public void The_cap_holds_for_the_kept_form_whose_escapes_can_be_larger()
    {
        // Infosec review of 3b, L-2: 100,000 non-ASCII characters are under 256 KiB as sent and over it escaped.
        string json = "{\"summary\":\"" + new string('é', 100_000) + "\"}";

        ReturnsValidator.Check(ReturnsDeclaration.Default, json).Problems.ShouldBe(["The JSON is larger than 256 KiB."]);
    }

    [Fact]
    public void A_valid_reply_is_kept_in_declaration_order()
    {
        ReturnsCheck check = ReturnsValidator.Check(Developer, Valid.Replace("{\"summary\":\"Done\",", "{", StringComparison.Ordinal).Replace("}]}", "}],\"summary\":\"Done\"}", StringComparison.Ordinal));

        check.Output!.Value.EnumerateObject().First().Name.ShouldBe("summary");
    }

    [Fact]
    public void Missing_fields_are_each_named()
    {
        ReturnsValidator.Check(Developer, """{"summary":"x"}""").Problems.ShouldContain("tests is missing.");
        ReturnsValidator.Check(Developer, """{"summary":"x"}""").Problems.ShouldContain("findings is missing.");
    }

    [Fact]
    public void A_reply_over_the_size_limit_is_refused_without_being_read()
    {
        string json = JsonSerializer.Serialize(new Dictionary<string, string> { ["summary"] = new string('x', ReturnsValidator.MaxBytes) });

        ReturnsValidator.Check(ReturnsDeclaration.Default, json).Problems.ShouldBe(["The JSON is larger than 256 KiB."]);
    }

    [Fact]
    public void Too_many_items_and_too_many_reasons_are_capped()
    {
        string many = "[" + string.Join(',', Enumerable.Repeat("\"a\"", ReturnsValidator.MaxItems + 1)) + "]";
        ReturnsDeclaration list = new([new ReturnField("notes", ReturnFieldType.List, null, [], [])]);
        ReturnsValidator.Check(list, $$"""{"notes":{{many}}}""").Problems.ShouldBe(["notes has more than 1000 items."]);

        string empties = "[" + string.Join(',', Enumerable.Repeat("\"\"", 30)) + "]";
        IReadOnlyList<string> problems = ReturnsValidator.Check(list, $$"""{"notes":{{empties}}}""").Problems;
        problems.Count.ShouldBe(ReturnsValidator.MaxProblems + 1);
        problems[^1].ShouldBe("And 10 more.");
    }
    [Theory]
    [InlineData("""{"summary":"\ud800"}""", "summary is not valid text.")]
    [InlineData("""{"summary":"a\udc00b"}""", "summary is not valid text.")]
    public void Text_with_a_lone_surrogate_is_named_not_thrown(string json, string reason)
    {
        // Review 0001, 3b m1: a lone surrogate escape parses, and reading it as a string throws.
        ReturnsValidator.Check(ReturnsDeclaration.Default, json).Problems.ShouldBe([reason]);
    }

    [Fact]
    public void A_lone_surrogate_in_any_declared_text_is_named_by_field()
    {
        const string json = """
            {"summary":"Done","tests":"\ud800","files_changed":["\ud800"],"touches_security":false,"score":1,
             "plan":"\udfff","notes":["\ud800"],"findings":[{"file":"a.cs","severity":"\ud800"}]}
            """;

        ReturnsValidator.Check(Developer, json).Problems.ShouldBe(
        [
            "tests is not valid text.",
            "files_changed[0] is not valid text.",
            "plan is not valid text.",
            "notes[0] is not valid text.",
            "findings[0].severity is not valid text.",
        ]);
    }

    [Fact]
    public void A_field_name_with_a_lone_surrogate_refuses_the_reply()
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, """{"summary":"x","\ud800":1}""").Problems.ShouldBe(["The reply is not valid text."]);
    }

    [Fact]
    public void A_field_given_twice_is_one_reason_without_its_name()
    {
        ReturnsValidator.Check(ReturnsDeclaration.Default, """{"summary":"a","summary":"b"}""").Problems.ShouldBe(["A field appears twice in the reply."]);
    }

    [Fact]
    public void A_field_given_twice_inside_an_object_names_the_object()
    {
        ReturnsDeclaration findings = new([Developer.Fields[^1]]);

        ReturnsValidator.Check(findings, """{"findings":[{"file":"a","file":"b","severity":"low"}]}""").Problems
            .ShouldBe(["A field appears twice in findings[0]."]);
    }

    [Theory]
    [InlineData("""{"findings":{"file":"a","severity":"low"}}""", "findings must be a list of objects.")]
    [InlineData("""{"findings":"none"}""", "findings must be a list of objects.")]
    [InlineData("""{"findings":["a.cs"]}""", "findings[0] is not an object.")]
    [InlineData("""{"findings":[[1]]}""", "findings[0] is not an object.")]
    public void Objects_that_are_not_a_list_of_objects_are_named(string json, string reason)
    {
        ReturnsValidator.Check(new ReturnsDeclaration([Developer.Fields[^1]]), json).Problems.ShouldBe([reason]);
    }

    [Fact]
    public void Objects_over_the_item_cap_are_one_reason()
    {
        string many = "[" + string.Join(',', Enumerable.Repeat("""{"file":"a","severity":"low"}""", ReturnsValidator.MaxItems + 1)) + "]";

        ReturnsValidator.Check(new ReturnsDeclaration([Developer.Fields[^1]]), $$"""{"findings":{{many}}}""").Problems
            .ShouldBe(["findings has more than 1000 items."]);
    }

    [Theory]
    [InlineData("a\u0000b.cs")]
    [InlineData("a\nb.cs")]
    [InlineData("a\u001bb.cs")]
    [InlineData("C:/Windows/x")]
    [InlineData("c:x")]
    [InlineData("\\\\server\\share")]
    [InlineData("\\x.cs")]
    [InlineData("src\\..\\..\\x")]
    [InlineData("/etc/passwd")]
    [InlineData("~/x")]
    [InlineData("")]
    public void A_path_with_a_control_character_a_drive_or_a_backslash_root_is_refused(string path)
    {
        ReturnsValidator.Check(PlanOnly, Plan(path)).Problems.ShouldBe(["plan must be a relative path in the working folder."]);
    }

    [Theory]
    [InlineData("src/a.cs")]
    [InlineData("src\\a.cs")]
    [InlineData("a..b/c")]
    public void An_ordinary_relative_path_is_kept(string path)
    {
        ReturnsValidator.Check(PlanOnly, Plan(path)).IsValid.ShouldBeTrue();
    }

    private static ReturnsDeclaration PlanOnly => new([new ReturnField("plan", ReturnFieldType.Path, null, [], [])]);

    private static string Plan(string path) => JsonSerializer.Serialize(new Dictionary<string, string> { ["plan"] = path });
}
