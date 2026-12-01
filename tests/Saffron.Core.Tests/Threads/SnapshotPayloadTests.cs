using System.Text.Json;
using Saffron.Core.Git;
using Saffron.Core.Providers;
using Saffron.Core.Threads;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Threads;

/// <summary>The <c>snapshot</c> event as it is stored (feature 0005, section 7.2), and the tidy-up an adapter may leave out (section 6.2).</summary>
public sealed class SnapshotPayloadTests
{
    [Fact]
    public void A_written_snapshot_is_stored_in_snake_case_with_its_number_and_commit()
    {
        SnapshotPayload payload = new(SnapshotKinds.AfterTurn, SnapshotOutcomes.Written, N: 3, Commit: "abc", Changed: true, Gap: false, SkippedLarge: 2, SkippedNested: 0, SkippedOther: 0);

        JsonSerializer.Serialize(payload, EventJson.Default.SnapshotPayload).ShouldBe(
            """{"kind":"after_turn","outcome":"written","n":3,"commit":"abc","changed":true,"gap":false,"skipped_large":2,"skipped_nested":0,"skipped_other":0}""");
    }

    [Fact]
    public void A_failed_snapshot_is_stored_with_its_code_and_no_number_or_commit()
    {
        SnapshotPayload payload = new(SnapshotKinds.BeforeTurn, SnapshotOutcomes.Failed, Code: SnapshotCodes.TimedOut);

        string json = JsonSerializer.Serialize(payload, EventJson.Default.SnapshotPayload);

        json.ShouldBe("""{"kind":"before_turn","outcome":"failed","code":"timed_out"}""");
        JsonSerializer.Deserialize(json, EventJson.Default.SnapshotPayload).ShouldBe(payload);
    }

    [Fact]
    public void The_snapshot_kind_is_not_a_row_of_the_thread_view()
    {
        EventKinds.Snapshot.ShouldBe("snapshot");
        EventKinds.Items.ShouldNotContain(EventKinds.Snapshot);
    }

    [Fact]
    public async Task An_adapter_that_leaves_no_leftovers_has_nothing_to_tidy()
    {
        IProvider provider = new ScriptedProvider();

        await provider.TidyAsync(new SessionDataRef(null, "/w", "/state", "t1"), TestContext.Current.CancellationToken);
    }
}
