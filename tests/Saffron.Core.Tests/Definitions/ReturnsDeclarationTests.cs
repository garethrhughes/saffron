using System.Text.Json;
using Saffron.Core.Definitions;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0007, section 1.2: each type of returned field, its JSON Schema, and the declarations refused.</summary>
public sealed class ReturnsDeclarationTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private static ReturnsDeclaration Returns(string block) =>
        AgentParser.Parse(Yaml, "a.md", "---\nname: a\ndescription: d\nreturns:\n" + block + "---\nBody").Returns;

    [Fact]
    public void Every_type_becomes_its_schema_with_every_field_required()
    {
        ReturnsDeclaration returns = Returns("""
              summary: { type: text, shows: One line }
              count: { type: number }
              ok: { type: boolean }
              tests: { type: one_of, values: [passed, failed] }
              plan: { type: path }
              files: { type: paths }
              notes: { type: list }
              findings:
                type: objects
                fields:
                  file: { type: path }
                  severity: { type: one_of, values: [high, low] }

            """);

        using JsonDocument schema = JsonDocument.Parse(returns.ToJsonSchema());
        JsonElement root = schema.RootElement;
        root.GetProperty("type").GetString().ShouldBe("object");
        root.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        root.GetProperty("required").EnumerateArray().Select(name => name.GetString()).ShouldBe(
            ["summary", "count", "ok", "tests", "plan", "files", "notes", "findings"]);
        JsonElement properties = root.GetProperty("properties");
        properties.GetProperty("summary").GetProperty("type").GetString().ShouldBe("string");
        properties.GetProperty("summary").GetProperty("description").GetString().ShouldBe("One line");
        properties.GetProperty("count").GetProperty("type").GetString().ShouldBe("number");
        properties.GetProperty("ok").GetProperty("type").GetString().ShouldBe("boolean");
        properties.GetProperty("tests").GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ShouldBe(["passed", "failed"]);
        properties.GetProperty("plan").GetProperty("type").GetString().ShouldBe("string");
        properties.GetProperty("files").GetProperty("items").GetProperty("type").GetString().ShouldBe("string");
        properties.GetProperty("plan").GetProperty("description").GetString().ShouldBe("A path relative to the working folder, never absolute.");
        properties.GetProperty("files").GetProperty("description").GetString().ShouldBe("Paths relative to the working folder, never absolute.");
        properties.GetProperty("notes").GetProperty("type").GetString().ShouldBe("array");
        JsonElement item = properties.GetProperty("findings").GetProperty("items");
        item.GetProperty("required").GetArrayLength().ShouldBe(2);
        item.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public void A_declaration_whose_schema_is_over_the_cap_is_refused_with_its_line()
    {
        // Infosec review of 3b, M-1: the schema is one command-line argument.
        string values = "[" + string.Join(", ", Enumerable.Range(0, 32).Select(index => $"value_{index:D2}_{new string('x', 40)}")) + "]";
        string fields = string.Concat(Enumerable.Range(0, 32).Select(index => $"          f{index}: {{ type: one_of, values: {values} }}\n"));
        string block = string.Concat(Enumerable.Range(0, 3).Select(index => $"  list{index}:\n    type: objects\n    fields:\n{fields.Replace("          ", "      ", StringComparison.Ordinal)}"));

        DefinitionFormatException refused = Should.Throw<DefinitionFormatException>(() => Returns(block));

        refused.Message.ShouldContain("returns is larger than 64 KiB as a JSON Schema.");
    }

    [Fact]
    public void Every_schema_offers_blocked_as_optional_text()
    {
        // Feature 0028, AC-5: blocked is reserved for every agent, never declared and never required.
        using JsonDocument schema = JsonDocument.Parse(ReturnsDeclaration.Default.ToJsonSchema());

        JsonElement blocked = schema.RootElement.GetProperty("properties").GetProperty("blocked");
        // Round 2: no maxLength is sent to the CLI; the engine cuts a longer one to BlockedField.MostCharacters.
        (blocked.GetProperty("type").GetString(), blocked.TryGetProperty("maxLength", out _)).ShouldBe(("string", false));
        schema.RootElement.GetProperty("required").EnumerateArray().Select(name => name.GetString()).ShouldNotContain("blocked");
    }

    [Fact]
    public void The_schema_reserves_blocked_for_when_another_round_would_repeat_the_same_result()
    {
        // ADR 0069, amendment 2: findings left undone or needing a decision go in the summary, not in blocked.
        using JsonDocument schema = JsonDocument.Parse(ReturnsDeclaration.Default.ToJsonSchema());

        string description = schema.RootElement.GetProperty("properties").GetProperty("blocked").GetProperty("description").GetString()!;
        (description.Contains("another round would repeat the same result", StringComparison.Ordinal),
            description.Contains("in your summary", StringComparison.Ordinal)).ShouldBe((true, true));
    }

    [Fact]
    public void A_declared_field_named_blocked_is_refused()
    {
        Should.Throw<DefinitionFormatException>(() => Returns("  blocked: { type: text }\n")).Message.ShouldContain("blocked is reserved");
    }

    [Fact]
    public void The_default_is_a_required_summary()
    {
        using JsonDocument schema = JsonDocument.Parse(ReturnsDeclaration.Default.ToJsonSchema());

        schema.RootElement.GetProperty("required").EnumerateArray().Single().GetString().ShouldBe("summary");
    }

    [Theory]
    [InlineData("  x: { type: colour }\n", "unknown type colour")]
    [InlineData("  x: { shows: s }\n", "has no type")]
    [InlineData("  x: text\n", "not a set of keys")]
    [InlineData("  Bad: { type: text }\n", "not lower-case letters")]
    [InlineData("  x: { type: one_of }\n", "one_of with no values")]
    [InlineData("  x: { type: one_of, values: [a, a] }\n", "value a twice")]
    [InlineData("  x: { type: text, values: [a] }\n", "has values but is not one_of")]
    [InlineData("  x: { type: objects }\n", "objects with no fields")]
    [InlineData("  x: { type: text, fields: { y: { type: text } } }\n", "has fields but is not objects")]
    [InlineData("  x: { type: objects, fields: { y: { type: objects, fields: { z: { type: text } } } } }\n", "one level only")]
    [InlineData("  x: { type: text, colour: red }\n", "unknown key colour")]
    [InlineData("  x: { type: one_of, values: [approved, \"appro\u202Eved\"] }\n", "has a character that draws as nothing")]
    [InlineData("  x: { type: one_of, values: [\"pass\u200B\"] }\n", "has a character that draws as nothing")]
    public void A_bad_declaration_is_refused_on_its_line(string block, string reason)
    {
        DefinitionFormatException problem = Should.Throw<DefinitionFormatException>(() => Returns(block));

        problem.Message.ShouldContain(reason);
        problem.Line.ShouldBe(5);
    }
}
