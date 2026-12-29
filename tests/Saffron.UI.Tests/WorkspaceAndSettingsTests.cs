using System.Collections.Concurrent;
using Saffron.Contracts.Common;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Providers;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;
using Saffron.UI.Shell;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Saffron.UI.Workspace;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

public sealed class WorkspaceViewModelTests
{
    private static WorkspaceViewModel Create(Harness harness) => new(harness.World.Workspace, harness.Services, harness.Folders);

    private static WorkspaceDeltaBatch Reset(Harness harness) => new([new WorkspaceReset(harness.World.Workspace.Snapshot)]);

    [Fact]
    public void The_side_panel_lists_the_frames_sections_rows_and_marks()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        harness.Ui.Run(() => workspace.Entries.Select(entry => (entry.Kind, entry.Text)).ToList()).ShouldBe(
        [
            (SidePanelEntryKind.SectionLabel, "SCRATCHPAD"),
            (SidePanelEntryKind.ScratchpadThread, "Outline for the agents talk"),
            (SidePanelEntryKind.ScratchpadThread, "Compare embedding models"),
            (SidePanelEntryKind.SectionLabel, "PROJECTS"),
            (SidePanelEntryKind.Project, "saffron"),
            (SidePanelEntryKind.ProjectThread, "New thread"),
            (SidePanelEntryKind.ProjectThread, "Model calls behind a Provider"),
            (SidePanelEntryKind.ProjectThread, "Document the workflow file"),
            (SidePanelEntryKind.Project, "squirrel-notes"),
            (SidePanelEntryKind.Project, "fragile"),
        ]);
        harness.Ui.Run(() => workspace.Entries.Where(entry => entry.HasMark).Select(entry => (entry.Mark, entry.MarkLabel)).ToList()).ShouldBe(
            [(StatusMarkKind.Working, "Working"), (StatusMarkKind.NeedsYou, "Needs you")]);
        harness.Ui.Run(() => workspace.Entries.Single(entry => entry.IsSelected).Text).ShouldBe("New thread");
        harness.Ui.Run(() => workspace.Entries.Single(entry => entry.IsEmphasised).Text).ShouldBe("saffron");
        harness.Ui.Run(() => workspace.NeedsYouCount).ShouldBe(1);
    }

    /// <summary>The New thread form is left and opened again while its draft is still being saved: the new form shows that one, not the last.</summary>
    [Fact]
    public async Task A_new_thread_form_opened_again_at_once_shows_the_draft_that_was_being_saved()
    {
        using Harness harness = new();
        ScratchpadSource source = new();
        await harness.World.Workspace.SaveDraftAsync(source, "old", TestContext.Current.CancellationToken);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel form && form.Composer.Text == "old");
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Workspace.SavingDraft = _ => finish.Task;
        harness.Ui.Post(() => ((NewThreadViewModel)workspace.Current!).Composer.Text = "new");

        harness.Ui.Post(() => workspace.Apply(new([new SelectionChanged(new NewThreadSelected(new ProjectSource("other")))])));
        harness.Ui.Post(() => workspace.Apply(new([new SelectionChanged(new NewThreadSelected(source))])));
        finish.SetResult();

        await harness.Ui.Until(() => workspace.Current is NewThreadViewModel form && form.Composer.Text.Length > 0);
        harness.Ui.Run(() => ((NewThreadViewModel)workspace.Current!).Composer.Text).ShouldBe("new");
    }

    [Fact]
    public void A_changed_row_replaces_the_row_with_its_id_at_the_index_given()
    {
        ThreadRow a = new(new ThreadId("a"), "A", ThreadState.Done, ThreadStateReason.None);
        ThreadRow b = new(new ThreadId("b"), "B", ThreadState.Done, ThreadStateReason.None);
        WorkspaceSnapshot snapshot = new([a, b], [], new NewThreadSelected(new ScratchpadSource()), [], null);

        WorkspaceSnapshot moved = WorkspaceViewModel.Reduce(snapshot, new ThreadRowChanged(b with { State = ThreadState.Working }, null, 0));
        WorkspaceSnapshot added = WorkspaceViewModel.Reduce(moved, new ThreadRowChanged(new ThreadRow(new ThreadId("c"), "C", ThreadState.Working, ThreadStateReason.None), null, 1));

        moved.Scratchpad.Select(row => row.Title).ShouldBe(["B", "A"]);
        moved.Scratchpad[0].State.ShouldBe(ThreadState.Working);
        added.Scratchpad.Select(row => row.Title).ShouldBe(["B", "C", "A"]);
    }

    [Fact]
    public void A_removed_row_goes_from_whichever_list_held_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new ThreadRowRemoved(Fixtures.MainThread), new ThreadRowRemoved(Fixtures.OutlineThread)])));

        harness.Ui.Run(() => workspace.Entries.Select(entry => entry.Text).ToList()).ShouldNotContain("Model calls behind a Provider");
        harness.Ui.Run(() => workspace.Entries.Select(entry => entry.Text).ToList()).ShouldNotContain("Outline for the agents talk");
    }

    [Fact]
    public void The_selection_decides_what_the_main_region_shows()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        using WorkspaceViewModel workspace = Create(harness);

        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        harness.Ui.Run(() => workspace.IsThread).ShouldBeTrue();
        harness.Ui.Run(() => workspace.OpenThread!.Id).ShouldBe(Fixtures.MainThread);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new NewThreadSelected(new ScratchpadSource()))])));
        harness.Ui.Run(() => workspace.IsNewThread).ShouldBeTrue();
        harness.Ui.Run(() => workspace.NewThread!.Source).ShouldBe(new ScratchpadSource());
    }

    // --- issue #73: the Workspace owns the view it shows, and one hand lets go of it, once

    [Fact]
    public void A_quit_while_another_thread_is_being_shown_lets_go_of_the_open_one_once_and_opens_no_other()
    {
        // A signal's quit is not on the UI thread, so it can come while a selection is being shown. The order is made here: the old
        // view is being let go of, and the Workspace still names it, when the quit comes on another thread.
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        harness.Keyboard.Listening(ThreadViewModel.EventsChord).ShouldBe(1);
        bool quit = false;
        harness.Keyboard.Changing = (chord, registers) =>
        {
            if (chord == ThreadViewModel.EventsChord && !registers && !quit)
            {
                quit = true;
                Task.Run(workspace.Dispose, TestContext.Current.CancellationToken).Wait(TestDispatcher.Patience, TestContext.Current.CancellationToken).ShouldBeTrue();
            }
        };

        harness.Ui.Post(() => workspace.Apply(Select(new ThreadSelected(Fixtures.OutlineThread))));

        quit.ShouldBeTrue();
        harness.Ui.Run(() => workspace.OpenThread?.Id).ShouldNotBe(Fixtures.OutlineThread);
        harness.Keyboard.Listening(ThreadViewModel.EventsChord).ShouldBe(0);
    }

    [Fact]
    public void A_quit_while_the_next_view_is_being_made_shows_it_not()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        bool quit = false;
        harness.Keyboard.Describing = _ =>
        {
            if (!quit)
            {
                quit = true;
                Task.Run(workspace.Dispose, TestContext.Current.CancellationToken).Wait(TestDispatcher.Patience, TestContext.Current.CancellationToken).ShouldBeTrue();
            }
        };

        harness.Ui.Post(() => workspace.Apply(Select(new ThreadSelected(Fixtures.OutlineThread))));

        quit.ShouldBeTrue();
        harness.Ui.Run(() => workspace.OpenThread?.Id).ShouldNotBe(Fixtures.OutlineThread);
        harness.Keyboard.Listening(ThreadViewModel.EventsChord).ShouldBe(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_selection_after_the_quit_shows_nothing_and_a_second_quit_does_nothing(bool newThread)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        object? open = harness.Ui.Run(() => workspace.Current);
        harness.Ui.Post(workspace.Dispose);

        harness.Ui.Post(() => workspace.Apply(Select(newThread ? new NewThreadSelected(new ScratchpadSource()) : new ThreadSelected(Fixtures.OutlineThread))));
        harness.Ui.Post(() => workspace.Apply(Select(new AllThreadsSelected())));
        harness.Ui.Post(workspace.Dispose);

        harness.Ui.Run(() => workspace.Current).ShouldBeSameAs(open);
        harness.Ui.Run(() => workspace.AllThreads.IsShown).ShouldBeFalse();
        harness.Keyboard.Listening(ThreadViewModel.EventsChord).ShouldBe(0);
    }

    private static WorkspaceDeltaBatch Select(WorkspaceSelection selection) => new([new SelectionChanged(selection)]);

    [Fact]
    public void A_batch_that_leaves_the_selection_alone_keeps_the_open_thread()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Apply(Reset(harness)));
        ThreadViewModel open = harness.Ui.Run(() => workspace.OpenThread!);

        harness.Ui.Post(() => workspace.Apply(new WorkspaceDeltaBatch([new NeedsYouChanged([])])));

        harness.Ui.Run(() => workspace.OpenThread).ShouldBeSameAs(open);
    }

    [Fact]
    public async Task Clicking_a_thread_row_asks_the_service_to_select_it_and_the_new_thread_action_offers_only_the_scratchpad()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsNew)!);
        using WorkspaceViewModel workspace = Create(harness);
        harness.Ui.Post(() => workspace.Activate());
        await harness.Ui.Until(() => workspace.Entries.Count > 0);

        SidePanelEntry row = harness.Ui.Run(() => workspace.Entries.Single(entry => entry.Text == "Compare embedding models"));
        row.SelectCommand!.Execute(row);
        await harness.Ui.Until(() => workspace.OpenThread?.Id == Fixtures.EmbeddingThread);
        await harness.Ui.RunAsync(() => workspace.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => workspace.IsNewThread);

        harness.World.Workspace.Selections.ShouldBe([new ThreadSelected(Fixtures.EmbeddingThread), new NewThreadSelected(new ScratchpadSource())]);
    }
}

