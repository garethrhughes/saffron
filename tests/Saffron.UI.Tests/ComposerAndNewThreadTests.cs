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
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));
        _harness.Ui.Post(() => composer.Text = "hello");

        _harness.Ui.Post(() => composer.Apply(new ComposerState(block, [])));

        _harness.Ui.Run(() => composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Run(() => composer.SubmitCommand.CanExecute(null)).ShouldBeFalse();
        _harness.Ui.Run(() => composer.BlockSentence).ShouldBe(sentence);
        _harness.Ui.Run(() => composer.OffersProviders).ShouldBe(offersProviders);
    }

    [Fact]
    public async Task A_blocked_composer_submits_nothing()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));
        _harness.Ui.Post(() => composer.Text = "hello");
        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.CredentialMissing, [])));

        await _harness.Ui.RunAsync(() => composer.SubmitAsync());
        _harness.Ui.Post(() => composer.HandleKey(ComposerViewModel.Enter));

        _submitted.ShouldBeEmpty();
    }

    [Fact]
    public void An_empty_or_blank_text_cannot_be_sent()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));

        _harness.Ui.Run(() => composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Post(() => composer.Text = "  \n ");
        _harness.Ui.Run(() => composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Post(() => composer.Text = "x");
        _harness.Ui.Run(() => composer.CanSubmit).ShouldBeTrue();
    }

    [Fact]
    public void In_a_reply_enter_sends_and_shift_enter_is_left_to_insert_a_line()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));
        _harness.Ui.Post(() => composer.Text = "hello");

        _harness.Ui.Run(() => composer.HandleKey(new KeyChord(KeyModifiers.Shift, KeyNames.Enter))).ShouldBeFalse();
        _submitted.ShouldBeEmpty();
        _harness.Ui.Run(() => composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Fact]
    public void In_a_new_thread_enter_starts_and_shift_enter_is_left_to_insert_a_line()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.NewThread));
        _harness.Ui.Post(() => composer.Text = "hello");

        _harness.Ui.Run(() => composer.HandleKey(new KeyChord(KeyModifiers.Shift, KeyNames.Enter))).ShouldBeFalse();
        _submitted.ShouldBeEmpty();
        _harness.Ui.Run(() => composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Theory]
    [InlineData(ComposerForm.NewThread)]
    [InlineData(ComposerForm.Reply)]
    public void The_primary_modifier_with_enter_also_sends_in_both_forms(ComposerForm form)
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(form));
        _harness.Ui.Post(() => composer.Text = "hello");

        _harness.Ui.Run(() => composer.HandleKey(ComposerViewModel.PrimaryEnter)).ShouldBeTrue();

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
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));
        ComposerChip chip = new("model", "sonnet", IsLiteral: true, HasMenu: true);

        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.None, [chip])));

        _harness.Ui.Run(() => composer.Chips.ToList()).ShouldBe([new ComposerChipView("model", "sonnet", IsLiteral: true, HasMenu: true)]);
        _harness.Ui.Run(() => composer.Chips[0].IsStatic).ShouldBeFalse();
    }

    [Fact]
    public void A_chip_with_one_choice_is_static_and_no_workflow_reads_single_agent()
    {
        // DQ-20: the agent chip with nothing to choose is the workflow chip saying there is none.
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.NewThread));

        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.None, [new ComposerChip("agent", "assistant", IsLiteral: false, HasMenu: false), new ComposerChip("model", "sonnet", IsLiteral: true, HasMenu: false)])));

        _harness.Ui.Run(() => composer.Chips.Select(chip => (chip.Label, chip.IsStatic, chip.DesignId)).ToList()).ShouldBe([("Single agent", true, "span:Single agent"), ("sonnet", true, "span:sonnet")]);
    }

    [Fact]
    public void The_permissions_chip_says_what_the_agent_asks_before()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.NewThread));

        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.None, [new ComposerChip("permissions", "ask-before-commands", IsLiteral: false, HasMenu: false)])));

        _harness.Ui.Run(() => composer.Chips.ToList()).ShouldHaveSingleItem().Label.ShouldBe("Ask before commands");
    }

    [Fact]
    public void With_no_credential_the_new_thread_form_shows_the_first_run_card_over_a_disabled_composer()
    {
        // DQ-15 (FirstRun.dc.html): the account's word comes from the adapter, through the provider card.
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.NewThread));

        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.CredentialMissing, [])));

        _harness.Ui.Run(() => (composer.ShowsFirstRunCard, composer.IsComposerEnabled, composer.HasBlockSentence)).ShouldBe((true, false, false));
        _harness.Ui.Run(() => composer.FirstRunTitle).ShouldBe("Connect Claude to start");
        _harness.Ui.Run(() => composer.FirstRunSentence).ShouldBe("Saffron runs Claude Code with your Claude token. Add it on Providers.");
    }

    [Fact]
    public void A_reply_with_no_credential_keeps_the_line_above_it()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.Reply));

        _harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.CredentialMissing, [])));

        _harness.Ui.Run(() => (composer.ShowsFirstRunCard, composer.IsComposerEnabled, composer.HasBlockSentence)).ShouldBe((false, true, true));
    }

    [Fact]
    public void A_locked_input_with_a_spinner_names_the_wait_and_cannot_send()
    {
        // DQ-54: while a worktree is made the text stays, read-only, and Start thread spins.
        ComposerViewModel composer = _harness.Ui.Run(() => Create(ComposerForm.NewThread));
        _harness.Ui.Post(() => composer.Text = "hello");

        _harness.Ui.Post(() => composer.ShowProgress(PlaceSentences.MakingWorktreeName));

        _harness.Ui.Run(() => (composer.IsInputLocked, composer.ShowsSpinner, composer.SubmitLabel, composer.CanSubmit)).ShouldBe((true, true, "Making a worktree", false));
        _harness.Ui.Post(() => composer.ShowProgress(null));
        _harness.Ui.Run(() => (composer.IsInputLocked, composer.ShowsSpinner, composer.SubmitLabel, composer.CanSubmit)).ShouldBe((false, false, "Start thread", true));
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

    /// <summary>Feature 0044: a key held since it was pressed on what opened the form starts no thread; a press of its own does.</summary>
    [Fact]
    public async Task A_held_enter_starts_no_thread_and_a_new_press_does()
    {
        using NewThreadViewModel form = _harness.Ui.Run(() => new NewThreadViewModel(_harness.Services, _harness.World.Workspace, Source));
        _harness.Ui.Post(() => form.Activate());
        await _harness.Ui.Until(() => form.Composer.Block == SendBlock.None);
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        _harness.Keyboard.IsRepeat = true;
        _harness.Ui.Run(() => form.Composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();
        form.Composer.IsSubmitting.ShouldBeFalse();

        _harness.Keyboard.IsRepeat = false;
        _harness.Ui.Run(() => form.Composer.HandleKey(ComposerViewModel.Enter)).ShouldBeTrue();
        await _harness.Ui.Until(() => _harness.World.Threads.Starts.Count > 0);
        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "sent")]);
    }

    [Fact]
    public void The_line_says_the_thread_would_queue_and_changes_as_a_slot_frees()
    {
        using NewThreadViewModel form = Create();

        _harness.Ui.Post(() => form.Apply(State(others: 2) with { WouldQueue = true }));
        _harness.Ui.Run(() => form.RunsLine).ShouldBe("Waits in Queued until a running thread finishes.");

        _harness.Ui.Post(() => form.Apply(State(others: 1)));
        _harness.Ui.Run(() => form.RunsLine).ShouldBe("Runs now. One other thread is working.");
    }

    [Fact]
    public void The_stored_draft_fills_the_form_once_and_later_states_do_not_overwrite_what_is_typed()
    {
        using NewThreadViewModel form = Create();

        _harness.Ui.Post(() => form.Apply(State(draft: "half written")));
        _harness.Ui.Post(() => form.Composer.Text = "half written, then more");
        _harness.Ui.Post(() => form.Apply(State(draft: "half written", others: 1)));

        _harness.Ui.Run(() => form.Composer.Text).ShouldBe("half written, then more");
        _harness.Ui.Run(() => form.RunsLine).ShouldBe("Runs now. One other thread is working.");
        _harness.Ui.Run(() => form.LocationLabel).ShouldBe("Scratchpad");
    }

    /// <summary>
    /// The first state can arrive after the user began to type. Neither text is lost: the stored draft comes first, then what was typed; and
    /// nothing is written before the stored draft was seen.
    /// </summary>
    [Theory]
    [InlineData("stored", "typed", "stored\n\ntyped")]
    [InlineData("", "typed", "typed")]
    [InlineData("typed", "typed", null)]
    [InlineData("stored", "", null)]
    public async Task A_stored_draft_that_arrives_after_typing_began_is_put_before_what_was_typed(string stored, string left, string? saved)
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "typed");
        _harness.Ui.Post(() => form.Composer.Text = left);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        await _harness.Ui.RunAsync(() => form.DraftSave);
        _harness.World.Workspace.Drafts.ShouldBeEmpty();

        _harness.Ui.Post(() => form.Apply(State(draft: stored)));

        _harness.Ui.Run(() => form.Composer.Text).ShouldBe(saved ?? stored);
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await _harness.Ui.RunAsync(() => form.DraftSave);
        _harness.World.Workspace.Drafts.ShouldBe(saved is null ? [] : [new DraftCall(Source, saved)]);
    }

    /// <summary>The form is left with no first state yet: the stored draft is read before anything is written, and both texts are kept.</summary>
    [Fact]
    public async Task Leaving_before_the_stored_draft_arrived_keeps_both_texts()
    {
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        NewThreadViewModel form = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => form.Composer.Text = "typed");

        _harness.Ui.Post(() => form.Dispose());
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "stored\n\ntyped")]);
    }

    /// <summary>
    /// Sent before the first state came: the engine clears the stored draft as it starts the thread, but the user never saw that one, so it is
    /// read first and kept again, in the emptied form and in the store.
    /// </summary>
    [Theory]
    [InlineData("stored", "stored")]
    [InlineData("sent", "")]
    [InlineData("", "")]
    public async Task A_stored_draft_that_was_not_seen_when_the_first_message_was_sent_is_kept(string stored, string kept)
    {
        _harness.World.Workspace.SetNewThread(State(draft: stored));
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text == kept);
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "sent")]);
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBe(kept);
        _harness.World.Workspace.Drafts.ShouldBe(kept.Length == 0 ? [] : [new DraftCall(Source, kept)]);
    }

    /// <summary>The engine shows the new thread, and so lets this form go, before the start has ended here.</summary>
    [Fact]
    public async Task A_stored_draft_that_was_not_seen_is_kept_when_the_form_is_let_go_as_the_thread_starts()
    {
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        NewThreadViewModel form = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await _harness.Ui.RunAsync(() =>
        {
            Task sent = form.Composer.SubmitAsync();
            form.Dispose();
            return sent;
        });
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "stored")]);
    }

    /// <summary>The thread has started: whatever becomes of the unseen draft's save, the message is out of the box and can't be sent twice.</summary>
    [Fact]
    public async Task A_started_message_leaves_the_box_before_the_unseen_draft_is_saved_and_a_failed_save_does_not_bring_it_back()
    {
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        using NewThreadViewModel form = Create();
        string? inTheBox = null;
        _harness.World.Workspace.SavingDraft = _ =>
        {
            inTheBox = _harness.Ui.Run(() => form.Composer.Text);
            throw new IOException("The disk is full.");
        };
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text == "stored");
        await _harness.Ui.RunAsync(() => form.DraftSave);

        inTheBox.ShouldNotBeNull().ShouldNotBe("sent");
        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "sent")]);
    }

    /// <summary>The stored draft could not be read, so nothing was started. The form goes on: the first state settles it, and it saves.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_form_whose_start_failed_as_the_stored_draft_was_read_still_takes_the_first_state_and_saves(bool arrivesMeanwhile)
    {
        _harness.World.Workspace.NextNewThreadReadFails = new IOException("The store can't be read.");
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await Should.ThrowAsync<IOException>(() => _harness.Ui.RunAsync(() =>
        {
            Task sent = form.Composer.SubmitAsync();
            if (arrivesMeanwhile)
            {
                form.Apply(State(draft: "stored"));
            }

            return sent;
        }));
        if (!arrivesMeanwhile)
        {
            _harness.Ui.Post(() => form.Apply(State(draft: "stored")));
        }

        await _harness.Ui.Until(() => form.Composer.Text == "stored\n\nsent");
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Threads.Starts.ShouldBeEmpty();
        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "stored\n\nsent")]);
    }

    /// <summary>Left before the first state and opened again at once: the new form waits for what the first one is still saving.</summary>
    [Theory]
    [InlineData(false, "stored\n\ntyped")]
    [InlineData(true, "stored")]
    public async Task A_form_opened_again_waits_for_the_last_forms_save_and_no_longer_than_it_takes_to_fail(bool fails, string shown)
    {
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Workspace.SavingDraft = _ =>
        {
            saving.TrySetResult();
            return finish.Task;
        };
        DraftSaves saves = new();
        NewThreadViewModel left = _harness.Ui.Run(() => new NewThreadViewModel(_harness.Services, _harness.World.Workspace, Source, saves));
        _harness.Ui.Post(() => left.Composer.Text = "typed");
        _harness.Ui.Post(() => left.Dispose());
        await saving.Task.WaitAsync(TestContext.Current.CancellationToken);

        using NewThreadViewModel again = new(_harness.Services, _harness.World.Workspace, Source, saves);
        _harness.Ui.Post(() => again.Activate());
        if (fails)
        {
            finish.SetException(new IOException("The disk is full."));
        }
        else
        {
            finish.SetResult();
        }

        await _harness.Ui.Until(() => again.Composer.Text.Length > 0);
        _harness.Ui.Run(() => again.Composer.Text).ShouldBe(shown);
    }

    /// <summary>A save for another source, asked for last, has ended: the second save here has had its chance to run early.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_save_is_not_called_until_the_one_before_it_for_the_same_source_has_ended_or_failed(bool fails)
    {
        DraftSaves saves = new();
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool called = false;
        _ = saves.Run(Source, () => finish.Task);
        Task second = saves.Run(Source, () =>
        {
            Volatile.Write(ref called, true);
            return Task.CompletedTask;
        });

        await saves.Run(new ProjectSource("other"), () => Task.CompletedTask);
        Volatile.Read(ref called).ShouldBeFalse();
        if (fails)
        {
            finish.SetException(new IOException("The disk is full."));
        }
        else
        {
            finish.SetResult();
        }

        await second.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        Volatile.Read(ref called).ShouldBeTrue();
    }

    /// <summary>
    /// Sent in a form opened again while the last form's save is on its way: the thread waits for it, and the draft kept is the saved one. A
    /// form for another source, sent after it, has started its thread: this one has had its chance to start early.
    /// </summary>
    [Fact]
    public async Task A_message_sent_in_a_form_opened_again_starts_nothing_until_the_last_forms_save_has_ended()
    {
        ProjectSource other = new("other");
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Workspace.SavingDraft = _ =>
        {
            saving.TrySetResult();
            return finish.Task;
        };
        DraftSaves saves = new();
        NewThreadViewModel left = _harness.Ui.Run(() => new NewThreadViewModel(_harness.Services, _harness.World.Workspace, Source, saves));
        _harness.Ui.Post(() => left.Composer.Text = "typed");
        _harness.Ui.Post(() => left.Dispose());
        await saving.Task.WaitAsync(TestContext.Current.CancellationToken);
        using NewThreadViewModel again = new(_harness.Services, _harness.World.Workspace, Source, saves);
        using NewThreadViewModel elsewhere = new(_harness.Services, _harness.World.Workspace, other, saves);
        _harness.Ui.Post(() => again.Composer.Text = "sent");
        _harness.Ui.Post(() => elsewhere.Composer.Text = "elsewhere");

        Task sent = _harness.Ui.RunAsync(() => again.Composer.SubmitAsync());
        await _harness.Ui.RunAsync(() => elsewhere.Composer.SubmitAsync());
        _harness.World.Threads.Starts.ShouldBe([new StartCall(other, "elsewhere")]);
        finish.SetResult();
        await sent;
        await _harness.Ui.Until(() => again.Composer.Text == "stored\n\ntyped");
        await _harness.Ui.RunAsync(() => again.DraftSave);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(other, "elsewhere"), new StartCall(Source, "sent")]);
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBe("stored\n\ntyped");
    }

    [Fact]
    public async Task A_first_message_that_is_refused_before_the_stored_draft_arrived_stays_after_it()
    {
        _harness.World.Workspace.SetNewThread(State(draft: "stored"));
        _harness.World.Threads.StartBlock = SendBlock.CredentialMissing;
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text == "stored\n\nsent");
    }

    /// <summary>The first state comes while the message is on its way, and says nothing is stored: a refused message is still a draft to keep.</summary>
    [Fact]
    public async Task A_first_message_that_is_refused_as_the_first_state_arrives_is_saved_as_the_draft()
    {
        _harness.World.Threads.StartBlock = SendBlock.CredentialMissing;
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Composer.Text = "sent");

        await _harness.Ui.RunAsync(() =>
        {
            Task sent = form.Composer.SubmitAsync();
            form.Apply(State());
            return sent;
        });
        _harness.Ui.Run(() => form.Composer.Text).ShouldBe("sent");
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "sent")]);
    }

    [Theory]
    [InlineData(AgentChoiceKind.Agent)]
    [InlineData(AgentChoiceKind.Workflow)]
    public void An_agent_or_workflow_chosen_before_the_first_state_stays_chosen_and_the_stored_draft_still_arrives(AgentChoiceKind kind)
    {
        using NewThreadViewModel form = Create();
        AgentChoice chosen = new("review", "Reads a change.", AgentOrigin.EveryProject, null) { Kind = kind };
        _harness.Ui.Post(() => form.ChooseAgent(chosen));

        _harness.Ui.Post(() => form.Apply(State(draft: "stored")));

        _harness.Ui.Run(() => form.ChosenAgent).ShouldBe(chosen);
        _harness.Ui.Run(() => form.Composer.Text).ShouldBe("stored");
    }

    [Fact]
    public async Task Loading_the_stored_draft_does_not_save_it_back()
    {
        using NewThreadViewModel form = Create();

        _harness.Ui.Post(() => form.Apply(State(draft: "half written")));
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_draft_is_saved_once_typing_has_paused_and_not_on_every_change()
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Apply(State()));

        _harness.Ui.Post(() => form.Composer.Text = "a");
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _harness.Ui.Post(() => form.Composer.Text = "ab");
        _harness.Time.Advance(TimeSpan.FromMilliseconds(100));
        _harness.Ui.Post(() => form.Composer.Text = "abc");
        _harness.World.Workspace.Drafts.ShouldBeEmpty();
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "abc")]);
    }

    [Fact]
    public async Task Leaving_the_form_saves_a_pending_draft_at_once()
    {
        NewThreadViewModel form = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "do not lose me");

        _harness.Ui.Post(() => form.Dispose());
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "do not lose me")]);
    }

    [Fact]
    public async Task Starting_creates_the_thread_and_empties_the_form_and_leaves_selecting_and_the_draft_to_the_engine()
    {
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "Compare embedding models");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Text.Length == 0);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "Compare embedding models")]);
        _harness.World.Workspace.Snapshot.Selection.ShouldBeOfType<ThreadSelected>();
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBe(string.Empty);
        _harness.Time.Advance(TimeSpan.FromSeconds(5));
        await _harness.Ui.RunAsync(() => form.DraftSave);

        // The engine selects the thread and clears the draft: the form asks for neither, and saves none after its one save before the start.
        _harness.World.Workspace.Selections.ShouldBeEmpty();
        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "Compare embedding models")]);
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBeEmpty();
    }

    /// <summary>
    /// Sent before the typing had paused long enough to be saved. The engine clears the stored draft and shows the new thread, and only then answers: what
    /// happens between the two must not store the message as a draft again, for the form to offer it once more and to outlive the thread when that is deleted.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_message_sent_at_once_is_not_saved_as_a_draft_as_the_thread_starts(bool isLetGo)
    {
        NewThreadViewModel form = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "sent");
        _harness.World.Threads.TurnStarted += _ =>
        {
            if (isLetGo)
            {
                Leave();
            }
            else
            {
                _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
            }
        };

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(Source, "sent")]);
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBeEmpty();
        Leave();

        void Leave() => _harness.Ui.Run(() =>
        {
            form.Dispose();
            return true;
        });
    }

    /// <summary>
    /// A start that makes a worktree is cancelled when its form is let go, and the engine lets it go by showing the thread it made. The form must not take
    /// that for a start that made nothing, or the message is a draft again.
    /// </summary>
    [Fact]
    public async Task A_message_whose_thread_starts_in_a_worktree_is_not_saved_as_a_draft_when_the_new_thread_replaces_the_form()
    {
        ProjectSource project = new("project");
        NewThreadViewModel form = _harness.Ui.Run(() => new NewThreadViewModel(_harness.Services, _harness.World.Workspace, project));
        WorkspaceOptions options = new([WorkspaceKind.Worktree, WorkspaceKind.Checkout], WorkspaceKind.Worktree, [new BaseBranch("main", IsRemote: false)], "main", Unavailable: null);
        _harness.Ui.Post(() => form.Apply(new NewThreadState(project, new ThreadLocation(ThreadLocationKind.Project, "project"), string.Empty, new ComposerState(SendBlock.None, []), 0, options)));
        _harness.Ui.Post(() => form.Composer.Text = "sent");
        TaskCompletionSource submitted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Threads.TurnStarted += _ =>
        {
            _harness.Ui.Run(() =>
            {
                form.Dispose();
                return true;
            });
            submitted.Task.Wait(TestDispatcher.Patience).ShouldBeTrue();
        };

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        submitted.SetResult();
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Threads.Starts.ShouldBe([new StartCall(project, "sent")]);
        _harness.World.Workspace.NewThreadOf(project).DraftText.ShouldBeEmpty();
    }

    /// <summary>A form for another source, sent after it, has started its thread: this one has had its chance to start early.</summary>
    [Fact]
    public async Task A_message_starts_nothing_while_its_draft_is_on_its_way_to_the_store()
    {
        ProjectSource other = new("other");
        TaskCompletionSource saving = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _harness.World.Workspace.SavingDraft = _ =>
        {
            saving.TrySetResult();
            return finish.Task;
        };
        using NewThreadViewModel form = Create();
        using NewThreadViewModel elsewhere = new(_harness.Services, _harness.World.Workspace, other);
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "sent");
        _harness.Ui.Post(() => elsewhere.Composer.Text = "elsewhere");
        _harness.Ui.Run(() => true);
        _harness.Time.Advance(NewThreadViewModel.DraftDebounce);
        await saving.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        Task sent = _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.RunAsync(() => elsewhere.Composer.SubmitAsync());
        _harness.World.Threads.Starts.ShouldBe([new StartCall(other, "elsewhere")]);
        finish.SetResult();
        await sent;

        _harness.World.Threads.Starts.ShouldBe([new StartCall(other, "elsewhere"), new StartCall(Source, "sent")]);
        _harness.World.Workspace.NewThreadOf(Source).DraftText.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_message_sent_at_once_that_is_refused_after_the_form_was_left_is_saved_as_the_draft()
    {
        _harness.World.Threads.StartBlock = SendBlock.CredentialMissing;
        NewThreadViewModel form = _harness.Ui.Run(() => Create());
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "keep me");

        await _harness.Ui.RunAsync(() =>
        {
            Task sent = form.Composer.SubmitAsync();
            form.Dispose();
            return sent;
        });
        await _harness.Ui.RunAsync(() => form.DraftSave);

        _harness.World.Workspace.Drafts.ShouldBe([new DraftCall(Source, "keep me")]);
    }

    [Theory]
    [InlineData(SendBlock.CredentialRejected)]
    [InlineData(SendBlock.RuntimeMissing)]
    [InlineData(SendBlock.SecretStoreUnavailable)]
    public async Task A_refused_start_creates_nothing_keeps_the_text_and_blocks_the_composer(SendBlock reason)
    {
        _harness.World.Threads.StartBlock = reason;
        using NewThreadViewModel form = Create();
        _harness.Ui.Post(() => form.Apply(State()));
        _harness.Ui.Post(() => form.Composer.Text = "keep me");

        await _harness.Ui.RunAsync(() => form.Composer.SubmitAsync());
        await _harness.Ui.Until(() => form.Composer.Block == reason);

        _harness.Ui.Run(() => form.Composer.Text).ShouldBe("keep me");
        _harness.Ui.Run(() => form.Composer.HasBlockSentence).ShouldBeTrue();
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

        _harness.Ui.Run(() => form.Composer.CanSubmit).ShouldBeFalse();
    }
}
