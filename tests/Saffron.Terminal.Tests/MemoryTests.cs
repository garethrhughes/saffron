using Shouldly;
using Xunit;

namespace Saffron.Terminal.Tests;

/// <summary>What is measured of the whole process, with no other test beside it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MeasuresMemory
{
    public const string Name = "Measures memory";
}

[Collection(MeasuresMemory.Name)]
public sealed class MemoryTests
{
    private const string E = "\u001b";

    /// <summary>AC-7a: links without end.</summary>
    [Fact]
    public void Links_without_end_are_not_kept()
    {
        using ScreenProbe probe = new();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int link = 0; link < 200; link++)
        {
            probe.Print(string.Concat(Enumerable.Range(0, 100).Select(index => $"\r{E}]8;;https://example.invalid/{link}/{index}/{new string('x', 900)}{E}\\l")));
        }

        (GC.GetTotalMemory(forceFullCollection: true) - before).ShouldBeLessThan(4 * 1024 * 1024);
        GC.KeepAlive(probe);
    }
}
