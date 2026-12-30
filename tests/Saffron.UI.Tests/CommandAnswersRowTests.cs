using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0047, round D (CommandRows.dc.html): what a command's row says when Saffron didn't run it, or can't tell how it ended; what its opened output looks like; and what
/// a search and the search for the project's commands say.
/// </summary>
public sealed class CommandAnswersRowTests
{
    private const string Whole = "Saffron didn't run this command: the check of its sandbox keeps running out of time. The file tools still work.";
    private static readonly WhyLines Lines = new("The check of its sandbox keeps running out of time.", "Commands can run again 5 minutes after the last check.");

    private static ToolCallRow Refused(WhyLines? why = null, ToolCallStatus status = ToolCallStatus.Failed, ToolCallDecision decision = ToolCallDecision.None, ToolOutputReader? read = null) =>
        new(new ToolCallItem(1, "run", ToolKind.Command, "npm test", status, Whole, decision) { Why = why ?? Lines, Run = Ran(CommandState.NotStarted) }, GroupPosition.Only, read);

    private static ToolCallRow Unknown(ToolCallDecision decision = ToolCallDecision.None, ToolOutputReader? read = null) => new(
        new ToolCallItem(1, "run", ToolKind.Command, "make check", ToolCallStatus.Failed, "whole", decision)
        {
            Why = new WhyLines("Saffron couldn't read how this command ended.", "It doesn't count as passed. Run it again."),
            Run = Ran(CommandState.Unknown),
        },
        GroupPosition.Only, read);

    private static CommandRun Ran(CommandState state) => new("npm test", state, ExitCode: null, CommandActor.Agent, ActorName: null);

    private static View Bound(TranscriptRow row)
    {
        View view = TranscriptRowTemplate.Instance.Create(TranscriptRowTemplate.Instance.KeyOf(row));
        view.BindingContext = row;
        return view;
    }

    private static T Find<T>(View view, string id)
        where T : View => ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<T>().Single(part => DesignId.GetId(part) == id);

    /// <summary>D-2, DQ-228: with no press, what is in the way and what to do, in place of the tail; the word is "refused", in warn.</summary>
    [Theory]
    [InlineData(ToolCallStatus.Failed)]
    [InlineData(ToolCallStatus.Refused)]
    public void A_command_saffron_didnt_run_says_why_and_what_to_do(ToolCallStatus status)
    {
        ToolCallRow row = Refused(status: status, decision: ToolCallDecision.AllowedOnce);

        (row.StatusText, row.StatusColourRole).ShouldBe(("refused", "Color.Warn"));
        (row.HasTail, row.IsMeasured).ShouldBe((false, true));
        View view = Bound(row);
        SelectableText(view, TranscriptRowTemplate.ToolWhyId).ShouldBe((Lines.First, true));
        SelectableText(view, TranscriptRowTemplate.ToolWhatToDoId).ShouldBe((Lines.Second!, true));
        row.AccessibleName.ShouldBe($"run npm test, refused, {Lines.First} {Lines.Second}");
    }

    [Fact]
    public void A_reason_with_nothing_to_do_about_it_has_one_line()
    {
        View view = Bound(Refused(new WhyLines("Saffron makes commits and pushes itself. Agents can't."), ToolCallStatus.Refused));

        SelectableText(view, TranscriptRowTemplate.ToolWhyId).ShouldBe(("Saffron makes commits and pushes itself. Agents can't.", true));
        Find<Label>(view, TranscriptRowTemplate.ToolWhatToDoId).IsVisible.ShouldBeFalse();
    }

    /// <summary>Feature 0051, AC-26: the note stands under the command's own last lines and status, which stay as they are; a recycled view drops it.</summary>
    [Fact]
    public void A_command_that_seems_not_to_have_started_has_a_note_beside_its_own_output()
    {
        const string Note = "npm may not have started: its output says no version of it is set.";
        ToolCallItem item = new(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Failed, "No version is set for command npm") { Run = Ran(CommandState.Exited) };
        ToolCallRow plain = new(item, GroupPosition.Only, null);
        ToolCallRow row = new(item, GroupPosition.Only, null);

        row.Update(item with { Note = Note }).ShouldBeTrue("the row is higher by its note");

        (row.StatusText, row.StatusColourRole, row.TailText).ShouldBe((plain.StatusText, plain.StatusColourRole, "No version is set for command npm"));
        (row.IsMeasured, plain.IsMeasured).ShouldBe((true, false));
        row.AccessibleName.ShouldContain(", " + Note);
        row.TextAt(700)!.Find(CallTexts.Note)!.Text.ShouldBe(Note);
        View view = Bound(row);
        SelectableText(view, TranscriptRowTemplate.ToolNoteId).ShouldBe((Note, true));
        view.BindingContext = plain;
        Find<Label>(view, TranscriptRowTemplate.ToolNoteId).IsVisible.ShouldBeFalse();
    }

