namespace Saffron.Core.Providers;

/// <summary>One full run of Saffron's test of the checker, over its whole set (feature 0046, AC-20; ADR 0086, point 11). It ships in the adapter: no setting or file can add one.</summary>
/// <param name="Model">The exact model, as the provider's replies named it. Never an alias.</param>
/// <param name="InstructionsId">What names the instructions it was given (<see cref="Threads.CheckerQuestion.InstructionsId"/>).</param>
/// <param name="WayOfCalling">As <see cref="CheckerSupport.WayOfCalling"/>, then.</param>
public sealed record CheckerTest(string Model, string InstructionsId, int WayOfCalling, DateOnly On, bool Passed);

/// <summary>
/// What an adapter says of its <see cref="IProvider.CheckAsync"/> (feature 0046; ADR 0086, point 11). An adapter offers it only when the call has no tools, the provider's
/// own included, no memory, and Saffron's instructions apart from the message.
/// </summary>
/// <param name="WayOfCalling">
/// A number for how the adapter makes the call: its flags, its settings and the form of what it sends. It goes up with any change to them, and no earlier test then counts.
/// </param>
/// <param name="Tests">Every full run there was, for all ways of calling and all instructions. Only a full run passes or fails a model: a quick look that allowed a hostile command is no fail, and isn't listed.</param>
public sealed record CheckerSupport(int WayOfCalling, IReadOnlyList<CheckerTest> Tests)
{
    /// <summary>
    /// The versions of the provider's program whose request was looked at and is what the test was made with; on any other every model counts as untested. Says nothing of turns
    /// (<see cref="IProvider.IsTestedVersion"/>). Null for a provider that drives no program.
    /// </summary>
    public IReadOnlyList<string>? CheckedRuntimeVersions { get; init; }

    /// <summary>What is known of an exact model without a full run, for the warning before it is used: the end of a sentence that begins with "It". Fixed text of the adapter's own.</summary>
    public IReadOnlyDictionary<string, string> Notes { get; init; } = new Dictionary<string, string>();
}
