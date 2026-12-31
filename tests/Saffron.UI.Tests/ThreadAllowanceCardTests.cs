using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0031, AC-3, AC-4 and AC-6 (view-model parts): the card's "Allow for this thread" with the allowance it gives, the
/// row of a command run under one, and the thread's allowances under the permission chip's list, each with Remove.
/// </summary>
public sealed class ThreadAllowanceCardTests : IDisposable
{
    private readonly Saffron.UI.Tests.Support.Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static ApprovalCard Card(ApprovalOfferKind offer, ThreadAllowance? allowance) =>
        new(5, CallSeq: 4, "Bash", ToolKind.Command, "grep -rn X src | head -20", null, "Every command asks first in this thread.", offer, OfferLabel: null, 0, Allowance: allowance);

    private static ApprovalCardRow Row(ApprovalCard card, List<ApprovalAnswer>? answers = null) =>
        new(card, (_, answer) =>
        {
            answers?.Add(answer);
            return Task.CompletedTask;
        },
        new TestKeyboard());

    // AC-3

    [Fact]
    public void A_command_that_is_not_plain_offers_allow_for_this_thread_in_place_of_always_allow()
    {
        Row(Card(ApprovalOfferKind.None, ThreadAllowance.Reading)).ButtonLabels.ShouldBe(["Allow once", "Allow for this thread", "Deny"]);
    }

    [Fact]
    public void A_plain_command_offers_both_always_allow_and_allow_for_this_thread()
    {
        Row(Card(ApprovalOfferKind.Exact, ThreadAllowance.Reading)).ButtonLabels.ShouldBe(["Allow once", "Always allow this exact command", "Allow for this thread", "Deny"]);
    }

    [Theory]
    [InlineData(ThreadAllowance.Reading, "Allows reading commands for the rest of this thread")]
    [InlineData(ThreadAllowance.BuildsAndTests, "Allows builds, tests and reading for the rest of this thread")]
    public void The_card_says_which_allowance_it_gives(ThreadAllowance allowance, string sentence)
    {
        ApprovalCardRow row = Row(Card(ApprovalOfferKind.None, allowance));

        (row.OffersAllowance, row.AllowanceSentence).ShouldBe((true, sentence));
    }

    [Fact]
    public void A_card_with_no_allowance_is_as_before()
    {
        ApprovalCardRow row = Row(Card(ApprovalOfferKind.None, null));

        (row.OffersAllowance, row.AllowanceSentence, row.AllowForThreadCommand.CanExecute(null)).ShouldBe((false, string.Empty, false));
        row.ButtonLabels.ShouldBe(["Allow once", "Deny"]);
    }

    [Fact]
    public void A_project_commands_card_is_unchanged()
    {
        Row(Card(ApprovalOfferKind.ForThread, null)).ButtonLabels.ShouldBe(["Allow once", "Allow for this thread", "Deny"]);
    }

    [Fact]
    public async Task Pressing_allow_for_this_thread_answers_allow_for_thread()
    {
        List<ApprovalAnswer> answers = [];
        ApprovalCardRow row = Row(Card(ApprovalOfferKind.Exact, ThreadAllowance.BuildsAndTests), answers);

        await row.AllowForThreadCommand.ExecuteAsync(null);

        (answers.Single(), row.IsPending).ShouldBe((ApprovalAnswer.AllowForThread, false));
    }

    // AC-4

    [Fact]
    public void A_command_run_under_an_allowance_reads_allowed_for_this_thread()
    {
        RunSentences.ToolStatus(ToolCallStatus.Succeeded, ToolCallDecision.AllowedByThreadAllowance).ShouldBe("allowed for this thread · done");
    }

    /// <summary>Feature 0056, AC-11: nobody allowed it, so the row doesn't say that anybody did.</summary>
    [Fact]
    public void A_command_nobody_was_asked_about_says_that_it_ran_without_asking()
    {
        RunSentences.ToolStatus(ToolCallStatus.Succeeded, ToolCallDecision.RanUnasked).ShouldBe("ran without asking · done");
        RunSentences.ToolStatus(ToolCallStatus.Failed, ToolCallDecision.RanUnasked).ShouldBe("ran without asking · failed");

        // It hasn't run yet.
        RunSentences.ToolStatus(ToolCallStatus.Running, ToolCallDecision.RanUnasked).ShouldBe("without asking · running");
    }

    // AC-6