    /// <summary>Feature 0051, AC-20: what a check covered and what it didn't stand under the row, which stays done; the second in warn. A recycled view drops them.</summary>
    [Fact]
    public void A_check_of_several_projects_says_what_it_covered_and_what_it_did_not()
    {
        ToolCallItem item = new(1, "run", ToolKind.Command, "check in 2 projects", ToolCallStatus.Succeeded, "2 passed") { Run = Ran(CommandState.Exited) };
        ToolCallRow plain = new(item, GroupPosition.Only, null);
        ToolCallRow row = new(item, GroupPosition.Only, null);

        row.Update(item with { Covered = new CheckCovered(["Covered: api/.", "Ran for: web/."], ["Not covered: infra/ (Make), which has no check."]) }).ShouldBeTrue("the row is higher by them");

        (row.StatusText, row.StatusColourRole).ShouldBe((plain.StatusText, plain.StatusColourRole));
        (row.IsMeasured, plain.IsMeasured).ShouldBe((true, false));
        row.AccessibleName.ShouldEndWith(", Covered: api/. Ran for: web/. Not covered: infra/ (Make), which has no check.");
        row.TextAt(700)!.Find(CallTexts.Covered)!.Text.ShouldBe("Covered: api/.\nRan for: web/.");
        row.TextAt(700)!.Find(CallTexts.NotCovered)!.Text.ShouldBe("Not covered: infra/ (Make), which has no check.");
        View view = Bound(row);
        SelectableText(view, TranscriptRowTemplate.ToolCoveredId).ShouldBe(("Covered: api/.\nRan for: web/.", true));
        SelectableText(view, TranscriptRowTemplate.ToolNotCoveredId).ShouldBe(("Not covered: infra/ (Make), which has no check.", true));
        Find<Label>(view, TranscriptRowTemplate.ToolNoteId).IsVisible.ShouldBeFalse();
        view.BindingContext = plain;
        Find<Label>(view, TranscriptRowTemplate.ToolCoveredId).IsVisible.ShouldBeFalse();
        Find<Label>(view, TranscriptRowTemplate.ToolNotCoveredId).IsVisible.ShouldBeFalse();
    }

    /// <summary>D-S27: the whole text opens under the row, whatever its length, and is never the kept output, which is the agent's words alone.</summary>
    [Fact]
    public void Opened_it_shows_the_whole_text_the_agent_read()
    {
        bool read = false;
        ToolCallRow row = Refused(read: (_, _) => read = true);
        View view = Bound(row);
        row.ToggleCommand.CanExecute(null).ShouldBeTrue();

        row.ToggleCommand.Execute(null);

        SelectableText(view, TranscriptRowTemplate.ToolReasonId).ShouldBe((Whole, true));
        Find<Border>(view, TranscriptRowTemplate.ToolOutputId).IsVisible.ShouldBeTrue();
        Find<Border>(view, TranscriptRowTemplate.ToolOutputFootId).IsVisible.ShouldBeFalse();
        (row.OutputHeight, read).ShouldBe((0d, false));
        row.AccessibleName.ShouldEndWith(", reason shown");
    }

    /// <summary>D-S24: a path in the second line is cut by its characters, never in a drawn code, so the view and a copy have the same; all of it is in the opened row.</summary>
    [Fact]
    public void A_long_path_is_cut_in_the_second_line_and_the_first_is_never()
    {
        string first = new('w', 400);
        ToolCallRow row = Refused(new WhyLines(first, "Its path there: '" + new string('p', 400) + "'"));

        (row.WhyFirst, row.WhySecond.Length, row.WhySecond[^1]).ShouldBe((first, 160, '\u2026'));
        RowText copied = row.TextAt(700)!;
        (copied.Find(CallTexts.Tail)!.Text, copied.Find(CallTexts.Tail + 1)!.Text).ShouldBe((first, row.WhySecond));
    }

