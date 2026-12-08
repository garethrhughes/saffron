using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Owner, 2026-12-08 (feature 0016, DQ-183): at a failed or stopped <c>run</c> or <c>report</c> step the composer cannot send,
/// and the line above it says what can be done; at a stopped one the line carries Run it again. The draft stays.
/// </summary>
public sealed class OwnStepComposerTests : IDisposable
{
    private static readonly ThreadId Id = new("t1");

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private ThreadViewModel Shown(ThreadState state, SendBlock block)
    {
        ThreadHeader header = new(Id, "Checked", new ThreadLocation(ThreadLocationKind.Scratchpad, "Scratchpad"), state, ThreadStateReason.None, CanPause: false);
        ThreadItem[] items = [new UserMessageItem(1, "Make the tests pass")];
        ComposerState composer = new(block, []);
        _harness.World.Threads.AddThread(header, items, composer);
        ThreadViewModel thread = new(_harness.Services, Id);
        _harness.Ui.Post(() => thread.Apply(new ThreadDeltaBatch([new ThreadReset(new ThreadSnapshot(header, items, 1, HasOlder: false, composer))])));
        return thread;
    }

    [Fact]
    public void At_a_failed_own_step_the_composer_cannot_send_and_the_line_says_to_use_Retry_or_Stop()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(ThreadState.Failed, SendBlock.RetryOwnStep));
        _harness.Ui.Post(() => thread.Composer.Text = "Just run it");

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldBe(RunSentences.ForBlock(SendBlock.RetryOwnStep, ProviderWords.Unknown));
        _harness.Ui.Run(() => thread.Composer.BlockSentence).ShouldContain("Retry");
        _harness.Ui.Run(() => thread.Composer.OffersRunAgain).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.OffersProviders).ShouldBeFalse();
    }

    [Fact]
    public async Task At_a_stopped_own_step_Run_it_again_retries_the_step_and_the_draft_is_kept()
    {
        ThreadViewModel thread = _harness.Ui.Run(() => Shown(ThreadState.Stopped, SendBlock.RunOwnStepAgain));
        _harness.Ui.Post(() => thread.Composer.Text = "Just run it");

        _harness.Ui.Run(() => thread.Composer.CanSubmit).ShouldBeFalse();
        _harness.Ui.Run(() => thread.Composer.HasBlockSentence).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Composer.OffersRunAgain).ShouldBeTrue();
        _harness.Ui.Run(() => thread.Composer.RunAgainText).ShouldBe("Run it again");
        _harness.Ui.Run(() => thread.Composer.OffersProviders).ShouldBeFalse();

        await _harness.Ui.RunAsync(() => thread.Composer.RunAgainCommand!.ExecuteAsync(null));

        _harness.World.Threads.Retries.ShouldBe([(Id, (string?)null)]);
        _harness.World.Threads.Sends.ShouldBeEmpty();
        _harness.Ui.Run(() => thread.Composer.Text).ShouldBe("Just run it");
    }
}