public sealed class ProviderCardViewModelTests
{
    private static ProviderCardViewModel Card(string fixture, out FakeWorld world)
    {
        world = Fixtures.Create(fixture)!;
        return new ProviderCardViewModel(world.Providers, world.Providers.Cards[0]);
    }

    [Fact]
    public void A_connected_card_is_the_frames_card_plus_the_program_row_and_the_data_line()
    {
        ProviderCardViewModel card = Card(Fixtures.Providers, out _);

        card.Name.ShouldBe("Anthropic");
        card.IsDefault.ShouldBeTrue();
        card.StatusText.ShouldBe("Connected");
        card.StatusMark.ShouldBe(StatusMarkKind.Done);
        card.CredentialLabel.ShouldBe("Claude token");
        card.CredentialDetail.ShouldBe("Kept in your system keychain. Saffron never writes it to a file or a log.");
        card.Mode.ShouldBe(CredentialRowMode.Stored);
        card.Models.Select(model => model.Alias).ShouldBe(["opus", "sonnet", "haiku"]);
        card.RuntimeName.ShouldBe("Claude Code");
        card.RuntimeVersion.ShouldBe("2.1.332");
        card.RuntimeNote.ShouldBe(string.Empty);
        card.DataLine.ShouldBe("Running a thread sends its messages, tool results and the files the agent reads to Anthropic.");
    }

