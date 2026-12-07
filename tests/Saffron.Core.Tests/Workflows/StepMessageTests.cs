using System.Text.Json;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0013, section 4.3 (AC-6): what a workflow step is sent.</summary>
public sealed class StepMessageTests
{
    private const string Task = "Add a dark theme.";

    private static readonly Dictionary<string, string> Outputs = new(StringComparer.Ordinal)
    {
        ["architect"] = """{"summary":"Use tokens.","files":["a.cs","b.cs"],"risk":{"level":"low","notes":null},"count":3,"ok":true,"gone":null}""",
    };

    [Fact]
    public void A_step_without_with_is_sent_the_task_alone()
    {
        StepMessage.Compose(Task, Step(), Resolve).ShouldBe(Task);
    }

    [Fact]
    public void Each_value_is_under_its_name_after_the_heading_in_file_order()
    {
        AgentBlock step = Step(
            ("brief", Ref("architect", "summary")),
            ("rule", new WithLiteral("Keep it small.")),
            ("task", new WithReference(new Reference(ReferenceKind.Thread, References.Task, []))));

        StepMessage.Compose(Task, step, Resolve).ShouldBe(
            "Add a dark theme.\n\n## What you are given\n\n### brief\nUse tokens.\n\n### rule\nKeep it small.\n\n### task\nAdd a dark theme.");
    }

    [Fact]
    public void A_number_and_a_boolean_are_in_json_form_and_null_is_none()
    {
        AgentBlock step = Step(("count", Ref("architect", "count")), ("ok", Ref("architect", "ok")), ("gone", Ref("architect", "gone")));

        StepMessage.Compose(Task, step, Resolve).ShouldEndWith("### count\n3\n\n### ok\ntrue\n\n### gone\n(none)");
    }

    [Fact]
    public void A_step_that_has_not_run_and_a_missing_field_give_none()
    {
        AgentBlock step = Step(("later", Ref("reviewer", "verdict")), ("missing", Ref("architect", "nothing")));

        StepMessage.Compose(Task, step, Resolve).ShouldEndWith("### later\n(none)\n\n### missing\n(none)");
    }

    [Fact]
    public void An_object_or_array_is_indented_json_in_a_fenced_block()
    {
        AgentBlock step = Step(("files", Ref("architect", "files")), ("risk", Ref("architect", "risk")));

        StepMessage.Compose(Task, step, Resolve).ShouldEndWith(
            "### files\n```json\n[\n  \"a.cs\",\n  \"b.cs\"\n]\n```\n\n### risk\n```json\n{\n  \"level\": \"low\",\n  \"notes\": null\n}\n```");
    }

    [Fact]
    public void A_nested_field_is_followed_down()
    {
        StepMessage.Compose(Task, Step(("level", Ref("architect", "risk", "level"))), Resolve).ShouldEndWith("### level\nlow");
    }

    [Fact]
    public void A_list_is_its_items_one_per_line()
    {
        AgentBlock step = Step(("notes", new WithList([new WithLiteral("first"), Ref("architect", "summary"), Ref("architect", "files")])));

        StepMessage.Compose(Task, step, Resolve).ShouldEndWith(
            "### notes\n- first\n- Use tokens.\n- ```json\n  [\n    \"a.cs\",\n    \"b.cs\"\n  ]\n  ```");
    }

    [Fact]
    public void A_value_over_64_KiB_is_cut_with_a_note()
    {
        string big = new('x', StepMessage.MaxValueCharacters + 10);
        AgentBlock step = Step(("big", new WithLiteral(big)), ("after", new WithLiteral("kept")));

        string message = StepMessage.Compose(Task, step, Resolve);

        message.ShouldContain("### big\n" + new string('x', StepMessage.MaxValueCharacters) + "\n(cut at 64 KiB)\n\n### after\nkept");
    }

    [Fact]
    public void The_whole_message_is_cut_at_256_KiB()
    {
        string part = new('y', 60 * 1024);
        AgentBlock step = Step([.. Enumerable.Range(0, 6).Select(index => ($"v{index}", (WithValue)new WithLiteral(part)))]);

        StepMessage.Compose(Task, step, Resolve).Length.ShouldBe(StepMessage.MaxMessageCharacters);
    }

    [Fact]
    public void A_cut_never_splits_a_surrogate_pair()
    {
        string big = new string('x', StepMessage.MaxValueCharacters - 1) + "\U0001F600tail";

        string message = StepMessage.Compose(Task, Step(("big", new WithLiteral(big))), Resolve);

        message.ShouldEndWith(new string('x', StepMessage.MaxValueCharacters - 1) + "\n(cut at 64 KiB)");
    }

    private static WithReference Ref(string step, params string[] fields) => new(new Reference(ReferenceKind.Step, step, fields));

    private static AgentBlock Step(params (string Name, WithValue Value)[] with) =>
        new("reviewer", 3, "reviewer", [.. with.Select(given => new WithEntry(given.Name, given.Value))], StepContext.Fresh, null);

    private static JsonElement? Resolve(Reference reference)
    {
        if (reference.Kind == ReferenceKind.Thread)
        {
            return JsonSerializer.SerializeToElement(Task);
        }

        if (!Outputs.TryGetValue(reference.Name, out string? json))
        {
            return null;
        }

        JsonElement current = JsonElement.Parse(json);
        foreach (string field in reference.Fields)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(field, out current))
            {
                return null;
            }
        }

        return current;
    }
}