    /// <summary>D-7, DQ-270: neither a failure nor a pass. It did run, so opened it shows what it wrote.</summary>
    [Theory]
    [InlineData(ToolCallDecision.None, "unknown")]
    [InlineData(ToolCallDecision.AllowedOnce, "allowed once · unknown")]
    [InlineData(ToolCallDecision.AllowedForThread, "allowed for this thread · unknown")]
    public void A_command_whose_end_couldnt_be_read_is_unknown_in_warn(ToolCallDecision decision, string word)
    {
        ToolCallRow row = Unknown(decision, (_, show) => show(new OpenedOutput([new OutputLine("built")])));
        (row.StatusText, row.StatusColourRole).ShouldBe((word, "Color.Warn"));

        row.ToggleCommand.Execute(null);

        (row.OpenReason, row.OutputRows[0].Text).ShouldBe((null, "built"));
        row.OutputHeight.ShouldBeGreaterThan(0);
        row.AccessibleName.ShouldEndWith(", output shown");
    }

    [Fact]
    public void A_request_that_couldnt_be_saved_stays_denied()
    {
        ToolCallRow row = Refused(new WhyLines("Saffron couldn't save this request, so it didn't run.", "Ask the agent to try again."), ToolCallStatus.Denied);

        (row.StatusText, row.StatusColourRole, row.WhySecond).ShouldBe(("denied", "Color.Warn", "Ask the agent to try again."));
    }

    [Fact]
    public void A_view_given_another_row_has_nothing_of_the_refusal_left()
    {
        ToolCallRow opened = Refused();
        opened.ToggleCommand.Execute(null);
        View view = Bound(opened);

        view.BindingContext = new ToolCallRow(new ToolCallItem(2, "Bash", ToolKind.Command, "npm test", ToolCallStatus.Failed, "one\ntwo"), GroupPosition.Only);

        ((IDrawsSelection)view).Texts.Select(text => text.Label.Text).ShouldBe(["Bash", "npm test", "failed", "one", "two"], ignoreOrder: false);
        view.HeightRequest.ShouldBe(((ToolCallRow)view.BindingContext).Height);
    }

    /// <summary>D-1, DQ-226: the box's own ground and size, and the foot out of what scrolls, so no line of output can pass for it.</summary>
    [Fact]
    public void The_opened_output_has_a_ground_of_its_own_and_a_foot_when_the_end_wasnt_kept()
    {
        OutputLine[] lines = [new("The rest of the output wasn't kept.")];
        ToolCallRow row = new(new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null), GroupPosition.Only, (_, show) => show(new OpenedOutput(lines) { IsCut = true }));
        View view = Bound(row);

        row.ToggleCommand.Execute(null);

