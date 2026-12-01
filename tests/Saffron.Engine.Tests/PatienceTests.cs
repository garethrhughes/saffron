using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Review round 2, N4 (feature 0005, section 14.3): a wait that fails on the shortened limit says that it was shortened
/// and which wait ran out first. Only the sentence is tested: making a wait run out here would shorten every other
/// test's limit in this process.
/// </summary>
public sealed class PatienceTests
{
    [Fact]
    public void A_wait_that_ran_out_on_the_shortened_limit_says_so_and_names_the_first()
    {
        string said = Patience.Message("3 snapshot events", TimeSpan.FromSeconds(3), "SomeTests.The_first_to_fail: the capture of the turn's end");

        said.ShouldBe(
            "Not within 3 s: 3 snapshot events. The limit was shortened from 20 s because an earlier wait in this run had already run out: SomeTests.The_first_to_fail: the capture of the turn's end.");
    }

    [Fact]
    public void The_first_wait_to_run_out_and_one_with_a_limit_of_its_own_say_only_what_they_waited_for()
    {
        Patience.Message("3 snapshot events", TimeSpan.FromSeconds(20), first: null).ShouldBe("Not within 20 s: 3 snapshot events.");
        Patience.Message("the list", TimeSpan.FromSeconds(10), "an earlier wait").ShouldBe("Not within 10 s: the list.");
    }

    [Fact]
    public void The_fixture_tells_patience_how_to_name_the_running_test()
    {
        _ = new EngineFixture().Root;

        Patience.TestName.ShouldNotBeNull().Invoke().ShouldNotBeNull().ShouldContain(nameof(The_fixture_tells_patience_how_to_name_the_running_test));
    }
}
