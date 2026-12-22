using Saffron.Contracts.Threads;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0037, AC-9 and AC-13: what the form's line and a queued thread's composer say (DQ-264, DQ-265, provisional).</summary>
public sealed class QueuedSentencesTests
{
    [Theory]
    [InlineData(0, "Waits in Queued behind the threads before it.")]
    [InlineData(1, "Waits in Queued until a running thread finishes.")]
    [InlineData(4, "Waits in Queued until a running thread finishes.")]
    public void The_line_says_the_thread_would_wait_when_there_is_no_free_slot(int others, string line)
    {
        RunSentences.RunsLine(others, wouldQueue: true).ShouldBe(line);
    }

    [Fact]
    public void A_queued_threads_composer_says_why_it_takes_no_message()
    {
        RunSentences.ForBlock(SendBlock.Queued, ProviderWords.Unknown).ShouldBe("This thread is queued. It starts when a running thread finishes.");
    }

    [Fact]
    public void The_queue_is_not_fixed_on_the_providers_page()
    {
        RunSentences.BlockLeadsToProviders(SendBlock.Queued).ShouldBeFalse();
    }
}
