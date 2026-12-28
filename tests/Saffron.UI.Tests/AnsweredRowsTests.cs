using Saffron.Contracts.Threads;
using Saffron.UI.Selecting;
using Saffron.UI.Tests.Selecting;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0046, AC-10 and AC-13 to AC-17 as they are read: a command's row while a model decides and after, and the lines a card has when it is the user's all the same.</summary>
public sealed class AnsweredRowsTests
{
    private const string Hidden = "\\u{202E}";

    private static ToolCallItem Item(ToolCallStatus status, CheckerNote? note, string? tail = null) =>
        new(4, "Bash", ToolKind.Command, "npm install", status, tail) { Run = new CommandRun("npm install", CommandState.Exited, 0, CommandActor.Agent, null), Checker = note };

    private static ToolCallRow Row(ToolCallStatus status, CheckerNote? note, string? tail = null) => new(Item(status, note, tail), GroupPosition.Only);

    private static ApprovalCardRow Card(CheckerCardNote? note) => SaidRows.Approval(SaidRows.Command(50) with { Checker = note });

    [Fact]
    public void While_it_decides_the_row_works_and_says_so()
    {
        ToolCallRow row = Row(ToolCallStatus.Running, new CheckerNote(CheckerDecision.Deciding));

        (row.StatusText, row.StatusMark, row.AnswerLine, row.IsMeasured).ShouldBe(("deciding for you", ToolStatusMark.Working, string.Empty, false));
        row.AccessibleName.ShouldBe("Bash npm install, deciding for you");
    }

    [Fact]
    public void An_allowed_command_says_why_and_which_sites_it_could_reach_over_its_output()
    {
        ToolCallRow row = Row(ToolCallStatus.Succeeded, new CheckerNote(CheckerDecision.Allowed, "You asked for it.", "example.test, other.test"), "added 3 packages");

        (row.AnswerLine, row.AnswerSites, row.TailText, row.StatusText)
            .ShouldBe(("Allowed for you: You asked for it.", "Sites it could reach: example.test, other.test", "added 3 packages", "done"));
        row.IsMeasured.ShouldBeTrue();
        row.AccessibleName.ShouldBe("Bash npm install, done, Allowed for you: You asked for it., Sites it could reach: example.test, other.test");
    }

    /// <summary>DQ-462 takes the output's own lines from an open row, which has them under it; who answered, why and the sites are nowhere else.</summary>
    [Fact]
    public void An_open_row_keeps_what_is_said_of_the_answer()
    {
        CheckerNote note = new(CheckerDecision.Allowed, "added 3 packages", "example.test");
        ToolCallRow row = new(Item(ToolCallStatus.Succeeded, note, "added 3 packages"), GroupPosition.Only, (_, show) => show(ToolCallRow.Kept(new ToolOutput(["added 3 packages"], Truncated: false))));

        row.ToggleCommand.Execute(null);

        (row.TailText, row.AnswerLine, row.AnswerSites, row.StatusText).ShouldBe((string.Empty, "Allowed for you: added 3 packages", "Sites it could reach: example.test", "done"));
    }

    [Fact]
    public void The_sites_are_besides_the_registries_when_the_run_had_them()
    {
        ToolCallRow row = Row(ToolCallStatus.Succeeded, new CheckerNote(CheckerDecision.Allowed, "You asked for it.", "example.test") { Registries = true });

        row.AnswerSites.ShouldBe("Sites it could reach, besides your package registries: example.test");
    }

