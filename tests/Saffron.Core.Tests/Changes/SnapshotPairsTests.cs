using Saffron.Contracts.Changes;
using Saffron.Core.Changes;
using Saffron.Core.Git;
using Saffron.Core.Storage;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Changes;

/// <summary>Feature 0005, section 5 (AC-3): which two snapshots each scope compares.</summary>
public sealed class SnapshotPairsTests
{
    private const string B = SnapshotKinds.Baseline;
    private const string L = SnapshotKinds.LateBaseline;
    private const string M = SnapshotKinds.BeforeTurn;
    private const string A = SnapshotKinds.AfterTurn;

    public static TheoryData<string, string[], int?, int?, int?, int?> Table => new()
    {
        // name, kinds in n order, This round from and to, Whole thread from and to
        { "nothing recorded", [], null, null, null, null },
        { "a baseline and the first turn still running", [B], null, null, null, null },
        { "one turn", [B, A], 0, 1, 0, 1 },
        { "three turns", [B, A, A, A], 2, 3, 0, 3 },
        { "a marker between two turns", [B, A, M, A], 2, 3, 0, 3 },
        { "a working thread: the marker is not a round's end", [B, A, M], 0, 1, 0, 2 },
        { "a late baseline alone", [L], null, null, null, null },
        { "a late baseline and a turn", [L, A], 0, 1, 0, 1 },
        { "a late baseline, then a marker while a turn runs", [L, M], null, null, 0, 1 },
        { "a gap: a marker that follows a failed attempt", [B, A, M, A, M, A], 4, 5, 0, 5 },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Each_scope_compares_its_two_snapshots(string name, string[] kinds, int? roundFrom, int? roundTo, int? wholeFrom, int? wholeTo)
    {
        List<SnapshotRecord> rows = [.. kinds.Select((kind, n) => Row(n, kind))];

        SnapshotPair? round = SnapshotPairs.For(ChangesScope.ThisRound, rows);
        SnapshotPair? whole = SnapshotPairs.For(ChangesScope.WholeThread, rows);

        (round?.From.N, round?.To.N).ShouldBe((roundFrom, roundTo), name);
        (whole?.From.N, whole?.To.N).ShouldBe((wholeFrom, wholeTo), name);
    }

    [Fact]
    public void This_round_starts_at_the_marker_when_the_folder_moved_between_turns()
    {
        List<SnapshotRecord> rows = [Row(0, B), Row(1, A), Row(2, M), Row(3, A)];

        SnapshotPair round = SnapshotPairs.For(ChangesScope.ThisRound, rows).ShouldNotBeNull();

        (round.From.Kind, round.To.Kind).ShouldBe((M, A));
    }

    /// <summary>Feature 0051, AC-14: what a step's check takes the thread to have changed.</summary>
    [Fact]
    public void A_step_starts_from_its_own_snapshot_or_the_newest_when_it_needed_none()
    {
        SnapshotRecord baseline = Row(0, B);
        SnapshotRecord own = Row(1, M) with { StepExecutionId = "check" };
        SnapshotRecord later = Row(2, A) with { StepExecutionId = "other" };

        SnapshotPairs.AtStart([baseline, own], "check").ShouldBe(new SnapshotPair(baseline, own));
        SnapshotPairs.AtStart([baseline, own, later], null).ShouldBe(new SnapshotPair(baseline, later));
        SnapshotPairs.AtStart([baseline], null).ShouldBe(new SnapshotPair(baseline, baseline));

        SnapshotPairs.AtStart([baseline, own, later], "check").ShouldBeNull("the newest isn't this step's");
        SnapshotPairs.AtStart([baseline, Row(1, M)], "check").ShouldBeNull("the newest says no step");
        SnapshotPairs.AtStart([Row(0, L), own], "check").ShouldBeNull("what changed before a late baseline isn't known");
        SnapshotPairs.AtStart([], null).ShouldBeNull();
    }

    private static SnapshotRecord Row(int n, string kind) => new(
        "t1", n, kind, new string((char)('a' + n), 40), new string((char)('k' + n), 40), null, null, n + 1, Gap: false, SnapshotSkips.None,
        DateTimeOffset.FromUnixTimeSeconds(1_800_000_000 + n));
}