    [Fact]
    public void With_no_allowance_the_permission_chip_stays_static()
    {
        ComposerViewModel composer = Composer();
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]));

        composer.Chips.Single().HasMenu.ShouldBeFalse();
    }

    [Fact]
    public void A_held_allowance_gives_the_permission_chip_a_list_naming_it_with_remove()
    {
        ComposerViewModel composer = Composer();
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]) { Allowances = [ThreadAllowance.Reading, ThreadAllowance.BuildsAndTests] });
        composer.Chips.Single().Command!.Execute(null);

        composer.IsAllowanceListOpen.ShouldBeTrue();
        composer.AllowanceList.Shown.Select(item => item.IsSection ? "#" + item.Label : item.Label + "/" + item.Trailing)
            .ShouldBe(["#Allowed for this thread", "Reading/Remove", "Builds and tests/Remove"]);
        composer.AllowanceSummary.ShouldBe("Allowed for this thread: Reading · Builds and tests");
    }

    [Fact]
    public async Task Remove_withdraws_that_allowance_through_the_thread()
    {
        ThreadId id = new("t1");
        ThreadHeader header = new(id, "Look", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false);
        ComposerState held = new(SendBlock.None, [PermissionChip]) { Allowances = [ThreadAllowance.Reading, ThreadAllowance.BuildsAndTests] };
        _harness.World.Threads.AddThread(header, [], held);
        ThreadViewModel thread = _harness.Ui.Run(() => new ThreadViewModel(_harness.Services, id));
        _harness.Ui.Run(() =>
        {
            thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, [], 1, HasOlder: false, held, Approval: null))]));
            thread.Composer.Chips.Single().Command!.Execute(null);
            return true;
        });

        CommunityToolkit.Mvvm.Input.IAsyncRelayCommand remove = _harness.Ui.Run(() =>
            (CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)thread.Composer.AllowanceList.Shown.Single(item => item.Label == "Builds and tests").Command!);
        await _harness.Ui.RunAsync(() => remove.ExecuteAsync(null));

        _harness.World.Threads.Withdrawn.ShouldBe([(id, ThreadAllowance.BuildsAndTests)]);
        _harness.Ui.Run(() => thread.Composer.IsAllowanceListOpen).ShouldBeFalse();
    }

    [Fact]
    public void The_list_closes_when_the_last_allowance_goes()
    {
        ComposerViewModel composer = Composer();
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]) { Allowances = [ThreadAllowance.Reading] });
        composer.Chips.Single().Command!.Execute(null);

        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]));

        (composer.IsAllowanceListOpen, composer.Chips.Single().HasMenu).ShouldBe((false, false));
    }

    // Round 2 (infosec L-4): the card names the folder the command starts in when it is not the working folder.
    [Fact]
    public void A_card_names_the_folder_the_command_starts_in()
    {
        Row(Card(ApprovalOfferKind.None, null) with { StartFolder = "tests/fixtures" }).StartFolderLine.ShouldBe("Starts in tests/fixtures");
    }

    [Fact]
    public void A_card_for_a_command_in_the_working_folder_names_no_folder()
    {
        Row(Card(ApprovalOfferKind.None, null)).StartFolderLine.ShouldBe(string.Empty);
    }

    // Round 2 (infosec L-6): a withdrawal that was not saved is shown in the chip's list, with Try again.
    [Fact]
    public void A_withdrawal_that_was_not_saved_is_listed_with_try_again()
    {
        ComposerViewModel composer = Composer();
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]) { AllowancesNotSaved = [ThreadAllowance.Reading] });
        composer.Chips.Single().Command!.Execute(null);

        composer.AllowanceList.Shown.Select(item => item.IsSection ? "#" + item.Label : item.Label + "/" + item.Trailing)
            .ShouldBe(["#Removal not saved", "Reading/Try again"]);
    }

    [Fact]
    public async Task Try_again_withdraws_that_allowance_again()
    {
        List<ThreadAllowance> withdrawn = [];
        ComposerViewModel composer = Composer();
        composer.WithdrawAllowance = allowance =>
        {
            withdrawn.Add(allowance);
            return Task.CompletedTask;
        };
        composer.Apply(new ComposerState(SendBlock.None, [PermissionChip]) { Allowances = [ThreadAllowance.BuildsAndTests], AllowancesNotSaved = [ThreadAllowance.Reading] });
        composer.Chips.Single().Command!.Execute(null);

        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)composer.AllowanceList.Shown.Single(item => item.Trailing == "Try again").Command!).ExecuteAsync(null);

        withdrawn.ShouldBe([ThreadAllowance.Reading]);
    }

    private static readonly ComposerChip PermissionChip = new(ComposerChipIds.Permissions, PermissionModes.AskBeforeCommands, IsLiteral: false, HasMenu: false);

    private ComposerViewModel Composer() => new(ComposerForm.Reply, _harness.Providers, _ => Task.CompletedTask, () => { });
}
