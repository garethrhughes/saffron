using System.Text;
using System.Text.Json;
using Saffron.Core.Git;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0051, AC-14: which projects a thread changed, from the files that differ between two snapshots, and which a loop's round then checks.</summary>
public sealed class CheckChangesTests
{
    private static readonly string[] All = ["api", "web", "web/admin"];

    [Fact]
    public void A_file_belongs_to_the_deepest_project_that_holds_it()
    {
        Of(All, "web/admin/src/a.js", "web/b.js").Parts.ShouldBe(["web/admin", "web"], ignoreOrder: true);

        // A name that only begins as a project's does is another folder.
        CheckChanges beside = Of(All, "web2/a.js");
        beside.Parts.ShouldBeEmpty();
        beside.OfNoProject.ShouldBe(1);
        Of(["", .. All], "web2/a.js", ".eslintrc", "x").Parts.ShouldBe([""]);
    }

    [Fact]
    public void Both_sides_of_a_rename_count_and_a_side_of_no_project_counts_the_file_once()
    {
        Of(All, Renamed("api/a.js", "web/a.js")).Parts.ShouldBe(["api", "web"], ignoreOrder: true);
        CheckChanges outside = Of(All, Renamed("old/a.js", "web/a.js"), Renamed("old/b.js", "new/b.js"));
        (outside.Parts.Single(), outside.OfNoProject).ShouldBe(("web", 2));
    }

    [Fact]
    public void A_file_in_a_folder_that_is_skipped_belongs_to_none_not_to_the_one_above()
    {
        CheckChanges changes = Of(["", .. All], "web/examples/one/a.js", "web/examples/two/b.js", "node_modules/x", "web/admin/.cache/c", "examples");

        changes.Skipped.ShouldBe(["node_modules", "web/admin/.cache", "web/examples"]);
        changes.Parts.ToArray().ShouldBe([""], customMessage: "a file of that name is no folder");
        changes.OfNoProject.ShouldBe(0);
    }

    /// <summary>What was a project's folder is a file or a link now, or was one.</summary>
    [Fact]
    public void An_entry_in_the_place_of_a_projects_folder_is_that_projects()
    {
        Of(["", .. All], "web").Parts.ShouldBe(["web"]);
    }

    [Fact]
    public void Paths_are_read_from_the_projects_folder_and_one_that_is_not_text_belongs_to_none()
    {
        CheckChanges.Of([Entry("sub/web/a.js"), Entry("web/a.js"), Entry("subxapi/a.js")], "sub", All).ShouldSatisfyAllConditions(changes => changes.Parts.ShouldBe(["web"]), changes => changes.OfNoProject.ShouldBe(2));
        ChangedEntry unreadable = new(RawChange.Added, "", "", "", "", new byte[] { (byte)'w', (byte)'e', (byte)'b', (byte)'/', 0xff });
        CheckChanges.Of([unreadable], string.Empty, All).ShouldSatisfyAllConditions(changes => changes.Parts.ShouldBeEmpty(), changes => changes.OfNoProject.ShouldBe(1));
    }

    [Fact]
    public void Whether_a_folder_has_a_change_is_told_at_any_depth()
    {
        CheckChanges changes = Of([""], "packages/ui/src/a.js");

        changes.IsIn("packages/ui").ShouldBeTrue();
        changes.IsIn("").ShouldBeTrue();
        changes.IsIn("packages/u").ShouldBeFalse();
    }

    [Fact]
    public void A_round_runs_the_changed_ones_and_those_that_did_not_pass_last()
    {
        CheckHistory history = History(("api", 1), ("web", 0));

        CheckChanges.ToRun(All, Of(All, "web/a.js"), history).ShouldBe(["api", "web", "web/admin"], "one that never ran hasn't passed");
        CheckChanges.ToRun(["api", "web"], Of(All, "web/a.js"), History(("api", 0), ("web", 0))).ShouldBe(["web"]);
        CheckChanges.ToRun(["api", "web"], Of(All, "web/a.js"), history).ShouldBe(["api", "web"]);
        CheckChanges.ToRun(["api", "web"], Of(All, "web/admin/a.js"), history).ShouldBe(["api"], "what changed has no check of its own");
    }

    [Fact]
    public void All_run_when_it_can_not_be_told_when_a_change_is_of_no_project_and_when_nothing_would_be_left()
    {
        CheckHistory passed = History(("api", 0), ("web", 0));
        string[] both = ["api", "web"];

        CheckChanges.ToRun(both, null, passed).ShouldBe(both);
        CheckChanges.ToRun(both, Of(All, "web/a.js", "package-lock.json"), passed).ShouldBe(both);
        CheckChanges.ToRun(both, Of(All, "web/a.js", "web/dist/a.js"), passed).ShouldBe(both);
        CheckChanges.ToRun(both, Of(All, "web/admin/a.js"), passed).ShouldBe(both);
        CheckChanges.ToRun(both, Of(All, Array.Empty<string>()), History(("api", 1), ("web", 0))).ShouldBe(both, "with no change, not only the one that failed");
    }

    private static CheckHistory History(params (string Folder, int Code)[] ran) => CheckHistory.None.With(
        "tests", CheckOutput.Of([.. ran.Select(each => new CheckPart(each.Folder, "node", CheckPartEnd.Exited, each.Code))], 3, CheckCoverage.None), [new Frame(0, 1), new Frame(1)]);

