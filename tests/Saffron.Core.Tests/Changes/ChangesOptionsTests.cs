using Saffron.Core.Changes;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Changes;

/// <summary>Feature 0005, sections 6.1 and 8.3 (O-8, O-9): the engine's bounds, and that a bound which is not one is refused at start.</summary>
public sealed class ChangesOptionsTests
{
    [Fact]
    public void The_bounds_are_the_designs()
    {
        ChangesOptions options = new();

        (options.BaselineBudget, options.BeforeTurnBudget, options.AfterTurnBudget).ShouldBe((TimeSpan.FromSeconds(120), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(120)));
        (options.TreeChangingRetryDelay, options.QuitGrace).ShouldBe((TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)));
        (options.MostFiles, options.MostBlobBytes, options.MostLines, options.MostPatchBytes, options.MostLineCharacters).ShouldBe((2000, 1024 * 1024, 20_000, 8 * 1024 * 1024, 2000));
        (options.FirstBatchLines, options.BatchLines, options.BatchesPerSecond).ShouldBe((500, 2000, 30));
        Should.NotThrow(options.Validate);
    }

    public static TheoryData<ChangesOptions> NotBounds =>
    [
        new ChangesOptions { BaselineBudget = TimeSpan.Zero },
        new ChangesOptions { BeforeTurnBudget = TimeSpan.Zero },
        new ChangesOptions { AfterTurnBudget = TimeSpan.FromSeconds(-1) },
        new ChangesOptions { TreeChangingRetryDelay = TimeSpan.FromSeconds(-1) },
        new ChangesOptions { QuitGrace = TimeSpan.FromSeconds(-1) },
        new ChangesOptions { MostFiles = 0 },
        new ChangesOptions { MostBlobBytes = 0 },
        new ChangesOptions { MostLines = 0 },
        new ChangesOptions { MostPatchBytes = 0 },
        new ChangesOptions { MostLineCharacters = 0 },
        new ChangesOptions { FirstBatchLines = 0 },
        new ChangesOptions { BatchLines = 0 },
        new ChangesOptions { BatchesPerSecond = 0 },
    ];

    [Theory]
    [MemberData(nameof(NotBounds))]
    public void A_bound_that_is_not_positive_is_refused(ChangesOptions options) =>
        Should.Throw<ArgumentOutOfRangeException>(options.Validate);
}
