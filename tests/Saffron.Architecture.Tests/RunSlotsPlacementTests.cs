using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0037, AC-1 (ADR 0077 point 5): a slot follows the thread's state. The state has one setter, which tells the slots, and
/// besides it only a claim (a start, the queue's loop) and a removal (a start that failed, a deletion) change them. A writer of the
/// state that had to remember a release of its own would, one day, not.
/// </summary>
public sealed partial class RunSlotsPlacementTests
{
    private const string CatalogFile = "src/Saffron.Core/Threads/ThreadCatalog.cs";

    [GeneratedRegex(@"\b[Ss]lots\s*\.\s*(Follow|Claim|Remove)\(")]
    private static partial Regex Change();

    [GeneratedRegex(@"\b_state\s*=[^=>]")]
    private static partial Regex StateWritten();

    [Fact]
    public void Only_the_states_setter_a_claim_and_a_removal_change_the_slots()
    {
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(RepositoryRoot.Combine("src", "Saffron.Core"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/');
            if (!relative.Contains("/obj/", StringComparison.Ordinal))
            {
                found.AddRange(Change().Matches(File.ReadAllText(file)).Select(match => $"{Path.GetFileName(relative)}: {match.Groups[1].Value}"));
            }
        }

        found.Order(StringComparer.Ordinal).ShouldBe(
        [
            // The setter, and a refused deletion telling the state again.
            "ThreadCatalog.cs: Follow", "ThreadCatalog.cs: Follow",
            // A queued thread as its deletion begins, and any thread once it is deleted.
            "ThreadEngine.Deletion.cs: Remove", "ThreadEngine.Deletion.cs: Remove",
            // The queue's loop.
            "ThreadEngine.Queue.cs: Claim",
            // A start, and a start whose write failed.
            "ThreadEngine.cs: Claim", "ThreadEngine.cs: Remove",
        ]);
    }

    [Fact]
    public void A_threads_state_is_written_in_its_setter_alone_and_tells_the_slots()
    {
        string entry = File.ReadAllText(RepositoryRoot.Combine(CatalogFile.Split('/')));
        entry = entry[entry.IndexOf("class ThreadEntry(", StringComparison.Ordinal)..];

        StateWritten().Count(entry).ShouldBe(1);
        Regex.Replace(entry, @"\s+", " ").ShouldContain("set { _state = value; if (value != ThreadState.Stopped) { StoppedByUser = false; } slots.Follow(this, value); }");
    }
}