    private static ChangedEntry Entry(string path) => new(RawChange.Modified, "", "", "", "", Encoding.UTF8.GetBytes(path));

    private static ChangedEntry Renamed(string from, string to) => Entry(to) with { Change = RawChange.Renamed, OldPath = Encoding.UTF8.GetBytes(from) };

    private static CheckChanges Of(string[] parts, params string[] paths) => CheckChanges.Of([.. paths.Select(Entry)], string.Empty, parts);

    private static CheckChanges Of(string[] parts, params ChangedEntry[] entries) => CheckChanges.Of(entries, string.Empty, parts);
}

/// <summary>Feature 0051, AC-14 and AC-15: what the checks so far came to, as their own stored results have it.</summary>
public sealed class CheckHistoryTests
{
    private static readonly string[] Both = ["api", "web"];

    [Fact]
    public void A_pass_counts_only_on_the_files_it_was_made_on()
    {
        CheckHistory history = CheckHistory.None.With("tests", Output(Ran("api", 0, "t1"), Ran("web", 0, null)), Round(1));

        history.HasPassedOn("api", "t1").ShouldBeTrue();
        history.HasPassedOn("api", "t2").ShouldBeFalse();
        history.HasPassedOn("web", "t1").ShouldBeFalse("its files changed while it ran");
        history.HasPassed("web").ShouldBeTrue();
        history.With("tests", Output(Ran("api", 1, "t1")), Round(2)).HasPassedOn("api", "t1").ShouldBeFalse("its last result counts");
    }

    [Fact]
    public void A_lost_one_and_one_past_its_time_have_not_passed()
    {
        CheckHistory history = CheckHistory.None.With(
            "tests", Output(new CheckPart("api", "go", CheckPartEnd.Lost, null) { Tree = "t1" }, new CheckPart("web", "node", CheckPartEnd.TimedOut, null) { Tree = "t1" }), Round(1));

        Both.ShouldAllBe(folder => !history.HasPassed(folder) && !history.HasPassedOn(folder, "t1"));
    }

    [Fact]
    public void It_is_owed_while_one_has_not_passed_on_these_files_or_they_can_not_be_read()
    {
        CheckHistory history = CheckHistory.None.With("tests", Output(Ran("api", 0, "t1"), Ran("web", 0, "t1")), Round(1));

        history.IsOwed(Both, "t1").ShouldBeFalse();
        history.IsOwed(Both, "t2").ShouldBeTrue();
        history.IsOwed(Both, null).ShouldBeTrue();
        history.IsOwed([.. Both, "infra"], "t1").ShouldBeTrue();
        history.IsOwed(["api"], "t1").ShouldBeFalse();
        history.IsOwed(["api"], "t2").ShouldBeTrue("the only one of several with a check");
        history.IsOwed([], null).ShouldBeFalse();
    }

    [Fact]
    public void When_all_of_them_were_last_checked_is_told_by_the_loop_it_was_in()
    {
        CheckHistory history = CheckHistory.None;
        history.LastWhole(Both, Round(1)).ShouldBe("Not every project's check has run yet.");

        history = history.With("tests", Output(Ran("api", 0, "t")), Round(1));
        history.LastWhole(Both, Round(2)).ShouldBe("Not every project's check has run yet.");

        CheckHistory before = history.With(StartingCheck.StepId, Output(Ran("api", 0, "t"), Ran("web", 1, "t")), [new Frame(0)]);
        before.LastWhole(Both, Round(2)).ShouldBe("Every project's check last ran before the change.");

        CheckHistory second = before.With("tests", Output(Ran("api", 0, "t"), Ran("web", 0, "t") with { Earlier = true }), Round(2)).With("tests", Output(Ran("api", 0, "t")), Round(3));
        second.LastWhole(Both, Round(3)).ShouldBe("Every project's check last ran in round 2.");
        second.LastWhole(Both, [new Frame(4, 3), new Frame(1)]).ShouldBe("Every project's check last ran before this loop.");
        second.With("other", Output(Ran("api", 0, "t"), Ran("web", 0, "t")), [new Frame(2)]).LastWhole(Both, Round(3)).ShouldBe("Every project's check last ran before this loop.");

        // One that was lost wasn't checked.
        before.With("tests", Output(Ran("api", 0, "t"), new CheckPart("web", "node", CheckPartEnd.Lost, null)), Round(2)).LastWhole(Both, Round(3)).ShouldBe("Every project's check last ran before the change.");
    }

    [Fact]
    public void Which_check_ran_last_is_kept_also_of_one_line()
    {
        CheckHistory history = CheckHistory.None.With("a", Output(Ran("api", 0, "t")), Round(1)).With("b", JsonElement.Parse("""{"exit_code":0}"""), Round(1));

        history.OrderOf("b").ShouldBeGreaterThan(history.OrderOf("a"));
        history.OrderOf("none").ShouldBe(-1);
        history.With("a", Output(), Round(2)).ShouldSatisfyAllConditions(later => later.OrderOf("a").ShouldBeGreaterThan(later.OrderOf("b")));
    }

    private static Frame[] Round(int round) => [new Frame(1, round), new Frame(1)];

    private static CheckPart Ran(string folder, int code, string? tree) => new(folder, "node", CheckPartEnd.Exited, code) { Tree = tree };

    private static JsonElement Output(params CheckPart[] parts) => CheckOutput.Of(parts, 2, CheckCoverage.None);
}
