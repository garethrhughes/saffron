using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0051, AC-23 and AC-25: a project's commands under their folders, as an agent is told them.</summary>
public sealed class PreamblePartsTests
{
    [Fact]
    public void Commands_are_listed_under_their_folders_and_each_is_said_to_start_in_its_own()
    {
        string preamble = For(new("", "check", "dotnet test"), new("web", "check", "npm test"), new("web", "lint", "npm run lint"));

        preamble.ShouldContain(string.Join("\n\n", SaffronPreamble.ProjectCommandsLead, SaffronPreamble.DataNote,
            "```\n[the top folder]\ncheck: dotnet test\n\n[web/]\ncheck: npm test\nlint: npm run lint\n```", SaffronPreamble.PartCommandsRunExactly));
    }

    /// <summary>Feature 0055, AC-1: a cd in the same line, or in brackets with it, is a line no rule or allowance knows.</summary>
    [Fact]
    public void One_in_a_folder_is_run_as_written_after_a_cd_of_its_own() =>
        SaffronPreamble.PartCommandsRunExactly.ShouldBe(
            "Each command starts in the folder it is listed under. To run one of these, first cd to its folder in a command of its own, then run its line exactly as written; if it is in "
            + "the last commit, it can then be allowed for this thread, in that folder.");

    [Fact]
    public void The_top_folders_commands_come_first_whatever_the_order_they_are_kept_in() =>
        For(new("web", "check", "npm test"), new("", "check", "make")).ShouldContain("[the top folder]\ncheck: make\n\n[web/]\ncheck: npm test\n");

    [Fact]
    public void With_the_top_folder_only_the_text_is_as_it_was()
    {
        PreambleContext before = new([new("check", "make"), new("lint", "make lint")], null);

        SaffronPreamble.For(null, new PreambleContext([], null) { Commands = [new("", "check", "make"), new("", "lint", "make lint")] }).ShouldBe(SaffronPreamble.For(null, before));
    }

    [Fact]
    public void A_folders_name_stays_on_its_line_in_the_fence_and_one_shown_altered_is_promised_nothing()
    {
        string preamble = For(new PreambleCommand("a\nb```\n\u202E", "check", "npm test"));

        preamble.ShouldContain("````\n[a\uFFFDb```\uFFFD\uFFFD/] " + SaffronPreamble.FolderShownAltered + "\ncheck: npm test\n````");
        preamble.ShouldNotContain(SaffronPreamble.PartCommandsRunExactly);
    }

    [Fact]
    public void What_is_over_twenty_commands_is_counted()
    {
        string preamble = For([.. Enumerable.Range(0, 25).Select(number => new PreambleCommand(number < 15 ? "a" : "b", "c" + number, "make"))]);

        (Lines(preamble), preamble.Contains("\n\n... and 5 more, not named here.", StringComparison.Ordinal)).ShouldBe((20, true));
    }

    [Fact]
    public void What_is_over_the_characters_is_counted_and_each_that_is_listed_is_whole()
    {
        string line = new('x', 1900);

        string preamble = For([.. Enumerable.Range(0, 6).Select(number => new PreambleCommand("p" + number, "c", line))]);

        (Lines(preamble), preamble.Contains("[p4/]", StringComparison.Ordinal), preamble.Contains("\n\n... and 2 more, not named here.", StringComparison.Ordinal)).ShouldBe((4, false, true));
    }

    [Fact]
    public void More_than_twenty_of_the_top_folders_are_counted_too()
    {
        PreambleContext context = new([.. Enumerable.Range(0, 23).Select(number => new KeyValuePair<string, string>("c" + number, "make"))], null);

        SaffronPreamble.For(null, context).ShouldContain("... and 3 more, not named here.");
    }

    private static int Lines(string preamble) => preamble.Split('\n').Count(line => line.StartsWith('c') && line.Contains(": ", StringComparison.Ordinal));

    private static string For(params PreambleCommand[] commands) => SaffronPreamble.For(null, new PreambleContext([], null) { Commands = commands });
}
