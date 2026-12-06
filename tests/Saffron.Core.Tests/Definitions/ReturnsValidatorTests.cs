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
}