        Border box = Find<Border>(view, TranscriptRowTemplate.ToolOutputId);
        ((Microsoft.Maui.Controls.Shapes.RoundRectangle)box.StrokeShape!).CornerRadius.TopLeft.ShouldBe(8);
        (box.StrokeThickness, box.Margin).ShouldBe((1d, new Microsoft.Maui.Thickness(52, 7, 0, 6)));
        Find<Border>(view, TranscriptRowTemplate.ToolOutputFootId).IsVisible.ShouldBeTrue();
        row.OutputRows.Count.ShouldBe(1);
        row.OutputHeight.ShouldBe(13 + 18 + 17 + 30.2, 0.001);
        RowText text = row.TextAt(700)!;
        text.Parts[^1].ShouldSatisfyAllConditions(foot => foot.Id.ShouldBe(CallTexts.Foot), foot => foot.IsLiteral.ShouldBeFalse(), foot => foot.Text.ShouldBe("The rest of the output wasn't kept."));
        text.Parts.Count(part => part.Text == "The rest of the output wasn't kept.").ShouldBe(2);
    }

    [Fact]
    public void An_output_kept_whole_has_no_foot()
    {
        ToolCallRow row = new(
            new ToolCallItem(1, "run", ToolKind.Command, "npm test", ToolCallStatus.Succeeded, null), GroupPosition.Only, (_, show) => show(new OpenedOutput([new OutputLine("ok")])));
        View view = Bound(row);

        row.ToggleCommand.Execute(null);

        (row.HasFoot, Find<Border>(view, TranscriptRowTemplate.ToolOutputFootId).IsVisible, row.TextAt(700)!.Find(CallTexts.Foot)).ShouldBe((false, false, null));
    }

    /// <summary>D-1, DQ-276: in words, in the second ink; the filter as it was sent stays in the tooltip and the accessible name.</summary>
    [Theory]
    [InlineData(true, " in *", "alpha in * · not in .git")]
    [InlineData(false, " in *.cs", "alpha in *.cs")]
    [InlineData(false, " in * !.git", "alpha in * !.git")]
    public void A_search_says_in_words_that_it_left_git_folders_out(bool leaves, string filter, string shown)
    {
        ToolCallRow row = new(
            new ToolCallItem(1, "Grep", ToolKind.File, "alpha in * !.git", ToolCallStatus.Succeeded, null) { Search = new SearchShown("alpha", filter, leaves) }, GroupPosition.Only);
        View view = Bound(row);

        SelectableLabel target = Target(view);
        target.FormattedText!.Spans.Select(span => span.Text).ShouldBe(["alpha", shown["alpha".Length..]]);
        ToolTipProperties.GetText(target).ShouldBe("alpha in * !.git");
        row.AccessibleName.ShouldBe("Grep alpha in * !.git, done");
        row.TextAt(900)!.Find(CallTexts.Target)!.Text.ShouldBe(shown);
    }

    /// <summary>D-1, DQ-233: "Refused:" in warn and its names not; what was reached in one ink.</summary>
    [Fact]
    public void Only_the_word_refused_is_in_warn()
    {
        RegistryUse use = new(["pypi.org"], 0, ["telemetry.example.com"], 0);
        View view = Bound(new ToolCallRow(new ToolCallItem(1, "run", ToolKind.Command, "npm ci", ToolCallStatus.Succeeded, null, Registries: use), GroupPosition.Only));

        Find<Label>(view, TranscriptRowTemplate.ToolReachedId).ShouldSatisfyAllConditions(line => line.Text.ShouldBe("Reached: pypi.org"), line => line.FormattedText.ShouldBeNull());
        Find<Label>(view, TranscriptRowTemplate.ToolRefusedId).FormattedText!.Spans.Select(span => span.Text).ShouldBe(["Refused:", " telemetry.example.com"]);
    }

    /// <summary>DQ-230.</summary>
    [Fact]
    public void A_projects_command_allowed_for_the_thread_says_so_as_any_other_does() =>
        RunSentences.ToolStatus(ToolCallStatus.Succeeded, ToolCallDecision.AllowedForThread).ShouldBe("allowed for this thread · done");

    /// <summary>D-7, DQ-239: no number; what it found, quiet when the workflow can go on without, in danger when it can't.</summary>
    [Theory]
    [InlineData(3, StepOutcome.HandedOff, "Found 3", "Color.Ok", "")]
    [InlineData(0, StepOutcome.HandedOff, "Nothing found", "Color.TextSecondary", "No build or test command was found. The workflow goes on without a check.")]
    [InlineData(0, StepOutcome.Failed, "Nothing found", "Color.Danger", "This workflow needs a check, and none was found. Add one in Settings › Projects, then start a new thread.")]
    public void The_search_for_the_projects_commands_says_what_it_found(int found, StepOutcome outcome, string word, string colour, string note)
    {
        StepHeaderRow row = new(new StepHeaderItem(1, 1, "command-finder", "command-finder", "haiku", StepOutcome.None) { Search = new CommandSearch(null) });
        (row.StepLabel, row.Agent, row.HasModel, row.HasOutcome, row.Note).ShouldBe(("SAFFRON", "Find this project's commands", false, false, string.Empty));

        row.Update(new StepHeaderItem(1, 1, "command-finder", "command-finder", "haiku", outcome) { Search = new CommandSearch(found) }).ShouldBeTrue();

        (row.OutcomeWord, row.OutcomeColourRole, row.Mark, row.Note).ShouldBe((word, colour, StatusMarkKind.None, note));
        row.AccessibleName.ShouldBe("Saffron, Find this project's commands, " + word + (note.Length > 0 ? ", " + note : string.Empty));
        Label shown = Find<Label>(Bound(row), TranscriptRowTemplate.StepNoteId);
        (shown.Text, shown.IsVisible).ShouldBe((note, note.Length > 0));
    }

    /// <summary>One that gave no answer ends as any step does.</summary>
    [Fact]
    public void A_search_that_failed_says_only_that()
    {
        StepHeaderRow row = new(new StepHeaderItem(1, 1, "command-finder", "command-finder", "haiku", StepOutcome.Failed) { Search = new CommandSearch(null) });

        (row.OutcomeWord, row.OutcomeColourRole, row.Mark, row.Note).ShouldBe(("Failed", "Color.Danger", StatusMarkKind.Stopped, string.Empty));
    }

    private static SelectableLabel Target(View view) => ((IDrawsSelection)view).Texts.Single(text => text.Part == CallTexts.Target).Label;

    private static (string Text, bool IsShown) SelectableText(View view, string id)
    {
        Label label = Find<Label>(view, id);
        return (label.Text, label.IsVisible);
    }
}
