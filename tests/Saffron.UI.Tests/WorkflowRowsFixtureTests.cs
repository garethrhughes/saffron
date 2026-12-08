using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The fixture the geometry check draws WorkflowRows' step headers from (DQ-150): a working workflow thread with a step
/// header in each state, each line named once.
/// </summary>
public sealed class WorkflowRowsFixtureTests
{
    [Fact]
    public async Task The_fixture_is_listed_and_draws_a_step_header_in_every_state_once()
    {
        Fixtures.Names.ShouldContain(Fixtures.WorkflowRows);
        using Harness harness = new(Fixtures.Create(Fixtures.WorkflowRows)!);
        using ThreadViewModel thread = new(harness.Services, Fixtures.MainThread);

        harness.Ui.Post(() => thread.Activate());
        await harness.Ui.Until(() => thread.Rows.Rows.OfType<StepHeaderRow>().Count() == 5);

        harness.Ui.Run(() => thread.Rows.Rows.OfType<StepHeaderRow>().Select(TranscriptRowTemplate.StepLineId).ToList()).ShouldBe(
        [
            "div:step-header-handed-off", "div:step-header-done", "div:step-header-failed", "div:step-header-none", "div:step-header-working",
        ]);
    }
}