    [Fact]
    public async Task Saving_hands_the_text_over_as_a_secret_and_leaves_the_field_empty()
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out FakeWorld world);
        card.Mode.ShouldBe(CredentialRowMode.Entry);
        card.EntryHint.ShouldBe("Paste the token from claude setup-token");
        card.TokenText = "seeded-token-value";

        await card.SaveAsync();
        card.Update(world.Providers.Cards[0]);

        SaveCredentialCall call = world.Providers.Saves.ShouldHaveSingleItem();
        call.Value.Reveal().ShouldBe("seeded-token-value");
        call.CredentialKind.ShouldBe("claude-token");
        card.TokenText.ShouldBe(string.Empty);
        card.Mode.ShouldBe(CredentialRowMode.Stored);
        card.StatusText.ShouldBe("Connected");
    }

    [Theory]
    [InlineData(CredentialSaveOutcome.Empty, "Paste your Claude token first.")]
    [InlineData(CredentialSaveOutcome.Malformed, "That doesn't look like a Claude token.")]
    public async Task A_save_that_stored_nothing_says_so_under_the_field(CredentialSaveOutcome outcome, string line)
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out FakeWorld world);
        world.Providers.SaveResult = _ => new CredentialSaveResult(outcome);
        card.TokenText = "x";

        await card.SaveAsync();

        card.EntryError.ShouldBe(line);
        card.HasEntryError.ShouldBeTrue();
        card.Mode.ShouldBe(CredentialRowMode.Entry);
    }

    [Fact]
    public async Task When_the_keychain_goes_away_during_a_save_the_field_is_emptied()
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out FakeWorld world);
        world.Providers.SaveResult = _ => new CredentialSaveResult(CredentialSaveOutcome.StoreUnavailable, SecretStoreProblem.NoProvider);
        card.TokenText = "seeded-token-value";

        await card.SaveAsync();

        card.TokenText.ShouldBe(string.Empty);
    }

    [Fact]
    public void Replace_swaps_the_buttons_for_the_field_with_a_cancel_and_cancel_empties_it()
    {
        ProviderCardViewModel card = Card(Fixtures.Providers, out _);

        card.ReplaceCommand.Execute(null);
        card.ShowsEntry.ShouldBeTrue();
        card.ShowsCancel.ShouldBeTrue();
        card.TokenText = "typed";
        card.CancelReplaceCommand.Execute(null);

        card.ShowsStoredButtons.ShouldBeTrue();
        card.TokenText.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Disconnect_deletes_the_stored_credential()
    {
        ProviderCardViewModel card = Card(Fixtures.Providers, out FakeWorld world);

        await card.DisconnectAsync();
        card.Update(world.Providers.Cards[0]);

        world.Providers.Disconnects.ShouldBe([Fixtures.Provider]);
        card.Mode.ShouldBe(CredentialRowMode.Entry);
        card.StatusText.ShouldBe("Not connected");
    }

    [Fact]
    public async Task An_unreachable_keychain_shows_why_with_try_again_and_no_field()
    {
        ProviderCardViewModel card = Card(Fixtures.KeychainUnavailable, out FakeWorld world);

        card.StatusText.ShouldBe("Keychain unavailable");
        card.StatusMark.ShouldBe(StatusMarkKind.Stopped);
        card.CredentialDetail.ShouldStartWith("Saffron can't reach a system keychain on this computer");
        card.ShowsEntry.ShouldBeFalse();
        card.ShowsStoredButtons.ShouldBeFalse();
        card.StoreButtonText.ShouldBe("Try again");
        await card.RetryStoreAsync();

        world.Providers.Refreshes.ShouldBe([new RefreshCall(Fixtures.Provider, MayPrompt: false)]);
    }

    [Fact]
    public async Task A_locked_keychain_offers_unlock_which_may_prompt()
    {
        ProviderCardViewModel card = Card(Fixtures.KeychainLocked, out FakeWorld world);

        card.StatusText.ShouldBe("Keychain locked");
        card.CredentialDetail.ShouldBe("Your keychain is locked. Unlock it to use your Claude token.");
        card.StoreButtonText.ShouldBe("Unlock");
        await card.RetryStoreAsync();
        card.Update(world.Providers.Cards[0]);

        world.Providers.Refreshes.ShouldBe([new RefreshCall(Fixtures.Provider, MayPrompt: true)]);
        card.StatusText.ShouldBe("Connected");
        card.Mode.ShouldBe(CredentialRowMode.Stored);
    }

    [Fact]
    public void A_platform_with_no_keychain_code_offers_no_button()
    {
        ProviderCardViewModel card = Card(Fixtures.KeychainUnavailable, out FakeWorld world);

        card.Update(world.Providers.Cards[0] with { StoreProblem = SecretStoreProblem.NotSupportedOnThisPlatform });

        card.ShowsStoreButton.ShouldBeFalse();
        card.CredentialDetail.ShouldBe("Keeping a token isn't built for this operating system yet.");
    }

    /// <summary>DQ-12: under the field, how to get the token, with the adapter's command in Geist Mono.</summary>
    [Fact]
    public void The_field_has_its_label_above_and_the_adapters_command_in_the_line_under_it()
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out _);

        card.ShowsEntry.ShouldBeTrue();
        card.CredentialLabel.ShouldBe("Claude token");
        (card.HintLead, card.HintCommand, card.HintTail).ShouldBe(("Run ", "claude setup-token", " in a terminal, then paste the token here. It goes to your system keychain."));
        card.ShowsHint.ShouldBeTrue();
        card.HasEntryProblem.ShouldBeFalse();
    }

    [Fact]
    public void With_no_command_from_the_adapter_the_line_says_where_the_token_goes()
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out FakeWorld world);

        card.Update(world.Providers.Cards[0] with { Credential = world.Providers.Cards[0].Credential with { SetupCommand = null } });

        (card.HintLead, card.HintCommand, card.HintTail).ShouldBe(("Paste your Claude token here. It goes to your system keychain.", string.Empty, string.Empty));
    }

    /// <summary>DQ-14: a rejected token opens the field, with the provider's name in the line under it in danger.</summary>
    [Fact]
    public void A_rejected_token_opens_the_field_and_says_the_provider_did_not_accept_it()
    {
        ProviderCardViewModel card = Card(Fixtures.TokenRejected, out _);

        card.StatusMark.ShouldBe(StatusMarkKind.Stopped);
        card.Mode.ShouldBe(CredentialRowMode.Entry);
        card.ShowsCancel.ShouldBeFalse();
        card.EntryProblem.ShouldBe("Anthropic didn't accept this token. Paste a new one.");
        card.HasEntryProblem.ShouldBeTrue();
        card.ShowsHint.ShouldBeFalse();
    }

    [Fact]
    public async Task A_save_that_stored_nothing_takes_the_hints_place()
    {
        ProviderCardViewModel card = Card(Fixtures.FirstRun, out FakeWorld world);
        world.Providers.SaveResult = _ => new CredentialSaveResult(CredentialSaveOutcome.Empty);

        await card.SaveAsync();

        (card.EntryProblem, card.ShowsHint).ShouldBe(("Paste your Claude token first.", false));
    }

    [Fact]
    public void A_rejected_token_and_a_missing_or_untested_program_are_said_on_the_card()
    {
        ProviderCardViewModel rejected = Card(Fixtures.TokenRejected, out _);
        ProviderCardViewModel missing = Card(Fixtures.RuntimeMissing, out FakeWorld world);

        rejected.StatusText.ShouldBe("Token rejected");
        rejected.IsStatusDanger.ShouldBeTrue();
        missing.StatusText.ShouldBe("Claude Code not found");
        missing.RuntimeStatusText.ShouldBe("Not found");
        missing.HasRuntimeVersion.ShouldBeFalse();

        missing.Update(world.Providers.Cards[0] with { Runtime = new RuntimeCard("Claude Code", RuntimeState.Found, "9.9.9", IsTestedVersion: false, Trust: RuntimeTrust.Untested) });
        missing.RuntimeVersion.ShouldBe("9.9.9");
        missing.RuntimeStatusText.ShouldBe("Not a tested version");
    }
}

