using Saffron.Contracts.Threads;
using Saffron.Core.Definitions;
using Saffron.Core.Definitions.Import;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0009, sections 2, 4 and 5: a Claude-format agent converted to Saffron's (AC-2, AC-3, AC-4, AC-6).</summary>
public sealed class ClaudeFormatTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private static readonly string[] Models = ["sonnet", "opus", "haiku"];

    private const string Developer = """
        ---
        name: developer
        description: Use when implementing features
          or bug fixes.
        color: green
        ---

        # Developer

        Read [`RULES.md#testing`](../RULES.md#testing) and the overlay in [`rules/`](../rules/).
        See [the template](../templates/README.md) and [a profile](../profiles/dotnet.md).
        Write tests in the same commit as the feature code.
        Run `git diff <base>...HEAD` before handing off.
        The lockfile is committed and authoritative.
        """;

    private static ConvertedAgent Convert(string text, bool shared = true, string file = "developer.md") =>
        ClaudeFormat.ConvertAgent(Yaml, file, text, shared, Models);

    private static AgentDefinition Parsed(string text, string name = "developer") => AgentParser.Parse(Yaml, name + ".md", text);

    [Fact]
    public void An_agent_with_no_tools_gets_the_full_list_its_role_and_the_shared_skill_and_loads()
    {
        ConvertedAgent converted = Convert(Developer);

        AgentDefinition agent = Parsed(converted.Plain);
        agent.Description.ShouldBe("Use when implementing features or bug fixes.");
        agent.Tools.ShouldBe(["Read", "Grep", "Glob", "Edit", "Write", "Bash"]);
        agent.Skills.ShouldBe(["engineering-rules"]);
        agent.Model.ShouldBeNull();
        agent.Returns.Fields.Select(field => field.Name).ShouldBe(["summary", "files_changed", "tests", "touches_security", "pr_draft"]);
        converted.Notices.ShouldBe([new ImportNotice(ImportNoticeKind.LinksNotBrought, "developer", "1")]);
    }

    [Fact]
    public void Tools_are_mapped_to_saffrons_names_in_its_order_and_the_others_named()
    {
        string text = Developer.Replace("color: green", "tools: Bash, WebFetch, Read, MultiEdit, mcp__github__push, Grep", StringComparison.Ordinal);

        ConvertedAgent converted = Convert(text);

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Edit", "Bash"]);
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.ToolsLeftOut, "developer", "WebFetch, mcp__github__push"));
    }

    [Theory]
    [InlineData("model: haiku", "haiku", null)]
    [InlineData("model: inherit", null, null)]
    [InlineData("model: claude-x-1", null, "claude-x-1")]
    public void A_model_is_kept_only_when_the_provider_lists_it(string line, string? kept, string? named)
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", line, StringComparison.Ordinal));

        Parsed(converted.Plain).Model.ShouldBe(kept);
        converted.Notices.Where(notice => notice.Kind == ImportNoticeKind.ModelLeftOut).Select(notice => notice.Detail).ShouldBe(named is null ? [] : [named]);
    }

    [Theory]
    [InlineData("architect", "needs_proposal")]
    [InlineData("reviewer", "verdict")]
    [InlineData("infosec", "exceptions")]
    [InlineData("decision-log", "adrs")]
    [InlineData("design", "plan")]
    public void Each_role_in_the_table_declares_its_fields(string name, string field)
    {
        ConvertedAgent converted = Convert(Developer.Replace("name: developer", $"name: {name}", StringComparison.Ordinal), file: name + ".md");

        Parsed(converted.Plain, name).Returns.Fields.Select(each => each.Name).ShouldContain(field);
        converted.Notices.ShouldNotContain(notice => notice.Kind == ImportNoticeKind.SummaryOnly);
    }

    [Fact]
    public void The_reviewers_findings_are_objects_with_a_severity()
    {
        ReturnField findings = Parsed(Convert(Developer.Replace("name: developer", "name: reviewer", StringComparison.Ordinal), file: "reviewer.md").Plain, "reviewer")
            .Returns.Fields.Single(field => field.Name == "findings");

        findings.Type.ShouldBe(ReturnFieldType.Objects);
        findings.Fields.Select(field => field.Name).ShouldBe(["severity", "where", "finding"]);
    }

    [Fact]
    public void An_agent_not_in_the_table_returns_a_summary_and_is_named()
    {
        ConvertedAgent converted = Convert(Developer.Replace("name: developer", "name: release", StringComparison.Ordinal), file: "release.md");

        Parsed(converted.Plain, "release").Returns.ShouldBe(ReturnsDeclaration.Default);
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.SummaryOnly, "release"));
    }

    [Fact]
    public void Links_to_the_shared_files_reach_the_skill_and_others_are_kept_and_counted()
    {
        ConvertedAgent converted = Convert(Developer);

        string body = Parsed(converted.Plain).Instructions;
        body.ShouldContain("](engineering-rules/RULES.md#testing)");
        body.ShouldContain("](engineering-rules/rules/)");
        body.ShouldContain("](engineering-rules/templates/README.md)");
        body.ShouldContain("](../profiles/dotnet.md)");

        ConvertedAgent alone = Convert(Developer, shared: false);
        Parsed(alone.Plain).Skills.ShouldBeEmpty();
        Parsed(alone.Plain).Instructions.ShouldContain("](../RULES.md#testing)");
        alone.Notices.ShouldBe([new ImportNotice(ImportNoticeKind.LinksNotBrought, "developer", "4")]);
    }

    [Theory]
    [InlineData("[a sibling](release.md)", "[a sibling](release.md)", 1)]
    [InlineData("[down](notes/plan.md)", "[down](notes/plan.md)", 1)]
    [InlineData("[here](./plan.md)", "[here](./plan.md)", 1)]
    [InlineData("[titled](../profiles/dotnet.md \"The profile\")", "[titled](../profiles/dotnet.md \"The profile\")", 1)]
    [InlineData("[rules](../RULES.md \"The rules\")", "[rules](engineering-rules/RULES.md \"The rules\")", 0)]
    [InlineData("[web](https://example.com/a.md)", "[web](https://example.com/a.md)", 0)]
    [InlineData("[mail](mailto:someone@example.com)", "[mail](mailto:someone@example.com)", 0)]
    [InlineData("[section](#testing)", "[section](#testing)", 0)]
    [InlineData("[root](/etc/hosts)", "[root](/etc/hosts)", 0)]
    public void Every_relative_link_to_a_file_not_brought_is_kept_and_counted_titled_or_not(string link, string written, int counted)
    {
        // AC-4 (review 0001, 3c n-2): a relative link to anything but the shared files is kept and counted, whether it
        // starts ../, ./ or neither, and a link with a title is read like one without.
        (string text, int notBrought) = ClaudeFormat.RewriteLinks("See " + link + ".", sharedSkill: true);

        (text, notBrought).ShouldBe(("See " + written + ".", counted));
    }

    [Fact]
    public void Conflicting_lines_are_counted_and_the_rewrite_adds_the_note_and_changes_only_the_range()
    {
        ConvertedAgent converted = Convert(Developer);

        // "same commit" and "<base>...HEAD"; "the lockfile is committed" describes, it does not instruct.
        converted.ConflictLines.ShouldBe(2);
        converted.Plain.ShouldNotContain("In Saffron.");
        converted.Plain.ShouldContain("git diff <base>...HEAD");

        string rewritten = Parsed(converted.Rewritten).Instructions;
        rewritten.ShouldStartWith("> **In Saffron.**");
        rewritten.ShouldContain("Run `git diff HEAD` before handing off.");
        rewritten.ShouldContain("Write tests in the same commit as the feature code.");
    }

    [Theory]
    [InlineData("Use the GitHub MCP server to:")]
    [InlineData("Then git push the branch.")]
    [InlineData("Run `gh pr create`.")]
    [InlineData("Create branches when starting a feature.")]
    [InlineData("push and open")]
    [InlineData("open a pull request when done")]
    [InlineData("git checkout -b feature/x")]
    public void Each_instruction_to_branch_commit_push_or_open_a_pull_request_is_flagged(string line)
    {
        ClaudeFormat.CountConflicts(line).ShouldBe(1);
    }

    [Theory]
    [InlineData("Review a pull request for correctness.")]
    [InlineData("Secrets committed in any file.")]
    [InlineData("The branch is pushed by Saffron.")]
    public void Description_is_not_flagged(string line)
    {
        ClaudeFormat.CountConflicts(line).ShouldBe(0);
    }

    [Fact]
    public void A_long_description_is_cut_at_a_sentence_end_and_named()
    {
        string description = "First sentence is here. " + new string('x', 1100);

        ConvertedAgent converted = Convert(Developer.Replace("Use when implementing features\n  or bug fixes.", description, StringComparison.Ordinal));

        Parsed(converted.Plain).Description.ShouldBe("First sentence is here.");
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.DescriptionShortened, "developer", AgentParser.MaxDescriptionLength.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>Infosec L-2 (2026-12-07): a cut with no sentence end never leaves half of a surrogate pair.</summary>
    [Fact]
    public void A_cut_through_an_emoji_drops_the_whole_emoji()
    {
        string description = new string('x', AgentParser.MaxDescriptionLength - 1) + "\U0001F600" + new string('y', 50);

        ConvertedAgent converted = Convert(Developer.Replace("Use when implementing features\n  or bug fixes.", description, StringComparison.Ordinal));

        string cut = Parsed(converted.Plain).Description;
        cut.ShouldBe(new string('x', AgentParser.MaxDescriptionLength - 1));
        char.IsHighSurrogate(cut[^1]).ShouldBeFalse();
    }

    /// <summary>The cut is at the Agent Skills standard's 1,024 characters (500 until 2026-12-07).</summary>
    [Fact]
    public void A_description_of_1024_characters_is_kept_whole()
    {
        string description = "First sentence is here. " + new string('x', 1000);

        ConvertedAgent converted = Convert(Developer.Replace("Use when implementing features\n  or bug fixes.", description, StringComparison.Ordinal));

        Parsed(converted.Plain).Description.ShouldBe(description);
        converted.Notices.ShouldNotContain(new ImportNotice(ImportNoticeKind.DescriptionShortened, "developer"));
    }

    [Theory]
    [InlineData("name: Developer", "is not lower-case")]
    [InlineData("name: other", "is not the file's name")]
    public void A_name_saffron_cannot_use_is_a_problem(string line, string reason)
    {
        Should.Throw<DefinitionFormatException>(() => Convert(Developer.Replace("name: developer", line, StringComparison.Ordinal)))
            .Message.ShouldContain(reason);
    }

    [Fact]
    public void A_description_with_quotes_and_colons_survives_the_round_trip()
    {
        const string description = "Use when: \"reviewing\" a #change — it's fine; {x} [y] & 100%";

        ConvertedAgent converted = Convert(Developer.Replace("Use when implementing features\n  or bug fixes.", "'" + description.Replace("'", "''", StringComparison.Ordinal) + "'", StringComparison.Ordinal));

        Parsed(converted.Plain).Description.ShouldBe(description);
    }

    [Fact]
    public void Front_matter_that_is_not_yaml_but_plain_keys_is_read_as_claude_reads_it()
    {
        // .claude/agents/design.md: "description: Use for design-heavy frontend work: porting ..." is not valid YAML.
        const string text = "---\nname: developer\ndescription: Use for work: porting a design, and more.\ntools: [Read, Bash]\n---\n\nBody.\n";

        AgentDefinition agent = Parsed(Convert(text).Plain);

        agent.Description.ShouldBe("Use for work: porting a design, and more.");
        agent.Tools.ShouldBe(["Read", "Bash"]);
    }

    [Fact]
    public void An_alias_is_still_refused_however_the_front_matter_is_read()
    {
        const string text = "---\nname: &n developer\ndescription: *n\n---\n\nBody.\n";

        Should.Throw<DefinitionFormatException>(() => Convert(text)).Message.ShouldContain("anchors and aliases");
    }

    [Fact]
    public void A_skill_file_keeps_its_name_and_description_and_drops_other_keys()
    {
        const string skill = "---\nname: ci-local\ndescription: Run CI locally.\nallowed-tools: Bash\n---\n\nRun it.\n";

        SkillDefinition converted = SkillParser.Parse(Yaml, "ci-local", ClaudeFormat.ConvertSkillFile(Yaml, "ci-local", skill, note: false));

        converted.Description.ShouldBe("Run CI locally.");
        converted.Body.ShouldBe("Run it.");
    }

    [Fact]
    public void Tools_the_source_forbids_are_left_out_and_named_infosec_3c_M1()
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", "disallowedTools: Bash, MultiEdit", StringComparison.Ordinal));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Glob", "Write"]);
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.ToolsNarrowed, "developer", "Edit, Bash"));
    }

    [Fact]
    public void An_agent_that_only_plans_keeps_only_the_tools_that_change_nothing_infosec_3c_M1()
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", "tools: Read, Write, Bash\npermissionMode: plan", StringComparison.Ordinal));

        Parsed(converted.Plain).Tools.ShouldBe(["Read"]);
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.ToolsNarrowed, "developer", "Write, Bash"));
    }

    [Theory]
    [InlineData("tools: Grep, Glob, Bash")]
    [InlineData("disallowedTools: Read, Write, Edit")]
    public void An_agent_without_read_is_written_without_the_shared_skill_and_what_is_written_loads(string line)
    {
        // Review of the 0001 fixes, item 1: a skill is read with Read, and Read is never added (that would widen a
        // disallowedTools: Read), so the shared skill is left off and the preview says so.
        ConvertedAgent converted = Convert(Developer.Replace("color: green", line, StringComparison.Ordinal));

        AgentDefinition agent = Parsed(converted.Plain);
        agent.Tools.ShouldNotContain("Read");
        Should.NotThrow(() => AgentParser.CheckSkillsReadable(agent));
        agent.Skills.ShouldBeEmpty();
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.SharedSkillLeftOut, "developer"));
    }

    [Theory]
    [InlineData("tools: Write, Grep")]
    [InlineData("tools: Edit")]
    [InlineData("disallowedTools: Read")]
    public void An_agent_that_writes_without_read_is_converted_as_it_is_with_a_notice_and_Read_is_never_added(string line)
    {
        // Feature 0032, AC-3 (ADR 0073, point 2): the preview says it won't load; what is written is the source's tools.
        ConvertedAgent converted = Convert(Developer.Replace("color: green", line, StringComparison.Ordinal));

        Parsed(converted.Plain).Tools.ShouldNotContain("Read");
        Parsed(converted.Rewritten).Tools.ShouldNotContain("Read");
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.WritesWithoutRead, "developer"));
    }

    [Theory]
    [InlineData("tools: Read, Write")]
    [InlineData("tools: Grep, Bash")]
    public void An_agent_that_reads_or_does_not_write_has_no_such_notice(string line)
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", line, StringComparison.Ordinal));

        converted.Notices.ShouldNotContain(notice => notice.Kind == ImportNoticeKind.WritesWithoutRead);
    }

    [Fact]
    public void An_agent_without_read_keeps_its_rule_links_as_links_not_brought()
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", "tools: Grep, Bash", StringComparison.Ordinal));

        converted.Plain.ShouldNotContain("](engineering-rules/");
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.LinksNotBrought, "developer", "4"));
    }

    /// <summary>Front matter strict YAML refuses (an unquoted ": " in the description), so the loose reading is used.</summary>
    private static string Loose(string keys) =>
        "---\nname: developer\ndescription: Use for work: porting a design.\n" + keys + "\n---\n\nBody.\n";

    [Fact]
    public void A_block_list_of_forbidden_tools_read_the_loose_way_still_forbids_them_review_3c_M1()
    {
        ConvertedAgent converted = Convert(Loose("disallowedTools:\n  - Bash\n  - Write"));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Glob", "Edit"]);
    }

    [Fact]
    public void An_unindented_block_list_of_forbidden_tools_read_the_loose_way_still_forbids_them_review_3c_M1()
    {
        ConvertedAgent converted = Convert(Loose("disallowedTools:\n- Bash\n- MultiEdit"));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Glob", "Write"]);
    }

    [Fact]
    public void A_block_list_of_tools_read_the_loose_way_gives_exactly_those_tools_review_3c_M1()
    {
        ConvertedAgent converted = Convert(Loose("tools:\n  - Read\n  - 'Grep'\n  - WebFetch"));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep"]);
    }

    [Fact]
    public void A_key_whose_indented_lines_mix_list_items_and_text_is_refused_review_3c_M1()
    {
        Should.Throw<DefinitionFormatException>(() => Convert(Loose("disallowedTools:\n  - Bash\n  Write")));
    }

    [Fact]
    public void Forbidden_tools_whose_text_comes_before_list_items_are_read_as_one_value_and_refused_review_3c_minor_5()
    {
        Should.Throw<DefinitionFormatException>(() => Convert(Loose("disallowedTools:\n  Bash\n  - Write")))
            .Message.ShouldContain("disallowedTools has an entry that is not a tool name.");
    }

    [Fact]
    public void Tools_whose_text_comes_before_list_items_are_read_as_one_value_and_left_out_review_3c_minor_5()
    {
        ConvertedAgent converted = Convert(Loose("tools:\n  Read\n  - Write"));

        Parsed(converted.Plain).Tools.ShouldBeEmpty();
        converted.Notices.ShouldContain(new ImportNotice(ImportNoticeKind.ToolsLeftOut, "developer", "Read - Write"));
    }

    [Theory]
    [InlineData("disallowedTools: Bash - Write")]
    [InlineData("disallowedTools: -Bash")]
    [InlineData("disallowedTools: [Bash, Write tool]")]
    public void A_forbidden_tool_saffron_cannot_recognise_refuses_the_agent_review_3c_M1(string line)
    {
        Should.Throw<DefinitionFormatException>(() => Convert(Developer.Replace("color: green", line, StringComparison.Ordinal)))
            .Message.ShouldContain("disallowedTools");
    }

    [Theory]
    [InlineData("disallowedTools:\n  - [Bash]\n  - {Write: x}")]
    [InlineData("disallowedTools: [Bash, [Write]]")]
    public void A_forbidden_tools_entry_that_is_a_list_or_a_map_refuses_the_agent_review_3c_minor_1(string keys)
    {
        Should.Throw<DefinitionFormatException>(() => Convert(Developer.Replace("color: green", keys, StringComparison.Ordinal)))
            .Message.ShouldContain("disallowedTools has an entry that is not a tool name.");
    }

    [Theory]
    [InlineData("disallowedTools: Bash(git push:*)")]
    [InlineData("disallowedTools: bash")]
    public void A_partial_or_differently_cased_forbidden_tool_forbids_the_whole_tool_review_3c_M1(string line)
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", line, StringComparison.Ordinal));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Glob", "Edit", "Write"]);
    }

    [Fact]
    public void A_forbidden_tool_saffron_does_not_have_changes_nothing()
    {
        ConvertedAgent converted = Convert(Developer.Replace("color: green", "disallowedTools: WebFetch, mcp__github__push", StringComparison.Ordinal));

        Parsed(converted.Plain).Tools.ShouldBe(["Read", "Grep", "Glob", "Edit", "Write", "Bash"]);
    }
}
