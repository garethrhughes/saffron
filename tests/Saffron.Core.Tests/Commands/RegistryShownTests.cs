using Saffron.Contracts.Threads;
using Saffron.Core.Commands.Registry;
using Saffron.Core.Storage;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Commands;

/// <summary>
/// Feature 0025, AC-10: what a run's row is given of the hosts its proxy reached and refused: each list distinct, cleaned of
/// hidden characters as the program name is (feature 0023), and cut to its first 10 names with a count of the rest; kept in the
/// run's result event and read back from it; nothing when the run had no proxy or the proxy saw no request.
/// </summary>
public sealed class RegistryShownTests
{
    private static RegistryTally Tally(IReadOnlyList<string> reached, IReadOnlyList<string> refused) =>
        RegistryTally.None with { Reached = reached, Refused = refused };

    [Fact]
    public void Both_lists_are_given_in_the_order_they_were_seen()
    {
        RegistryUse use = RegistryShown.From(Tally(["registry.npmjs.org", "pypi.org"], ["example.com"]))!;

        (string.Join(",", use.Reached), use.ReachedMore, string.Join(",", use.Refused), use.RefusedMore).ShouldBe(("registry.npmjs.org,pypi.org", 0, "example.com", 0));
    }

    [Fact]
    public void Each_list_is_cut_to_ten_names_and_counts_the_rest()
    {
        string[] many = [.. Enumerable.Range(1, 13).Select(index => "h" + index + ".example")];

        RegistryUse use = RegistryShown.From(Tally(many, []))!;

        (use.Reached.Count, use.Reached[^1], use.ReachedMore).ShouldBe((10, "h10.example", 3));
    }

    [Fact]
    public void A_name_is_cleaned_of_hidden_characters_and_the_list_kept_distinct_after()
    {
        RegistryUse use = RegistryShown.From(Tally([], ["a​b.example", "a‌b.example"]))!;

        (string.Join(",", use.Refused), use.RefusedMore).ShouldBe(("a�b.example", 0));
    }

    [Fact]
    public void Without_a_proxy_or_a_request_there_is_nothing()
    {
        (RegistryShown.From(null), RegistryShown.From(RegistryTally.None)).ShouldBe((null, null));
    }

    [Fact]
    public void A_results_registries_are_read_back_from_its_event()
    {
        ToolCallItem call = new(5, "run", ToolKind.Command, "npm ci", ToolCallStatus.Running, Tail: null);
        const string Payload = """{"call_id":"c1","outcome":"succeeded","output_chars":0,"output_truncated":false,"omitted_blocks":0,"reached":["registry.npmjs.org"],"reached_more":2,"refused":["example.com"]}""";

        RegistryUse use = EventProjection.WithResult(call, new StoredEvent("t", 6, null, "tool_result", DateTimeOffset.UnixEpoch, Payload, RefSeq: 5)).Registries!;

        (string.Join(",", use.Reached), use.ReachedMore, string.Join(",", use.Refused), use.RefusedMore).ShouldBe(("registry.npmjs.org", 2, "example.com", 0));
    }

    [Fact]
    public void A_result_without_them_reads_back_as_none()
    {
        ToolCallItem call = new(5, "run", ToolKind.Command, "npm ci", ToolCallStatus.Running, Tail: null);
        const string Payload = """{"call_id":"c1","outcome":"succeeded","output_chars":0,"output_truncated":false,"omitted_blocks":0}""";

        EventProjection.WithResult(call, new StoredEvent("t", 6, null, "tool_result", DateTimeOffset.UnixEpoch, Payload, RefSeq: 5)).Registries.ShouldBeNull();
    }
}