public sealed class SettingsAndSessionTests
{
    private sealed class Chrome : Saffron.Contracts.Windowing.IWindowChrome
    {
        public bool DrawsWindowControls => true;

        public void Minimise()
        {
        }

        public void ToggleMaximise()
        {
        }

        public void Close()
        {
        }
    }

    private static (AppSession Session, ShellViewModel Shell, Func<int> Created) Create(Harness harness)
    {
        ShellViewModel shell = new(new Chrome(), new TestKeyboard());
        int created = 0;
        AppSession session = new(harness.World.Host, harness.Ui, shell, () =>
        {
            created++;
            return new SessionViewModels(harness.Providers, new WorkspaceViewModel(harness.World.Workspace, harness.Services, harness.Folders), new SettingsViewModel(harness.Providers));
        });
        return (session, shell, () => created);
    }

    private static WorkspaceDeltaBatch Threads(WorkspaceSelection selection, params string[] ids) => new([new WorkspaceReset(new WorkspaceSnapshot(
        [.. ids.Select(id => new ThreadRow(new ThreadId(id), id, ThreadState.Done, ThreadStateReason.None))], [], selection, [], null))]);

    /// <summary>
    /// Feature 0044: what a window keeps of a thread (its drawer, its chips) is that thread's alone, is there when the user is back, and goes with the thread,
    /// also when it wasn't the open one that was deleted.
    /// </summary>
    [Fact]
    public void What_the_window_keeps_of_a_thread_is_its_own_and_goes_with_it()
    {
        using Harness harness = new(new FakeWorld());
        foreach (string id in new[] { "a", "b" })
        {
            harness.World.Threads.AddThread(new ThreadHeader(new ThreadId(id), id, new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Done, ThreadStateReason.None, CanPause: false), [], new ComposerState(SendBlock.None, []));
        }

        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        ThreadSelected a = new(new ThreadId("a"));
        ThreadSelected b = new(new ThreadId("b"));

        bool Open(WorkspaceDeltaBatch batch)
        {
            harness.Ui.Post(() => workspace.Apply(batch));
            return harness.Ui.Run(() => workspace.OpenThread!.Terminal.IsOpen);
        }

        Open(Threads(a, "a", "b")).ShouldBeFalse();
        harness.Ui.Post(() => workspace.OpenThread!.Terminal.Open());
        Open(Threads(b, "a", "b")).ShouldBeFalse();
        Open(Threads(a, "a", "b")).ShouldBeTrue();
        Open(Threads(b, "a", "b"));

        // "a" goes while "b" is open; an id is never used again, so asking for it shows what was kept.
        Open(Threads(b, "b"));
        Open(Threads(a, "a", "b")).ShouldBeFalse();
    }

    [Fact]
    public void A_thread_deleted_while_it_is_open_leaves_nothing_of_it()
    {
        using Harness harness = new(new FakeWorld());
        using WorkspaceViewModel workspace = new(harness.World.Workspace, harness.Services, harness.Folders);
        ThreadSelected a = new(new ThreadId("a"));
        ThreadSelected b = new(new ThreadId("b"));
        harness.Ui.Post(() => workspace.Apply(Threads(a, "a", "b")));
        harness.Ui.Post(() => workspace.OpenThread!.Terminal.Open());

        // Told by the thread itself, before its row goes.
        harness.Ui.Post(() => workspace.OpenThread!.Apply(new ThreadDeltaBatch([new ThreadRemoved()])));
        harness.Ui.Post(() => workspace.Apply(Threads(b, "a", "b")));
        harness.Ui.Post(() => workspace.Apply(Threads(a, "a", "b")));

        harness.Ui.Run(() => workspace.OpenThread!.Terminal.IsOpen).ShouldBeFalse();
    }

