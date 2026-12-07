using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class ComposerViewModelTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.Providers)!);
    private readonly List<string> _submitted = [];

    public void Dispose() => _harness.Dispose();

    private ComposerViewModel Create(ComposerForm form) => new(form, _harness.Providers, text =>
    {
        _submitted.Add(text);
        return Task.CompletedTask;
    }, () => { });

    public static TheoryData<SendBlock, string, bool> Blocks => new()
    {
        { SendBlock.CredentialMissing, "Add your Claude token in Settings to start a thread.", true },
        { SendBlock.CredentialRejected, "Anthropic didn't accept your Claude token.", true },
        { SendBlock.SecretStoreUnavailable, "Saffron can't reach your keychain.", true },
        { SendBlock.SecretStoreLocked, "Your keychain is locked.", true },
        { SendBlock.RuntimeMissing, "Claude Code isn't installed, or isn't on your PATH.", true },
        { SendBlock.ThreadBusy, "", false },
    };

    [Theory]
    [MemberData(nameof(Blocks))]
    public void A_blocked_composer_cannot_send_and_says_why(SendBlock block, string sentence, bool offersProviders)
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);
        _harness.Ui.Post(() => composer.Text = "hello");

        composer.Apply(new ComposerState(block, []));

        composer.CanSubmit.ShouldBeFalse();
        composer.SubmitCommand.CanExecute(null).ShouldBeFalse();
        composer.BlockSentence.ShouldBe(sentence);
        composer.OffersProviders.ShouldBe(offersProviders);
    }

    [Fact]
    public async Task A_blocked_composer_submits_nothing()
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);
        _harness.Ui.Post(() => composer.Text = "hello");
        composer.Apply(new ComposerState(SendBlock.CredentialMissing, []));

        await _harness.Ui.RunAsync(() => composer.SubmitAsync());
        composer.HandleKey(ComposerViewModel.Enter);

        _submitted.ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_or_blank_text_cannot_be_sent()
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);

        composer.CanSubmit.ShouldBeFalse();
        _harness.Ui.Post(() => composer.Text = "  \n ");
        composer.CanSubmit.ShouldBeFalse();
        _harness.Ui.Post(() => composer.Text = "x");
        composer.CanSubmit.ShouldBeTrue();
    }

    [Fact]
    public void In_a_reply_enter_sends_and_shift_enter_is_left_to_insert_a_line()
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);
        _harness.Ui.Post(() => composer.Text = "hello");

        composer.HandleKey(new KeyChord(KeyModifiers.Shift, KeyNames.Enter)).ShouldBeFalse();
        _submitted.ShouldBeEmpty();
        composer.HandleKey(ComposerViewModel.Enter).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Fact]
    public void In_a_new_thread_enter_starts_and_shift_enter_is_left_to_insert_a_line()
    {
        ComposerViewModel composer = Create(ComposerForm.NewThread);
        _harness.Ui.Post(() => composer.Text = "hello");

        composer.HandleKey(new KeyChord(KeyModifiers.Shift, KeyNames.Enter)).ShouldBeFalse();
        _submitted.ShouldBeEmpty();
        composer.HandleKey(ComposerViewModel.Enter).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Theory]
    [InlineData(ComposerForm.NewThread)]
    [InlineData(ComposerForm.Reply)]
    public void The_primary_modifier_with_enter_also_sends_in_both_forms(ComposerForm form)
    {
        ComposerViewModel composer = Create(form);
        _harness.Ui.Post(() => composer.Text = "hello");

        composer.HandleKey(ComposerViewModel.PrimaryEnter).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Fact]
    public void Only_the_new_thread_form_draws_a_key_cap()
    {
        Create(ComposerForm.NewThread).ShowsKeyCap.ShouldBeTrue();
        Create(ComposerForm.Reply).ShowsKeyCap.ShouldBeFalse();
    }

    [Theory]
    [InlineData(ComposerForm.NewThread, "What should the agent do?")]
    [InlineData(ComposerForm.Reply, "Reply to the agent")]
    public void The_placeholders_are_the_designers(ComposerForm form, string placeholder)
    {
        Create(form).Placeholder.ShouldBe(placeholder);
    }

    [Fact]
    public void Chips_are_whatever_the_engine_sent()
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);
        ComposerChip chip = new("model", "sonnet", IsLiteral: true, HasMenu: true);

        composer.Apply(new ComposerState(SendBlock.None, [chip]));

        composer.Chips.ShouldBe([new ComposerChipView("model", "sonnet", IsLiteral: true, HasMenu: true)]);
        composer.Chips[0].IsStatic.ShouldBeFalse();
    }

    [Fact]
    public void A_chip_with_one_choice_is_static_and_no_workflow_reads_single_agent()
    {
        // DQ-20: the agent chip with nothing to choose is the workflow chip saying there is none.
        ComposerViewModel composer = Create(ComposerForm.NewThread);

        composer.Apply(new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: false), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: false)]));

        composer.Chips.Select(chip => (chip.Label, chip.IsStatic, chip.DesignId)).ShouldBe([("Single agent", true, "span:Single agent"), ("sonnet", true, "span:sonnet")]);
    }

    [Fact]
    public void The_permissions_chip_says_what_the_agent_asks_before()
    {
        ComposerViewModel composer = Create(ComposerForm.NewThread);

        composer.Apply(new ComposerState(SendBlock.None, [new ComposerChip("permissions", "ask-before-commands", IsLiteral: false, HasMenu: false)]));

        composer.Chips.ShouldHaveSingleItem().Label.ShouldBe("Ask before commands");
    }

    [Fact]
    public void With_no_credential_the_new_thread_form_shows_the_first_run_card_over_a_disabled_composer()
    {
        // DQ-15 (FirstRun.dc.html): the account's word comes from the adapter, through the provider card.
        ComposerViewModel composer = Create(ComposerForm.NewThread);

        composer.Apply(new ComposerState(SendBlock.CredentialMissing, []));

        (composer.ShowsFirstRunCard, composer.IsComposerEnabled, composer.HasBlockSentence).ShouldBe((true, false, false));
        composer.FirstRunTitle.ShouldBe("Connect Claude to start");
        composer.FirstRunSentence.ShouldBe("Saffron runs Claude Code with your Claude token. Add it on Providers.");
    }

    [Fact]
    public void A_reply_with_no_credential_keeps_the_line_above_it()
    {
        ComposerViewModel composer = Create(ComposerForm.Reply);

        composer.Apply(new ComposerState(SendBlock.CredentialMissing, []));

        (composer.ShowsFirstRunCard, composer.IsComposerEnabled, composer.HasBlockSentence).ShouldBe((false, true, true));
    }

    [Fact]
    public void A_locked_input_with_a_spinner_names_the_wait_and_cannot_send()
    {
        // DQ-54: while a worktree is made the text stays, read-only, and Start thread spins.
        ComposerViewModel composer = Create(ComposerForm.NewThread);
        _harness.Ui.Post(() => composer.Text = "hello");

        composer.ShowProgress(PlaceSentences.MakingWorktreeName);

        (composer.IsInputLocked, composer.ShowsSpinner, composer.SubmitLabel, composer.CanSubmit).ShouldBe((true, true, "Making a worktree", false));
        composer.ShowProgress(null);
        (composer.IsInputLocked, composer.ShowsSpinner, composer.SubmitLabel, composer.CanSubmit).ShouldBe((false, false, "Start thread", true));
    }
}

