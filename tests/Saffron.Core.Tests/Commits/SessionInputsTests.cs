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
        SessionInputs inputs = new(new HashSet<string>());
        inputs.Started("one", Start(begins: true));
        inputs.Finished("one", 5, new StepFinishedPayload(StepOutcomes.Completed));
        inputs.Started("two", Start(begins: true, resumed: true));
        inputs.Finished("two", 9, new StepFinishedPayload(StepOutcomes.Failed, SessionBegan: true));
        inputs.Started("three", Start(resumed: true));
        inputs.Finished("three", 12, new StepFinishedPayload(StepOutcomes.Completed));

        (inputs.SeqOf("one"), inputs.SeqOf("two"), inputs.SeqOf("three")).ShouldBe((5, null, null));
    }

    /// <summary>
    /// The second start was killed. A fresh step that begins has dropped its earlier session, so a session that is there had what it was
    /// sent; one that was given everything again in the session it had may not have.
    /// </summary>
    [Theory]
    [InlineData(true, true, 9L)]
    [InlineData(true, false, null)]
    [InlineData(false, true, null)]
    public void After_a_kill_only_a_fresh_step_that_began_is_known_to_have_had_its_input(bool fresh, bool begins, long? input)
    {
        SessionInputs inputs = new(new HashSet<string>(fresh ? ["review"] : []));
        inputs.Started("one", Start(begins: true));
        inputs.Finished("one", 5, new StepFinishedPayload(StepOutcomes.Failed, SessionBegan: true));
        inputs.Started("two", begins ? Start(begins: true) : Start(resumed: false));
        inputs.Finished(null, 9, new StepFinishedPayload(StepOutcomes.Interrupted));
        inputs.Started("three", Start(resumed: true));
        inputs.Finished("three", 12, new StepFinishedPayload(StepOutcomes.Completed));

        inputs.SeqOf("three").ShouldBe(input);
    }

    private static StepStartedPayload Start(bool? begins = null, bool? resumed = null) => new("reviewer", "default", "r", Step: "review", Begins: begins, Resumed: resumed);
}