    [Fact]
    public void Settings_lists_seven_sections_and_opens_on_providers_with_a_card_per_provider()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Providers)!);
        SettingsViewModel settings = new(harness.Providers);

        harness.Ui.Run(() => settings.Sections.Select(section => section.Name).ToList()).ShouldBe(["General", "Providers", "Connections", "Projects", "Appearance", "Keyboard", "Sandbox"]);
        harness.Ui.Run(() => settings.Sections.Single(section => section.IsSelected).Name).ShouldBe("Providers");
        harness.Ui.Run(() => settings.Cards.ToList()).ShouldHaveSingleItem().Name.ShouldBe("Anthropic");

        harness.Ui.Post(() => settings.Sections[0].SelectCommand.Execute(settings.Sections[0]));
        harness.Ui.Run(() => settings.IsProviders).ShouldBeFalse();
    }

    [Fact]
    public void A_card_keeps_its_view_model_and_its_field_when_the_list_is_sent_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.FirstRun)!);
        SettingsViewModel settings = new(harness.Providers);
        ProviderCardViewModel card = harness.Ui.Run(() => settings.Cards[0]);
        harness.Ui.Post(() => card.TokenText = "half pasted");

        harness.Providers.Apply([harness.World.Providers.Cards[0] with { Runtime = null }]);

        harness.Ui.Run(() => settings.Cards.ToList()).ShouldHaveSingleItem().ShouldBeSameAs(card);
        harness.Ui.Run(() => card.TokenText).ShouldBe("half pasted");
        harness.Ui.Run(() => card.HasRuntime).ShouldBeFalse();
    }

    [Fact]
    public async Task Opening_providers_looks_again_for_the_program_and_the_keychain_without_a_prompt()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Providers)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);

        TaskCompletionSource refreshed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Action<RefreshCall>? before = harness.World.Providers.OnRefresh;
        harness.World.Providers.OnRefresh = call =>
        {
            before?.Invoke(call);
            refreshed.TrySetResult();
        };
        harness.Ui.Post(() => shell.OpenProviders());

        // The refresh goes to the service off the UI thread: wait for the call itself (feature 0014).
        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        harness.Ui.Run(() => shell.ShowsSettings).ShouldBeTrue();
        harness.World.Providers.Refreshes.ShouldBe([new RefreshCall(Fixtures.Provider, MayPrompt: false)]);
    }

    [Fact]
    public async Task A_ready_engine_shows_the_workspace_and_feeds_the_needs_you_pill()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        harness.Ui.Run(() => shell.Stage).ShouldBe(AppStage.Starting);

        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.ThreadsNeedingYou == 1);

        harness.Ui.Run(() => shell.Stage).ShouldBe(AppStage.Ready);
        harness.Ui.Run(() => shell.ShowsWorkspace).ShouldBeTrue();
        harness.World.Host.StartCalls.ShouldBe(1);
    }

    [Theory]
    [InlineData(Fixtures.MigrationFailed, "Your data hasn't been changed. Quit, and report the details.")]
    [InlineData(Fixtures.DatabaseNewer, "Install a newer Saffron to open it.")]
    [InlineData(Fixtures.StorageUnavailable, "Your data hasn't been changed. Quit, and report the details.")]
    public async Task An_engine_that_did_not_start_shows_the_error_with_the_log_folder_and_builds_nothing_that_calls_a_service(string fixture, string sentence)
    {
        using Harness harness = new(Fixtures.Create(fixture)!);
        (AppSession session, ShellViewModel shell, Func<int> created) = harness.Ui.Run(() => Create(harness));

        await session.StartAsync(TestContext.Current.CancellationToken);
        harness.Ui.Post(() => shell.NewThreadCommand.Execute(null));

        harness.Ui.Run(() => shell.IsStartupError).ShouldBeTrue();
        harness.Ui.Run(() => shell.StartupErrorText).ShouldBe(sentence);
        harness.Ui.Run(() => shell.LogDirectory).ShouldBe(FakeEngineHost.FixtureLogDirectory);
        harness.Ui.Run(() => shell.ShowsWorkspace).ShouldBeFalse();
        harness.Ui.Run(() => shell.Workspace).ShouldBeNull();
        created().ShouldBe(0);
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task Stopping_stops_the_engine()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, _, _) = Create(harness);
        await session.StartAsync(TestContext.Current.CancellationToken);

        await session.StopAsync(TestContext.Current.CancellationToken);

        harness.World.Host.StopCalls.ShouldBe(1);
    }

    [Theory]
    [InlineData(RailDestination.Workflows, "Workflows")]
    [InlineData(RailDestination.RunHistory, "Run history")]
    public async Task A_destination_that_is_not_built_shows_its_name_and_not_built_yet(RailDestination destination, string title)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);

        harness.Ui.Post(() => shell.SelectedDestination = destination);

        harness.Ui.Run(() => shell.ShowsNotBuilt).ShouldBeTrue();
        harness.Ui.Run(() => shell.NotBuiltTitle).ShouldBe(title);
        harness.Ui.Run(() => shell.NotBuiltText).ShouldBe("Not in this version yet.");
        harness.Ui.Run(() => shell.WindowTitle).ShouldBe(title + " — " + ShellViewModel.AppName);
    }

    [Fact]
    public async Task The_window_is_titled_by_the_open_thread_then_by_the_settings_page()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.WindowTitle != ShellViewModel.AppName);

        harness.Ui.Run(() => shell.WindowTitle).ShouldBe("Model calls behind a Provider — " + ShellViewModel.AppName);

        harness.Ui.Post(() => shell.OpenProviders());
        harness.Ui.Run(() => shell.WindowTitle).ShouldBe("Providers — " + ShellViewModel.AppName);
    }

    [Fact]
    public async Task The_pill_opens_the_waiting_thread_and_names_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.ThreadsNeedingYou == 1);
        harness.Ui.Post(() => shell.SelectedDestination = RailDestination.Settings);

        harness.Ui.Run(() => shell.NeedsYouTooltip).ShouldBe("Document the workflow file");
        await harness.Ui.RunAsync(() => shell.OpenNextWaitingAsync());

        harness.Ui.Run(() => shell.SelectedDestination).ShouldBe(RailDestination.Workspace);
        harness.World.Workspace.Selections.ShouldContain(new ThreadSelected(Fixtures.WorkflowFileThread));
    }

    /// <summary>
    /// Feature 0049, AC-6 and AC-7: each press is told, as nothing more than that; the thread is named only while it is the one on screen.
    /// </summary>
    [Fact]
    public async Task A_press_says_that_the_user_is_there_and_names_the_thread_on_screen_only()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);

        harness.Ui.Post(shell.UserActed);
        harness.Ui.Post(() => shell.SelectedDestination = RailDestination.Settings);
        harness.Ui.Post(shell.UserActed);

        harness.Ui.Run(() => harness.Presence.Told.ToList()).ShouldBe([null, Fixtures.MainThread, null]);
    }

    /// <summary>Feature 0049, AC-15: a thread that is open while Settings is on screen drafts no commit message; back in the Workspace it does.</summary>
    [Fact]
    public async Task A_thread_drafts_its_commit_message_only_while_the_workspace_is_on_screen()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        // Kept from answering, or it could be drafted before the look at it.
        harness.World.CommitDrafts.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel { Commit.HasArrived: true });
        ThreadViewModel thread = harness.Ui.Run(() => (ThreadViewModel)shell.Workspace!.Current!);

        harness.Ui.Post(() =>
        {
            shell.SelectedDestination = RailDestination.Settings;
            thread.ChangesPanel.IsOpen = true;
        });
        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.IsDrafting, thread.Commit.DraftLine)).ShouldBe((true, false, string.Empty));

        harness.Ui.Run(() =>
        {
            shell.SelectedDestination = RailDestination.Workspace;
            return thread.Commit.IsDrafting;
        }).ShouldBeTrue();
    }

    /// <summary>The same for a thread that comes to be the one shown while Settings is on screen.</summary>
    [Fact]
    public async Task A_thread_chosen_while_settings_is_on_screen_drafts_nothing_until_the_workspace_is_back()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        harness.World.CommitDrafts.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel { Commit.HasArrived: true });
        ThreadViewModel before = harness.Ui.Run(() => (ThreadViewModel)shell.Workspace!.Current!);
        harness.Ui.Post(() =>
        {
            shell.SelectedDestination = RailDestination.Settings;
            before.ChangesPanel.IsOpen = true;
            shell.Workspace!.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new AllThreadsSelected())]));
            shell.Workspace.Apply(new WorkspaceDeltaBatch([new SelectionChanged(new ThreadSelected(Fixtures.MainThread))]));
        });
        ThreadViewModel thread = harness.Ui.Run(() => (ThreadViewModel)shell.Workspace!.Current!);
        await harness.Ui.Until(() => thread.Commit.HasArrived);

        thread.ShouldNotBeSameAs(before);
        harness.Ui.Run(() => (thread.ShowsCommit, thread.Commit.HasChanges, thread.Commit.IsDrafting)).ShouldBe((true, true, false));

        harness.Ui.Post(() => shell.SelectedDestination = RailDestination.Workspace);
        harness.Ui.Run(() => thread.Commit.IsDrafting).ShouldBeTrue();
    }

    /// <summary>Feature 0037, AC-15: a click on a thread's notification, from whichever destination is on screen.</summary>
    [Fact]
    public async Task A_notifications_click_moves_to_the_workspace_and_opens_its_thread()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.ThreadsNeedingYou == 1);
        harness.Ui.Post(() => shell.SelectedDestination = RailDestination.Settings);

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.WorkflowFileThread));

        harness.Ui.Run(() => shell.SelectedDestination).ShouldBe(RailDestination.Workspace);
        harness.World.Workspace.Selections.ShouldBe([new ThreadSelected(Fixtures.WorkflowFileThread)]);
    }

    /// <summary>Feature 0037, AC-15: any program on the session bus can name a thread; one Saffron does not list (deleted, or never one) changes nothing.</summary>
    [Fact]
    public async Task A_thread_that_is_not_listed_changes_neither_the_destination_nor_the_selection()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));

        // Before the engine is ready there is nothing to open.
        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.WorkflowFileThread));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.ThreadsNeedingYou == 1);
        harness.Ui.Post(() => shell.SelectedDestination = RailDestination.Settings);

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(new ThreadId("01a29c2dca937ab583fc17921c284204")));
        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(default));

        harness.Ui.Run(() => shell.SelectedDestination).ShouldBe(RailDestination.Settings);
        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_a_dialog_asks_something_a_notifications_click_opens_nothing_under_it()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.ThreadsNeedingYou == 1);
        harness.Ui.Post(() => _ = harness.Dialogs.ShowAsync(new DialogRequest("Delete this thread?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost)], FocusedButton: 0, CancelButton: 0)));

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.WorkflowFileThread));

        harness.World.Workspace.Selections.ShouldBeEmpty();
    }

    /// <summary>
    /// Infosec over feature 0037's stream C, L-3: with the Changes panel left open, a thread's diff would go to the model for a
    /// commit message as it is shown. Any program on the session bus can ask for it to be shown, so the draft waits for the user.
    /// </summary>
    [Fact]
    public async Task A_thread_opened_from_a_notification_sends_no_diff_for_a_draft_until_the_user_acts_in_the_window()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);
        await harness.Ui.RunAsync(() => shell.Workspace!.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => shell.Workspace?.Current is not ThreadViewModel);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.MainThread));
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel { Commit.HasArrived: true });

        harness.Ui.Run(() => (((ThreadViewModel)shell.Workspace!.Current!).ShowsCommit, ((ThreadViewModel)shell.Workspace!.Current!).Commit.IsDrafting)).ShouldBe((true, false));
        harness.World.CommitDrafts.Asked.ShouldBeEmpty();

        harness.Ui.Post(shell.UserActed);
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    /// <summary>Feature 0037, the join of streams B and C: from All threads and from a queued thread too, on any destination, and the rows are read no more.</summary>
    [Theory]
    [InlineData(false, RailDestination.Workspace)]
    [InlineData(false, RailDestination.Settings)]
    [InlineData(true, RailDestination.Workspace)]
    [InlineData(true, RailDestination.Settings)]
    public async Task Opened_from_a_notification_over_all_threads_or_a_queued_thread_the_draft_still_waits(bool overAQueuedThread, RailDestination destination)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        ThreadHeader queued = harness.World.Threads.HeaderOf(Fixtures.MainThread)! with { Id = Fixtures.QueuedThread, Title = "Waits", State = ThreadState.Queued, CanPause = false };
        harness.World.Threads.AddThread(queued, [new UserMessageItem(1, "Waits")], new ComposerState(SendBlock.Queued, []));
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);
        await harness.Ui.RunAsync(() => shell.Workspace!.ShowAllThreadsAsync());
        await harness.Ui.Until(() => shell.Workspace!.AllThreads.HasCap);
        if (overAQueuedThread)
        {
            harness.World.Workspace.Publish(new SelectionChanged(new ThreadSelected(Fixtures.QueuedThread)));
            await harness.Ui.Until(() => shell.Workspace?.OpenThread is { IsQueued: true });
        }

        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);
        harness.Ui.Post(() => shell.SelectedDestination = destination);

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.MainThread));
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel { Commit: { HasArrived: true, HasChanges: true } } open && open.Id == Fixtures.MainThread);

        await harness.World.Workspace.AllThreadsLeft.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.Ui.Run(() => (shell.ShowsWorkspace, shell.Workspace!.AllThreads.IsShown, shell.Workspace.OpenThread!.Commit.IsDrafting)).ShouldBe((true, false, false));
        harness.World.CommitDrafts.Asked.ShouldBeEmpty();
        harness.Ui.Post(shell.UserActed);
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    /// <summary>
    /// Infosec over the merged slice, L-2: two openings from outside at once, before the window has shown either. The one that shows
    /// last is held whatever was open and whichever arrives first, and the user's press lets the next thread go at once.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_openings_from_outside_at_once_hold_the_draft_of_the_one_shown_last(bool shownAndHeldFirst)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);
        await harness.Ui.RunAsync(() => shell.Workspace!.ShowAllThreadsAsync());
        await harness.Ui.Until(() => shell.Workspace!.IsAllThreads);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);
        if (shownAndHeldFirst)
        {
            await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.MainThread));
            await harness.Ui.Until(() => shell.Workspace?.OpenThread is { Commit.HasChanges: true });
        }

        TaskCompletionSource letMain = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Workspace.BeforeSelect = selection => selection is ThreadSelected { Id: var id } && id == Fixtures.MainThread ? letMain.Task : Task.CompletedTask;
        (Task main, Task other) = harness.Ui.Run(() =>
        {
            // Shown first: the other, then it again. Otherwise it is asked for first and arrives last.
            if (shownAndHeldFirst)
            {
                Task first = shell.OpenThreadAsync(Fixtures.WorkflowFileThread);
                return (shell.OpenThreadAsync(Fixtures.MainThread), first);
            }

            return (shell.OpenThreadAsync(Fixtures.MainThread), shell.OpenThreadAsync(Fixtures.WorkflowFileThread));
        });
        await other;
        await harness.Ui.Until(() => shell.Workspace?.OpenThread?.Id == Fixtures.WorkflowFileThread);
        letMain.SetResult();
        await main;
        await harness.Ui.Until(() => shell.Workspace?.OpenThread is { Commit: { HasArrived: true, HasChanges: true } } open && open.Id == Fixtures.MainThread);

        harness.Ui.Run(() => shell.Workspace!.OpenThread!.Commit.IsDrafting).ShouldBeFalse();
        harness.World.CommitDrafts.Asked.ShouldBeEmpty();
        harness.Ui.Post(shell.UserActed);
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    /// <summary>
    /// What ends the hold for the threads opened after it: a key or a press in the window, a command of the Commit panel, text put in its
    /// message box, or a thread
    /// picked in the side panel by a tool that presses nothing.
    /// </summary>
    [Theory]
    [InlineData("press")]
    [InlineData("press on all threads")]
    [InlineData("panel command")]
    [InlineData("typed text")]
    [InlineData("side panel")]
    public async Task Once_the_user_acts_the_next_thread_opened_is_drafted_for_at_once(string act)
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.OpenThread is not null);
        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.WorkflowFileThread));
        await harness.Ui.Until(() => shell.Workspace?.OpenThread?.Id == Fixtures.WorkflowFileThread);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);

        if (act == "side panel")
        {
            harness.Ui.Post(() =>
            {
                SidePanelEntry main = shell.Workspace!.Entries.First(entry => entry.Thread == Fixtures.MainThread);
                main.SelectCommand!.Execute(main);
            });
        }
        else
        {
            if (act == "press on all threads")
            {
                harness.World.Workspace.Publish(new SelectionChanged(new AllThreadsSelected()));
                await harness.Ui.Until(() => shell.Workspace!.IsAllThreads);
            }

            harness.Ui.Post(act switch
            {
                "panel command" => () => shell.Workspace!.OpenThread!.Commit.ViewWholeDiffCommand.Execute(null),
                "typed text" => () => shell.Workspace!.OpenThread!.Commit.Message = "My own message",
                _ => shell.UserActed,
            });
            harness.World.Workspace.Publish(new SelectionChanged(new ThreadSelected(Fixtures.MainThread)));
        }

        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    /// <summary>
    /// The thread the user opens by the rail and a row is asked for at once: only an opening from outside waits.
    /// </summary>
    [Fact]
    public async Task Opened_from_its_row_in_all_threads_it_is_drafted_for_at_once()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        harness.World.Workspace.PublishAllThreads(new AllThreadsRowChanged(new AllThreadsRow(Fixtures.MainThread, "Model calls behind a Provider", null, ThreadState.Done, ThreadStateReason.None, DateTimeOffset.UnixEpoch)));
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);
        await harness.Ui.RunAsync(() => shell.Workspace!.ShowAllThreadsAsync());
        await harness.Ui.Until(() => shell.Workspace!.AllThreads.Rows.Count > 0);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);

        await harness.Ui.RunAsync(() => shell.Workspace!.AllThreads.Rows.Rows.OfType<AllThreadsThread>().Single().OpenCommand.ExecuteAsync(null));

        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    /// <summary>The thread was on screen already, so nothing is held: neither then, nor when the user comes back to it.</summary>
    [Fact]
    public async Task A_notifications_click_on_the_open_thread_holds_no_draft_when_the_user_opens_it_again()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);

        await harness.Ui.RunAsync(() => shell.OpenThreadAsync(Fixtures.MainThread));
        await harness.Ui.RunAsync(() => shell.Workspace!.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => shell.Workspace?.Current is not ThreadViewModel);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);
        harness.World.Workspace.Publish(new SelectionChanged(new ThreadSelected(Fixtures.MainThread)));

        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }

    [Fact]
    public async Task A_thread_the_user_opens_with_the_panel_open_is_drafted_for_at_once()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.WsDone)!);
        (AppSession session, ShellViewModel shell, _) = harness.Ui.Run(() => Create(harness));
        await session.StartAsync(TestContext.Current.CancellationToken);
        await harness.Ui.Until(() => shell.Workspace?.Current is ThreadViewModel);
        await harness.Ui.RunAsync(() => shell.Workspace!.NewScratchpadThreadAsync());
        await harness.Ui.Until(() => shell.Workspace?.Current is not ThreadViewModel);
        harness.Ui.Post(() => shell.Workspace!.ChangesPanel.IsOpen = true);

        harness.World.Workspace.Publish(new SelectionChanged(new ThreadSelected(Fixtures.MainThread)));
        await harness.World.CommitDrafts.FirstAsked.Task.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);

        harness.World.CommitDrafts.Asked.ShouldBe([Fixtures.MainThread]);
    }
}