public sealed class NewThreadViewModelTests : IDisposable
{
    private static readonly ScratchpadSource Source = new();

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private NewThreadViewModel Create() => new(_harness.Services, _harness.World.Workspace, Source);

    private static NewThreadState State(string draft = "", int others = 0, SendBlock block = SendBlock.None) =>
        new(Source, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), draft, new ComposerState(block, []), others);

    [Fact]
    public void The_stored_draft_fills_the_form_once_and_later_states_do_not_overwrite_what_is_typed()
    {
        using NewThreadViewModel form = Create();

        form.Apply(State(draft: "half written"));
        _harness.Ui.Post(() => form.Composer.Text = "half written, then more");
        form.Apply(State(draft: "half written", others: 1));

        form.Composer.Text.ShouldBe("half written, then more");
        form.RunsLine.ShouldBe("Runs now. One other thread is working.");
        form.LocationLabel.ShouldBe("Scratchpad");
    }

    [Fact]
    public async Task Loading_the_stored_draft_does_not_save_it_back()
    {
        using NewThreadViewModel form = Create();

        form.Apply(State(draft: "half written"));
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        await form.DraftSave;

        _harness.World.Workspace.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_draft_is_saved_once_typing_has_paused_and_not_on_every_change()
    {
        using NewThreadViewModel form = Create();
        form.Apply(State());

        _harness.Ui.Post(() => form.Composer.Text = "a");
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _harness.Ui.Post(() => form.Composer.Text = "ab");
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _harness.Ui.Post(() => form.Composer.Text = "abc");
        _harness.World.Workspace.Drafts.ShouldBeEmpty();
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await form.DraftSave;

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "abc")]);
    }

    [Fact]
    public async Task Leaving_the_form_saves_a_pending_draft_at_once()
    {
        NewThreadViewModel form = Create();
        form.Apply(State());
        _harness.Ui.Post(() => form.Composer.Text = "do not lose me");

        form.Dispose();
        await form.DraftSave;

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "do not lose me")]);
    }

    [Fact]
    public async Task Starting_creates_the_thread_and_empties_the_form_and_leaves_selecting_and_the_draft_to_the_engine()
    {
        using NewThreadViewModel form = Create();
        form.Apply(State());
        _harness.Ui.Post(() => form.Composer.Text = "Compare embedding models");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "Compare embedding models")]);
        _harness.World.Workspace.Snapshot.Selection.ShouldBeOfType<ThreadSelected>();
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBe(string.Empty);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        await form.DraftSave;

        // The engine selects the thread and clears the draft: the form asks for neither, and saves no draft late.
        _harness.World.Workspace.Selections.ShouldBeEmpty();
        _harness.World.Workspace.Drafts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(SendBlock.CredentialRejected)]
    [InlineData(SendBlock.RuntimeMissing)]
    [InlineData(SendBlock.SecretStoreUnavailable)]
    public async Task A_refused_start_creates_nothing_keeps_the_text_and_blocks_the_composer(SendBlock reason)
    {
        _harness.World.Threads.StartBlock = reason;
        using NewThreadViewModel form = Create();
        form.Apply(State());
        _harness.Ui.Post(() => form.Composer.Text = "keep me");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Block == reason);

        form.Composer.Text.ShouldBe("keep me");
        form.Composer.HasBlockSentence.ShouldBeTrue();
        _harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_form_follows_the_service_while_it_is_open()
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Activate());
        await _harness.Ui.Until(() => form.LocationLabel == "Scratchpad");

        _harness.World.Workspace.SetNewThread(State(block: SendBlock.CredentialMissing));
        await _harness.Ui.Until(() => form.Composer.Block == SendBlock.CredentialMissing);

        form.Composer.CanSubmit.ShouldBeFalse();
    }
}
