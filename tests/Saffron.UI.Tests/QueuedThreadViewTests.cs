using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-13: an open queued thread shows that it is queued, why it waits, and Start now (DQ-264, provisional).</summary>
public sealed class QueuedThreadViewTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");

    private readonly Harness _harness = new();
    private readonly ThreadHeader _header = new(Id, "Waits", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), ThreadState.Queued, ThreadStateReason.None, CanPause: false);

    public void Dispose() => _harness.Dispose();

    private ThreadViewModel Shown()
    {
        ThreadItem[] items = [new UserMessageItem(1, "Sweep the provider layer")];
        ComposerState composer = new(SendBlock.Queued, []);
        _harness.World.Threads.AddThread(_header, items, composer);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(_header, items, 1, HasOlder: false, composer))])));
        return thread;
    }

    [Fact]
    public void It_says_it_is_queued_why_it_waits_and_offers_start_now_beside_a_kept_draft()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        _harness.Ui.Post(() => thread.Composer.Text = "And the adapters");

        _harness.Ui.Run(() => (thread.ActivityText, thread.IsQueued, thread.ShowsActivityDot)).ShouldBe(("Queued", true, false));
        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe(RunSentences.QueuedThread);
        _harness.Ui.Run(() => (thread.Composer.OffersStartNow, thread.Composer.StartNowText)).ShouldBe((true, "Start now"));
        _harness.Ui.Run(() => (thread.Composer.OffersProviders, thread.Composer.OffersRunAgain, thread.Composer.CanSubmit)).ShouldBe((false, false, false));
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("And the adapters");
    }

    [Fact]
    public void A_queue_the_provider_holds_says_so_and_leads_to_the_providers()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ComposerChanged(new ComposerState(SendBlock.Queued, [], SendBlock.SecretStoreLocked))])));

        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe("This thread is queued. Waits: your keychain is locked.");
        _harness.Ui.Run(() => (thread.Composer.OffersProviders, thread.Composer.OffersStartNow)).ShouldBe((true, true));

        List<string?> changed = [];
        _harness.Ui.Post(() => thread.Composer.PropertyChanged += (_, args) => changed.Add(args.PropertyName));
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ComposerChanged(new ComposerState(SendBlock.Queued, []))])));

        _harness.Ui.Run(() => (thread.Composer.BlockSentence, thread.Composer.OffersProviders)).ShouldBe((RunSentences.QueuedThread, false));
        changed.ShouldContain(nameof(ComposerViewModel.BlockSentence));
        changed.ShouldContain(nameof(ComposerViewModel.OffersProviders));
    }

    [Fact]
    public async Task The_composer_draws_start_now_for_a_queued_thread_and_only_then()
    {
        PopoverHeightTests.Prepare();
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        ContentButton start = _harness.Ui.Run(() =>
        {
            ComposerView view = new() { BindingContext = thread.Composer };
            return ((IVisualTreeElement)view).GetVisualTreeDescendants().OfType<ContentButton>().Single(button => DesignId.GetId(button) == "button:Start now");
        });
        (start.IsVisible, SemanticProperties.GetDescription(start)).ShouldBe((true, "Start now"));

        await _harness.Ui.RunAsync(() => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)start.Command!).ExecuteAsync(null));
        _harness.World.Threads.NowStarts.ShouldBe([Id]);

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(_header with { State = ThreadState.Working })])));
        start.IsVisible.ShouldBeFalse();
    }

    [Fact]
    public async Task The_second_click_of_a_double_click_on_its_row_does_not_start_it_but_a_key_does()
    {
        // Infosec over the merged slice, I-1: the first click opened the thread, and Start now appeared under the pointer.
        PopoverHeightTests.Prepare();
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        ContentButton start = _harness.Ui.Run(() =>
            ((IVisualTreeElement)new ComposerView { BindingContext = thread.Composer }).GetVisualTreeDescendants().OfType<ContentButton>().Single(button => DesignId.GetId(button) == "button:Start now"));

        _harness.Ui.Post(start.Activate);
        _harness.Ui.Run(() => thread.Composer.StartNowCommand!.ExecutionTask).ShouldBeNull();

        // A header told again does not move the button.
        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(_header with { Title = "Named" })])));
        _harness.TakesPress(thread.Composer.AcceptsStartNowPress).ShouldBe((true, false));
        _harness.Ui.Post(start.Activate);
        await (_harness.Ui.Run(() => thread.Composer.StartNowCommand!.ExecutionTask) ?? Task.FromException(new InvalidOperationException("It was not pressed.")));
        _harness.World.Threads.NowStarts.ShouldBe([Id]);

        // Queued again: it appears again. A key is never held back.
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(_header with { State = ThreadState.Working }), new HeaderChanged(_header)])));
        _harness.Ui.Run(() => start.AcceptsPointerPress!()).ShouldBeFalse();
        _harness.Ui.Post(start.ActivateFromKeyboard);
        await (_harness.Ui.Run(() => thread.Composer.StartNowCommand!.ExecutionTask) ?? Task.FromException(new InvalidOperationException("It was not pressed.")));
        _harness.World.Threads.NowStarts.ShouldBe([Id, Id]);
    }

    [Fact]
    public async Task One_paused_since_saffron_was_opened_says_so_and_offers_start_now_and_resume_queue()
    {
        PopoverHeightTests.Prepare();
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        ContentButton[] buttons = _harness.Ui.Run(() => ((IVisualTreeElement)new ComposerView { BindingContext = thread.Composer }).GetVisualTreeDescendants().OfType<ContentButton>().ToArray());
        ContentButton start = buttons.Single(button => DesignId.GetId(button) == "button:Start now");
        ContentButton resume = buttons.Single(button => DesignId.GetId(button) == "button:Resume queue");
        resume.IsVisible.ShouldBeFalse();
        _harness.Time.Advance(CardPointerGuard.Length);

        Told(SendBlock.PausedSinceReopened);

        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe("This thread is paused. It was queued when Saffron closed.");
        (start.IsVisible, resume.IsVisible, SemanticProperties.GetDescription(resume)).ShouldBe((true, true, "Resume queue"));
        _harness.Ui.Run(() => (thread.Composer.OffersProviders, thread.Composer.CanSubmit)).ShouldBe((false, false));

        // The button has just come, and moved the one beside it: the second click of a double click acts on neither.
        _harness.Ui.Post(resume.Activate);
        _harness.Ui.Post(start.Activate);
        _harness.Ui.Run(() => (thread.Composer.ResumeQueueCommand!.ExecutionTask, thread.Composer.StartNowCommand!.ExecutionTask)).ShouldBe((null, null));

        _harness.Time.Advance(CardPointerGuard.Length);
        _harness.Ui.Post(resume.Activate);
        await (_harness.Ui.Run(() => thread.Composer.ResumeQueueCommand!.ExecutionTask) ?? Task.FromException(new InvalidOperationException("It was not pressed.")));
        _harness.World.Threads.Resumes.ShouldBe(1);

        Told(SendBlock.None);
        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe(RunSentences.QueuedThread);
        (start.IsVisible, resume.IsVisible).ShouldBe((true, false));
        start.AcceptsPointerPress!().ShouldBeFalse();

        void Told(SendBlock block) => _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ComposerChanged(new ComposerState(SendBlock.Queued, [], block))])));
    }

    [Fact]
    public async Task Start_now_begins_it()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);

        await _harness.Ui.RunAsync(() => thread.Composer.StartNowCommand!.ExecuteAsync(null));

        _harness.World.Threads.NowStarts.ShouldBe([Id]);
    }

    [Fact]
    public async Task A_refused_start_now_says_what_blocks_it_and_can_be_pressed_again()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        _harness.World.Threads.StartNowResult = SendBlock.CredentialMissing;

        await _harness.Ui.RunAsync(() => thread.Composer.StartNowCommand!.ExecuteAsync(null));

        _harness.Ui.Run(() => thread.Composer.Block).ShouldBe(SendBlock.CredentialMissing);
        _harness.Ui.Run(() => (thread.Composer.OffersProviders, thread.Composer.OffersStartNow)).ShouldBe((true, true));
        _harness.Ui.Run(() => (thread.Composer.HasBlockSentence, thread.Composer.ShowsFirstRunCard)).ShouldBe((true, false));
    }

    [Fact]
    public async Task A_thread_that_began_by_itself_meanwhile_is_not_called_refused()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);
        _harness.World.Threads.StartNowResult = SendBlock.ThreadBusy;

        await _harness.Ui.RunAsync(() => thread.Composer.StartNowCommand!.ExecuteAsync(null));

        _harness.Ui.Run(() => thread.Composer.Block).ShouldBe(SendBlock.Queued);
    }

    [Fact]
    public void Once_it_works_nothing_says_queued()
    {
        ThreadViewModel thread = _harness.Ui.Run(Shown);

        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new HeaderChanged(_header with { State = ThreadState.Working }), new ComposerChanged(new ComposerState(SendBlock.ThreadBusy, []))])));

        _harness.Ui.Run(() => (thread.IsQueued, thread.ActivityText, thread.Composer.OffersStartNow)).ShouldBe((false, "Thinking", false));
    }
}