public sealed class EventLogViewModelTests
{
    [Fact]
    public async Task The_panel_lists_a_finished_turns_events_in_order_with_sizes_and_names_only()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.Main)!);
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, Fixtures.MainThread);

        harness.Ui.Post(() => log.Activate());
        await harness.Ui.Until(() => log.Rows.Count == 7);

        harness.Ui.Run(() => log.Rows.Rows.Select(row => row.Kind).ToList()).ShouldBe(["message", "state_changed", "step_started", "message", "usage", "step_finished", "state_changed"]);
        harness.Ui.Run(() => log.Rows[0].FieldsText).ShouldBe("role user · chars 104");
        harness.Ui.Run(() => log.Rows[0].SeqText).ShouldBe("1");
        harness.Ui.Run(() => log.Rows[0].TimeText).ShouldBe("09:14:01");
        harness.Ui.Run(() => log.Rows[4].FieldsText).ShouldBe("input 1204 · output 58 · cache_read 0 · cache_write 0");
    }

    [Fact]
    public void A_later_batch_appends_and_carries_the_current_has_older()
    {
        using Harness harness = new();
        using EventLogViewModel log = new(harness.World.Threads, harness.Ui, new ThreadId("t"));
        EventLogRow Row(long seq) => new(seq, DateTimeOffset.UnixEpoch, "message", null, []);

        harness.Ui.Post(() => log.Apply(new EventLogBatch(true, [Row(5)], HasOlder: true)));
        harness.Ui.Post(() => log.Apply(new EventLogBatch(false, [Row(6)], HasOlder: false)));

        harness.Ui.Run(() => log.Rows.Rows.Select(row => row.Seq).ToList()).ShouldBe([5, 6]);
        harness.Ui.Run(() => log.HasOlder).ShouldBeFalse();
    }
}

