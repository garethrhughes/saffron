using Saffron.Core.Commits;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commits;

/// <summary>ADR 0065, point 4: which execution's input a session holds. The cases the engine runs are in <c>RetriedReviewTests</c>.</summary>
public sealed class SessionInputsTests
{
    /// <summary>No path sends a step that begins only words; were one to, what it was given is not known, for it and what goes on from it.</summary>
    [Fact]
    public void A_step_that_began_with_only_words_has_no_known_input()
    {
        SessionInputs inputs = new();
        inputs.Started("one", Start(begins: true));
        inputs.Finished("one", 5, new StepFinishedPayload(StepOutcomes.Completed));
        inputs.Started("two", Start(begins: true, resumed: true));
        inputs.Finished("two", 9, new StepFinishedPayload(StepOutcomes.Failed, SessionBegan: true));
        inputs.Started("three", Start(resumed: true));
        inputs.Finished("three", 12, new StepFinishedPayload(StepOutcomes.Completed));

        (inputs.SeqOf("one"), inputs.SeqOf("two"), inputs.SeqOf("three")).ShouldBe((5, null, null));
    }

    private static StepStartedPayload Start(bool? begins = null, bool? resumed = null) => new("reviewer", "default", "r", Step: "review", Begins: begins, Resumed: resumed);
}