    [Fact]
    public void A_refused_command_says_why_once()
    {
        ToolCallRow row = Row(ToolCallStatus.Denied, new CheckerNote(CheckerDecision.Refused, "It deletes files."), "Refused for you: It deletes files.");

        (row.AnswerLine, row.HasTail, row.StatusText, row.CanOpen).ShouldBe(("Refused for you: It deletes files.", false, "refused", false));
        row.TextAt(700)!.Parts.Count(part => part.Text.Contains("It deletes files.", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public void A_row_takes_the_answer_in_place_and_asks_to_be_measured_again()
    {
        ToolCallRow row = Row(ToolCallStatus.Running, new CheckerNote(CheckerDecision.Deciding));

        row.Update(Item(ToolCallStatus.Running, new CheckerNote(CheckerDecision.Allowed, "You asked for it."))).ShouldBeTrue();

        (row.StatusText, row.AnswerLine).ShouldBe(("running", "Allowed for you: You asked for it."));
    }

    [Fact]
    public void A_command_nobody_answered_for_the_user_is_as_it_was()
    {
        ToolCallRow row = Row(ToolCallStatus.Succeeded, null, "one");

        (row.AnswerLine, row.AnswerSites, row.AnswerHeight, row.IsMeasured).ShouldBe((string.Empty, string.Empty, 0d, false));
        Card(null).AnswerSentence.ShouldBeEmpty();
        Card(null).Refusals.ShouldBeEmpty();
    }

    /// <summary>The words are a model's, so what looks like a code in them is Saffron's.</summary>
    [Fact]
    public void The_models_words_may_hold_codes()
    {
        RowText row = Row(ToolCallStatus.Denied, new CheckerNote(CheckerDecision.Refused, "a " + Hidden)).TextAt(700)!;
        RowText card = Card(new CheckerCardNote(CheckerCardReason.LeftToYou, "b " + Hidden, [new CheckerRefusal("c " + Hidden, "d " + Hidden)])).TextAt(700);

        RowPart[] parts = [.. row.Parts.Concat(card.Parts).Where(part => part.Text.Contains(Hidden, StringComparison.Ordinal))];
        parts.Length.ShouldBe(4);
        parts.ShouldAllBe(part => part.MayHoldCodes);
    }

    [Theory]
    [InlineData(CheckerCardReason.CouldNotAnswer, "No answer came that Saffron could use, so this one is yours to answer.")]
    [InlineData(CheckerCardReason.Declined, "The provider declined to judge this command. Look at it closely: it may send something out.")]
    [InlineData(CheckerCardReason.LeftToYou, "The model that answers for you left this one to you.")]
    [InlineData(CheckerCardReason.RefusedOften, "Several commands were refused for you, so this one is yours to answer.")]
    [InlineData(CheckerCardReason.AnsweredMany, "Many requests were answered for you since you last answered one, so this one is yours.")]
    [InlineData(CheckerCardReason.ConfirmModel, "model-2 would answer for you now, but needs your yes in this thread first: the model, or what Saffron knows of it, has changed. To let it, press “Asks you · needs your yes” under the message box.")]
    [InlineData(CheckerCardReason.ModelFailed, "model-2 failed Saffron's test, so it doesn't answer for you.")]
    [InlineData(
        CheckerCardReason.NoProxy, "This one is yours to answer: Saffron can't limit a command to the sites it names on this computer right now. Allow with network gives it the whole network.")]
    [InlineData(CheckerCardReason.YouRefused, "You refused this command before, or ran it without the network it asked for, so you are asked again.")]
    [InlineData(CheckerCardReason.YouRefusedNetwork, "You refused a command the network before, so you are asked again.")]
    public void A_card_says_why_it_is_the_users(CheckerCardReason why, string said)
    {
        Card(new CheckerCardNote(why, null, []) { Model = "model-2" }).AnswerSentence.ShouldBe(said);
    }

    [Fact]
    public void Without_a_name_the_card_says_a_model() =>
        Card(new CheckerCardNote(CheckerCardReason.ConfirmModel, null, [])).AnswerSentence.ShouldBe(
            "A model would answer for you now, but it needs your yes in this thread first: the model, or what Saffron knows of it, has changed. To let it, press “Asks you · needs your yes” under the message box.");

    [Fact]
    public void Every_reason_has_words_of_its_own()
    {
        string[] said = [.. Enum.GetValues<CheckerCardReason>().Select(why => Card(new CheckerCardNote(why, null, [])).AnswerSentence)];

        said.ShouldAllBe(sentence => sentence.Length > 0);
        said.ShouldBeUnique();
    }

    [Fact]
    public void A_card_marks_the_models_words_as_its_and_lists_what_was_refused()
    {
        ApprovalCardRow row = Card(new CheckerCardNote(CheckerCardReason.RefusedStep, "It publishes.", [new CheckerRefusal("rm a", "Not asked for."), new CheckerRefusal(new string('x', 300), "Too much.")]));

        row.AnswerReason.ShouldBe("The model says: It publishes.");
        row.Refusals.Select(refused => refused.Reason).ShouldBe(["Not asked for.", "Too much."]);
        row.Refusals[1].Command.Length.ShouldBeLessThan(300);
        Card(new CheckerCardNote(CheckerCardReason.YouRefused, null, [new CheckerRefusal("rm a", "No.")])).Refusals.ShouldBeEmpty();
    }

    /// <summary>Infosec M-4 of feature 0044: what is new on a card has to be seen before it can be allowed.</summary>
    [Fact]
    public void Another_note_makes_another_card_to_look_at()
    {
        ApprovalCard card = SaidRows.Command(50);

        string[] contents =
        [
            ApprovalCardRow.ContentOf(card),
            ApprovalCardRow.ContentOf(card with { Checker = new CheckerCardNote(CheckerCardReason.LeftToYou, "a", []) }),
            ApprovalCardRow.ContentOf(card with { Checker = new CheckerCardNote(CheckerCardReason.LeftToYou, "b", []) }),
            ApprovalCardRow.ContentOf(card with { Checker = new CheckerCardNote(CheckerCardReason.LeftToYou, "b", [new CheckerRefusal("c", "d")]) }),
        ];

        contents.ShouldBeUnique();
    }
}