public sealed class SubscriptionTests
{
    /// <summary>
    /// The app has one <see cref="Subscription.Faulted"/>, and tests of the commit panel that run beside this one report to it too: it is
    /// this stream's own exception that must be there, once.
    /// </summary>
    [Fact]
    public async Task A_stream_that_throws_is_reported_and_ends_without_taking_the_caller_down()
    {
        TestDispatcher ui = new();
        List<int> applied = [];
        InvalidOperationException failure = new("the store went away");
        ConcurrentQueue<Exception> reported = new();
        Subscription.Faulted = reported.Enqueue;
        try
        {
            using Subscription subscription = Subscription.Start(_ => Broken(failure), ui, applied.Add);

            await subscription.Completion;
        }
        finally
        {
            Subscription.Faulted = null;
        }

        applied.ShouldBe([1]);
        reported.Count(exception => ReferenceEquals(exception, failure)).ShouldBe(1);
    }

#pragma warning disable CS1998 // An iterator that throws needs no await.
    private static async IAsyncEnumerable<int> Broken(Exception failure)
#pragma warning restore CS1998
    {
        yield return 1;
        throw failure;
    }
}

public sealed class FakesTests
{
    /// <summary>Feature 0037, the join: what the fakes answer where the engine was found to answer otherwise.</summary>
    [Fact]
    public async Task The_fakes_select_retry_and_drop_a_thread_as_the_engine_does()
    {
        CancellationToken cancel = TestContext.Current.CancellationToken;
        FakeWorld world = Fixtures.Create(Fixtures.WsAll)!;
        ThreadId unknown = new("not-listed");

        await world.Workspace.SelectAsync(new ThreadSelected(unknown), cancel);
        world.Workspace.Snapshot.Selection.ShouldBe(new AllThreadsSelected());
        (await world.Threads.StartNowAsync(unknown, cancel)).ShouldBe(SendBlock.None);
        (await world.Threads.RetryAsync(Fixtures.PrintOrderThread, null, cancel)).ShouldBe(SendBlock.ThreadBusy);

        // The waiting thread is no longer waiting: it leaves the list, and its row asks for nothing.
        world.Threads.Publish(Fixtures.MainThread, new HeaderChanged(world.Threads.HeaderOf(Fixtures.MainThread)! with { State = ThreadState.Working, Reason = ThreadStateReason.None }));
        world.Workspace.Snapshot.NeedsYou.ShouldBeEmpty();
        world.Workspace.AllThreads.Single(row => row.Id == Fixtures.MainThread).Asks.ShouldBe(WaitingFor.None);

        await world.Workspace.SelectAsync(new ThreadSelected(Fixtures.MainThread), cancel);
        await world.Threads.DeleteAsync(Fixtures.MainThread, cancel);
        world.Workspace.Snapshot.Selection.ShouldBe(new AllThreadsSelected());
    }

    private static readonly ThreadId Unknown = new("nobody");

    [Fact]
    public async Task An_unknown_thread_takes_commands_without_effect_and_reads_as_removed_or_empty()
    {
        FakeThreadService threads = new();

        await threads.DeleteAsync(Unknown, TestContext.Current.CancellationToken);
        await threads.PauseAsync(Unknown, TestContext.Current.CancellationToken);
        (await threads.SendAsync(Unknown, "x", TestContext.Current.CancellationToken)).ShouldBe(SendBlock.None);
        List<ThreadDeltaBatch> batches = [];
        await foreach (ThreadDeltaBatch batch in threads.ObserveAsync(Unknown, 10, TestContext.Current.CancellationToken))
        {
            batches.Add(batch);
        }

        batches.ShouldHaveSingleItem().Deltas.ShouldHaveSingleItem().ShouldBeOfType<ThreadRemoved>();
        (await threads.ReadOlderAsync(Unknown, 5, 10, TestContext.Current.CancellationToken)).Items.ShouldBeEmpty();
        (await threads.ReadOlderEventsAsync(Unknown, 5, 10, TestContext.Current.CancellationToken)).Rows.ShouldBeEmpty();
    }

    [Fact]
    public void Every_named_fixture_exists_and_an_unknown_name_or_screen_does_not()
    {
        foreach (string name in Fixtures.Names)
        {
            Fixtures.Create(name).ShouldNotBeNull(name);
        }

        Fixtures.Create("keychain-unavailable@providers")!.Screen.ShouldBe(FixtureScreen.Providers);
        Fixtures.Create("nope").ShouldBeNull();
        Fixtures.Create("Main@nowhere").ShouldBeNull();
    }

    [Fact]
    public void The_long_thread_fixture_holds_five_thousand_items()
    {
        FakeWorld world = Fixtures.Create(Fixtures.LongThread)!;

        world.Threads.ItemsOf(Fixtures.ScriptedThread).Count.ShouldBe(Fixtures.LongThreadItems);
    }

    [Fact]
    public async Task The_streaming_script_sends_at_most_thirty_batches_a_second_with_one_tail_append_each_and_all_the_text()
    {
        ManualTimeProvider time = new();
        FakeWorld world = Fixtures.Create(Fixtures.Streaming, time)!;
        world.Reply = null;
        using Harness harness = new(world);
        ScriptedBlock[] reply = [.. Enumerable.Repeat(Fixtures.ExampleReply, 5).SelectMany(blocks => blocks)];
        StreamScript script = new(world.Threads, time, Fixtures.ScriptedThread, reply);
        List<ThreadDeltaBatch> batches = [];
        using Subscription subscription = Subscription.Start(token => world.Threads.ObserveAsync(Fixtures.ScriptedThread, 10, token), harness.Ui, batches.Add);
        await harness.Ui.Until(() => batches.Count == 1);

        script.Start();
        List<int> perSecond = [];
        for (int second = 0; second < 10; second++)
        {
            int before = script.BatchesPublished;
            time.Advance(TimeSpan.FromSeconds(1));
            perSecond.Add(script.BatchesPublished - before);
        }

        await harness.Ui.Until(() => batches.Any(batch => batch.Deltas.OfType<MessageClosed>().Any()));

        perSecond[0].ShouldBe(30);
        perSecond.ShouldAllBe(count => count <= 30);
        batches.ShouldAllBe(batch => batch.Deltas.OfType<TailTextAppended>().Count() <= 1);
        string streamed = string.Concat(batches.SelectMany(batch => batch.Deltas.OfType<TailTextAppended>()).Select(tail => tail.Text));
        streamed.ShouldBe(string.Concat(reply.Select(block => block.Source)));
        AgentMessageItem message = world.Threads.ItemsOf(Fixtures.ScriptedThread).OfType<AgentMessageItem>().Last();
        message.Blocks.ShouldBe(reply.Select(block => block.Closed));
        message.IsStreaming.ShouldBeFalse();
        world.Threads.HeaderOf(Fixtures.ScriptedThread)!.State.ShouldBe(ThreadState.Done);
    }
}
